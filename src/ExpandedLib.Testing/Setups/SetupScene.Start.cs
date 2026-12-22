#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using ExpandedLib.Blocks;
using ExpandedLib.Machines;
using ExpandedLib.Scenarios;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace ExpandedLib.Testing;

public sealed partial class SetupScene
{
  /// <summary>Walks one case of a file against a loaded world as <see cref="Preflight"/> does, and
  /// resolves every name its steps, recording and checks use. Places and plays nothing.</summary>
  /// <param name="file">The case.</param>
  /// <param name="loaded">A scene over a world that holds every code the file names.</param>
  /// <param name="stages">The setup an <c>after</c> id names, or null for none.</param>
  /// <param name="drawn">The control ids block code draws, which no table lists.</param>
  /// <returns>Every fault, in file order; empty when the case can start.</returns>
  internal static IReadOnlyList<string> StartFaults(
    SetupFile file,
    SetupScene loaded,
    System.Func<string, SetupFileModel?> stages,
    IReadOnlySet<string> drawn
  )
  {
    using var scene = new SetupScene(file, loaded.Scene);
    return new PreflightWalk(scene, stages).Starts(drawn);
  }

  private sealed partial class PreflightWalk
  {
    private static readonly Regex Code = new(
      "^(?!metal:)[a-z][a-z0-9]*:[a-z0-9*][^ {}:]*$",
      RegexOptions.CultureInvariant
    );

    private static readonly HashSet<string> NoCode =
    [
      "lang",
      "fails",
      "recipe",
      "info",
      "matches",
      "method",
      "or",
      "equals",
      "description",
    ];

    // More than any setup draws of one code: a source whose count only the run can tell.
    private const int Plenty = 1_000_000;

    private readonly Dictionary<
      (int X, int Y, int Z),
      (Block Block, bool Principal)
    > _owners = [];
    private readonly Dictionary<
      string,
      SortedSet<(int X, int Y, int Z)>
    > _controls = [];
    private readonly HashSet<string> _moving = [];
    private IReadOnlySet<string> _drawn = new HashSet<string>();
    private bool _starts;

    public IReadOnlyList<string> Starts(IReadOnlySet<string> drawn)
    {
      _drawn = drawn;
      _starts = true;
      if (!Note(() => scene._config.Apply(Model.Config)))
        scene._config.Restore();
      try
      {
        PackCodes();
        if (Model.Drawn is { } layout)
          foreach (LayoutEntry entry in layout.Entries)
            Codes(entry.Body, $"legend \"{entry.Glyph}\"");
        Walk();
        Recorded();
      }
      catch (InvalidOperationException e)
      {
        _problems.Add(e.Message);
      }
      return [.. _problems.Distinct()];
    }

    private void Fault(string where, string text) =>
      _problems.Add($"{where}: {text}");

    // A stack a step finds in the pack, a hand or on the ground came out of play the walk does not see.
    private void Seen(SetupStep step)
    {
      if (step.Kind == "call" && step.Body["args"] is JArray { Count: 1 } args)
        if ((string)step.Body["method"]! == "Smith")
          scene._pack?.Give((string)args[0]!, Plenty);
      if (step.Kind is "pickup" or "select" or "expect")
        if ((string?)step.Body["code"] is { } code && !code.Contains('*'))
          scene._pack?.Give(code, Plenty);
    }

    private void PackCodes()
    {
      if (Model.Pack is not { } pack)
        return;
      foreach (
        string code in pack
          .Gathered.Select(g => g.Code)
          .Concat(pack.Grants.Select(g => g.Code))
          .Concat(pack.EndStacks.Select(g => g.Code))
      )
        if (!code.StartsWith("metal:", StringComparison.Ordinal))
          Registered(code, "pack");
      foreach (var (id, _) in pack.After)
        if (stages?.Invoke(id) == null)
          Fault("pack.after", $"\"{id}\" names no setup.");
    }

    private void Registered(string code, string where)
    {
      if (!Exists(code))
        Fault(where, $"\"{code}\" is not registered by the load.");
    }

    private bool Exists(string code)
    {
      var wanted = new AssetLocation(code);
      if (wanted.Path == "air")
        return true;
      IWorldAccessor world = scene.World.World;
      if (!wanted.IsWildCard)
        return world.GetItem(wanted) != null || world.GetBlock(wanted) != null;
      return Model.Load.Contains(code)
        || world
          .Items.Cast<CollectibleObject>()
          .Concat(world.Blocks)
          .Any(c => c?.Code != null && WildcardUtil.Match(wanted, c.Code));
    }

    private void Codes(JToken body, string where)
    {
      foreach (
        JValue value in (
          body is JContainer all ? all.DescendantsAndSelf() : [body]
        ).OfType<JValue>()
      )
      {
        if (value.Value is not string text)
          continue;
        string key =
          value
            .AncestorsAndSelf()
            .Select(t => t.Parent)
            .OfType<JProperty>()
            .FirstOrDefault()
            ?.Name ?? "";
        if (key is "lang" or "fails")
        {
          if (!Lang.HasTranslation(text, false))
            Fault(where, $"\"{text}\" is no lang key of the load.");
        }
        else if (!NoCode.Contains(key) && Code.IsMatch(text))
          Registered(text, where);
      }
    }

    private void Names(SetupStep step)
    {
      if (step.Kind != "repeat")
        Codes(step.Body, step.Path);
      foreach (var (code, _) in step.Draws.Concat(step.Gives))
        if (!code.StartsWith("metal:", StringComparison.Ordinal))
          Registered(code, step.Path);
      Seen(step);
      foreach (
        Reading reading in step
          .Tests.SelectMany(t => t.Readings)
          .SelectMany(r => r.All())
      )
        Reads(reading, step.Path);
      if (step.Body is not JObject body)
        return;
      if (step.Kind is "interact" or "expect" && body["control"] is { } id)
        Control(step, (string)id!);
      if (step.Kind == "call")
        Method(step, (string)body["method"]!);
      if (step.Kind == "set" && body["member"] is JObject members)
        foreach (JProperty member in members.Properties())
          Member(OwnerAt(Resolved(step, "at")), member.Name, step.Path);
      if (step.Kind == "window" && body["press"]?["id"] is { } packet)
        Packet(step, (int)packet);
    }

    private void Recorded()
    {
      foreach (RecordedMachineSpec machine in Model.Record.Machines)
      {
        string where = $"record.machines.{machine.Id}";
        Registered(machine.Code, where);
        foreach (
          Reading reading in machine
            .Series.Concat(machine.Constants)
            .Select(s => s.Reading)
            .Prepend(machine.State)
            .SelectMany(r => r.All())
        )
          Reads(reading, where);
      }
      foreach (SetupCheck check in Model.Checks)
        foreach (
          Reading reading in (check.Test?.Readings ?? []).SelectMany(r =>
            r.All()
          )
        )
          Reads(reading, $"check {check.Id}");
    }

    private void Reads(Reading reading, string where)
    {
      if (reading is not MemberReading member)
        return;
      BlockPos? at = null;
      try
      {
        at = member.At.Resolve(
          _view ??= new SetupWorldView(scene.World, _placed)
        );
      }
      catch (SetupFileException) { }
      Member(OwnerAt(at), member.Describe, where);
    }

    #region Owners

    private SetupFrame? StartFrame(Block block, BlockPos at)
    {
      if (block is not IFillerHost host)
        return null;
      int angle = AngleOf(block);
      BlockEntity? be = scene.World.NewBlockEntityFor(block);
      return new SetupFrame(
        at.Copy(),
        angle,
        SetupStructureCheck.Footprint(scene.World.World, host, at, angle),
        SetupStructureCheck.IsMultiblock(block, be)
          ? o => ExpandedLib.Helpers.ExOrientation.GlobalPos(
            at,
            o.X,
            o.Y,
            o.Z,
            angle
          )
          : null
      );
    }

    private void Own(Block block, BlockPos at)
    {
      if (block is IFillerHost host)
        foreach (
          FillerCell cell in SetupStructureCheck.Footprint(
            scene.World.World,
            host,
            at,
            AngleOf(block)
          )
        )
          _owners[(cell.Pos.X, cell.Pos.Y, cell.Pos.Z)] = (block, false);
      _owners[(at.X, at.Y, at.Z)] = (block, true);
      Controls(block, at);
    }

    private (Block Block, bool Principal)? OwnerAt(BlockPos? at) =>
      at != null
      && _owners.TryGetValue(
        (at.X, at.Y, at.Z),
        out (Block Block, bool Principal) owner
      )
        ? owner
        : null;

    #endregion

    #region Controls, stages and members

    private void Control(SetupStep step, string id)
    {
      if (_drawn.Contains(id) || _moving.Contains(id))
        return;
      BlockPos? at = Resolved(step, "at");
      Block? owner = OwnerAt(at)?.Block;
      if (at != null && _controls.TryGetValue(id, out var cells))
      {
        if (!cells.Contains((at.X, at.Y, at.Z)))
          Fault(
            step.Path,
            $"{Describe(at)} has no control \"{id}\"; it is at {string.Join(", ", cells)}."
          );
      }
      else if (owner != null && BlockControls.Of(owner) is { Count: > 0 } table)
      {
        if (table.All(c => c.Id != id))
          Fault(
            step.Path,
            $"{owner.Code} has no control \"{id}\"; its controls are {string.Join(", ", table.Select(c => c.Id))}."
          );
      }
      else if (
        !scene.World.World.Blocks.Any(b =>
          b is { Id: not 0 } && BlockControls.Find(b, id) != null
        )
      )
        Fault(step.Path, $"no loaded block has a control \"{id}\".");
    }

    // The cells whose boxes carry each control of a standing block; a control the entity's pose or its box
    // source moves has no fixed cell.
    private void Controls(Block block, BlockPos at)
    {
      IReadOnlyList<BlockControl> table = BlockControls.Of(block);
      if (table.Count == 0)
        return;
      if (ControlBoxes.HasExtras(scene.World.NewBlockEntityFor(block)))
      {
        _moving.UnionWith(table.Select(c => c.Id));
        return;
      }
      _moving.UnionWith(table.Where(c => c.Track != null).Select(c => c.Id));
      var rows = new List<(Vec3i Offset, CellBoxes Boxes)>();
      if (ControlBoxes.PrincipalRow(block) is { } own)
        rows.Add((new Vec3i(0, 0, 0), own));
      if (block is IFillerHost host)
        foreach (
          FillerOffset cell in StructureFillers.ReadOffsets(host.FillerOffsets)
        )
          if (cell.Boxes is { } boxes)
            rows.Add((cell.Offset, boxes));
      foreach (var (offset, boxes) in rows)
      {
        Vec3i turned = ExpandedLib.Helpers.ExOrientation.RotateOffset(
          offset,
          AngleOf(block)
        );
        foreach (string id in Ids(boxes))
        {
          if (!_controls.TryGetValue(id, out var cells))
            _controls[id] = cells = [];
          cells.Add((at.X + turned.X, at.Y + turned.Y, at.Z + turned.Z));
        }
      }
    }

    private static IEnumerable<string> Ids(CellBoxes boxes) =>
      (boxes.Controls ?? [])
        .Select(c => c.Id)
        .Concat((boxes.Doors ?? []).Select(d => d.Control))
        .Concat((boxes.Reaches ?? []).SelectMany(r => Ids(r.Boxes)));

    private void Stages(
      string where,
      BlockEntity be,
      BlockPos at,
      JToken? body
    ) =>
      Note(() =>
      {
        ExConstructionStage[] stages =
          be.GetBehavior<ExRightClickConstructable>()!
            .properties["stages"]
            .AsObject<ExConstructionStage[]>(null)
          ?? [];
        int target;
        Dictionary<string, string> materials;
        try
        {
          target = SetupConstruction.Target(
            body?["to"],
            stages.Length
          );
          materials = SetupConstruction.Materials(body?["materials"]);
        }
        catch (SetupFileException e)
        {
          throw scene.Fail(where, e.Message);
        }
        scene.DrawStages(
          where,
          stages,
          1,
          Describe(at),
          at,
          target,
          materials
        );
      });

    private void Member(
      (Block Block, bool Principal)? owner,
      string path,
      string where
    )
    {
      string[] segments = path.Split('.');
      BlockEntity? be =
        owner is { Principal: true } own
          ? scene.World.NewBlockEntityFor(own.Block)
          : null;
      if (be != null)
      {
        if (!StartMembers.Reach(be, segments))
          Fault(where, $"{be.GetType().Name} has no member \"{path}\".");
      }
      else if (!StartMembers.ReachAny(segments))
        Fault(where, $"no loaded block entity has a member \"{path}\".");
    }

    private void Method(SetupStep step, string method)
    {
      int args = (step.Body["args"] as JArray)?.Count ?? 0;
      int dot = method.IndexOf('.');
      string? behaviour = dot < 0 ? null : method[..dot];
      string name = method[(dot + 1)..];
      BlockEntity? be =
        OwnerAt(Resolved(step, "at")) is { Principal: true } own
          ? scene.World.NewBlockEntityFor(own.Block)
          : null;
      if (be != null && behaviour == null)
      {
        if (
          !SmithingStandIn.Takes(be, name)
          && !StartMembers.Calls(be.GetType(), name, args)
        )
          Fault(
            step.Path,
            $"{be.GetType().Name} has no public method {name} taking {args} arguments."
          );
      }
      else if (!StartMembers.CallsAny(behaviour, name, args))
        Fault(
          step.Path,
          $"no loaded block entity has a public method {method} taking {args} arguments."
        );
    }

    private void Packet(SetupStep step, int id)
    {
      if (OwnerAt(Resolved(step, "at")) is not { Principal: true } own)
        return;
      if (
        scene.World.NewBlockEntityFor(own.Block) is { } be
        && !StartMembers.Packets(be.GetType()).Contains(id)
      )
        Fault(step.Path, $"{be.GetType().Name} names no packet id {id}.");
    }

    #endregion
  }
}
#endif
