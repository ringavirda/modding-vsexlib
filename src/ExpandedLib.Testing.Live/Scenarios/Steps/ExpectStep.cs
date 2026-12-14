using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ExpandedLib.Blocks;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Scenarios;
using ExpandedLib.Structures;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ExpandedLib.Testing.Live;

/// <summary><c>expect</c>: the readings the setup model parses (<c>block</c>, <c>member</c>,
/// <c>tree</c>, <c>network</c>, <c>info</c>), a footprint, two cells in one network, a hotbar slot, the player's health, help rows, the last refusal and a held item's info.</summary>
internal sealed class ExpectStep : ScenarioStep {
  public override string Kind => "expect";

  public override string What(SetupStep step) {
    string text = step.Body.ToString(Formatting.None);
    return text.Length <= 80 ? text : text[..77] + "...";
  }

  public override string? Refuse(SetupStep step) {
    var o = (JObject)step.Body;
    if (o["drops"] != null && o["attribute"] != null)
      return DropsAttributeRefusal(o["attribute"]);
    return null;
  }

  public override IEnumerable<bool> Run(
    ScenarioContext ctx,
    SetupStep step,
    string label,
    StepReport report
  ) {
    var o = (JObject)step.Body;
    if (o["at"] != null)
      ctx.Expected.Add(ctx.Position(step, o["at"], "at"));
    if (o["drops"] != null)
      report.Value = Drops(ctx, step, o);
    else if (o["footprint"] != null)
      report.Value = Footprint(ctx, o);
    else if (o["info"] != null)
      report.Value = Info(ctx, step, o);
    else if (SetupTextExpect.IsHelp(o))
      report.Value = Help(ctx, step, o);
    else if (SetupTextExpect.IsRefusal(o))
      report.Value = Refusal(o);
    else if (SetupTextExpect.IsItemInfo(o))
      report.Value = ItemInfo(ctx, o);
    else if (o["same"] != null)
      report.Value = Same(ctx, step, o);
    else if (SetupSlotExpect.Is(o))
      report.Value = Slot(ctx, o);
    else if (SetupPlayerExpect.Is(o))
      report.Value = Health(ctx, o);
    else {
      var reading = new ReadingContext(ctx.Setup);
      foreach (ReadingTest test in step.Tests)
        if (!test.Holds(reading))
          throw new StepFailure(
            $"read {test.Describe(reading)}, expected {o.ToString(Formatting.None)}"
          );
      report.Value = string.Join(
        "; ",
        step.Tests.Select(t => t.Describe(reading))
      );
    }
    yield break;
  }

  /// <summary>What is wrong with the <c>attribute</c> of <c>expect drops</c>, or null when it is
  /// <c>{ key, equals?, same? }</c> with at least one of the two tests.</summary>
  public static string? DropsAttributeRefusal(JToken? attribute) {
    if (attribute is not JObject spec)
      return "a drops attribute is { key, equals?, same? }.";
    if (spec["key"] is not { Type: JTokenType.String })
      return "a drops attribute needs a string \"key\".";
    if (spec.Properties().Any(p => p.Name is not ("key" or "equals" or "same")))
      return "a drops attribute is { key, equals?, same? }.";
    if (spec["same"] != null && spec["same"]!.Type != JTokenType.Boolean)
      return "\"same\" is true or false.";
    if (spec["equals"] == null && (bool?)spec["same"] != true)
      return "a drops attribute needs \"equals\" or \"same\": true.";
    return null;
  }

  /// <summary>The stack the hotbar holds at the index <c>select</c> takes.</summary>
  /// <param name="hotbar">The player's hotbar inventory.</param>
  /// <param name="slot">The index, from 0.</param>
  public static ItemStack? SlotStack(IInventory hotbar, int slot) =>
    hotbar[slot].Itemstack;

  private static string Info(ScenarioContext ctx, SetupStep step, JObject o) {
    ScenarioPlayer player =
      ctx.Player
      ?? throw new StepFailure(
        "\"expect\" of info needs the scenario player.",
        Suspect.Scenario
      );
    BlockPos local = ctx.Position(step, o["at"], "at");
    BlockPos at = ctx.Setup.Absolute(local);
    BlockEntity be =
      ctx.Setup.BlockEntityAt(local)
      ?? throw new StepFailure(
        $"cell {FailureDetail.Cell(local)} holds {ctx.Setup.BlockAt(local).Code}, which has no block entity."
      );
    JToken info = o["info"]!;
    var text = new StringBuilder();
    if (o["control"] == null) {
      player.Player.Entity.BlockSelection = null;
      be.GetBlockInfo(player.Player, text);
    } else {
      try {
        player.Player.Entity.BlockSelection = ControlAim.Selection(
          ctx.World.BlockAccessor,
          at,
          (string)o["control"]!,
          null
        );
      } catch (ArgumentException e) {
        throw new StepFailure(e.Message, Suspect.Scenario);
      }
      text.Append(
        ctx.World.BlockAccessor.GetBlock(at)
          .GetPlacedBlockInfo(ctx.World, at, player.Player)
      );
    }
    string[] lines = SetupInfoExpect.Lines(text.ToString());
    return SetupInfoExpect.Match(lines, info)
      ?? throw new StepFailure(
        $"no info line of {be.GetType().Name} at {FailureDetail.Cell(local)} matches {SetupInfoExpect.Describe(info)}; it reads: {string.Join(" | ", lines)}."
      );
  }

  private static string Help(ScenarioContext ctx, SetupStep step, JObject o) {
    ScenarioPlayer player =
      ctx.Player
      ?? throw new StepFailure(
        "\"expect\" of help needs the scenario player.",
        Suspect.Scenario
      );
    BlockPos local = ctx.Position(step, o["at"], "at");
    BlockPos at = ctx.Setup.Absolute(local);
    BlockSelection selection;
    try {
      selection =
        o["control"] == null
          ? new BlockSelection {
            Position = at,
            Face = BlockFacing.UP,
            HitPosition = new Vec3d(0.5, 0.5, 0.5),
          }
          : ControlAim.Selection(
            ctx.World.BlockAccessor,
            at,
            (string)o["control"]!,
            null
          );
    } catch (ArgumentException e) {
      throw new StepFailure(e.Message, Suspect.Scenario);
    }
    IReadOnlyList<string> offered = SetupTextExpect.Offered(
      ctx.World.BlockAccessor.GetBlock(at)
        .GetPlacedBlockInteractionHelp(ctx.World, selection, player.Player),
      selection
    );
    if (SetupTextExpect.HelpMismatch(o, offered) is { } mismatch)
      throw new StepFailure(
        $"the block at {FailureDetail.Cell(local)} {mismatch}."
      );
    return string.Join(", ", offered);
  }

  private static string Refusal(JObject o) {
    IReadOnlyList<(string Code, string? Message)> refused =
      ScenarioRefusals.Since;
    if (SetupTextExpect.RefusalMismatch(o, refused) is { } mismatch)
      throw new StepFailure($"the player {mismatch}.");
    return refused[^1].Code;
  }

  private static string ItemInfo(ScenarioContext ctx, JObject o) {
    ScenarioPlayer player =
      ctx.Player
      ?? throw new StepFailure(
        "\"expect\" of item info needs the scenario player.",
        Suspect.Scenario
      );
    IInventory hotbar = player.Player.InventoryManager.GetHotbarInventory();
    int slot = o["slot"] is { } named
      ? (int)named
      : player.Player.InventoryManager.ActiveHotbarSlotNumber;
    ItemSlot held = hotbar[slot];
    if (held.Empty)
      throw new StepFailure($"hotbar slot {slot} is empty.");
    var text = new StringBuilder();
    held.Itemstack.Collectible.GetHeldItemInfo(held, text, ctx.World, false);
    string[] lines = SetupInfoExpect.Lines(text.ToString());
    if (SetupTextExpect.ItemInfoMismatch(o, lines) is { } mismatch)
      throw new StepFailure($"hotbar slot {slot} {mismatch}.");
    return $"slot {slot}: {string.Join(" | ", lines)}";
  }

  private static string Slot(ScenarioContext ctx, JObject o) {
    ScenarioPlayer player =
      ctx.Player
      ?? throw new StepFailure(
        "\"expect\" of a slot needs the scenario player.",
        Suspect.Scenario
      );
    if (SetupSlotExpect.IsHotbar(o)) {
      IInventory hotbar = player.Player.InventoryManager.GetHotbarInventory();
      var stacks = Enumerable
        .Range(0, Math.Min(SetupSlotExpect.Slots, hotbar.Count))
        .Select(i => SlotStack(hotbar, i))
        .ToList();
      if (SetupSlotExpect.HotbarMismatch(o, stacks) is { } wide)
        throw new StepFailure($"the hotbar {wide}.");
      return $"hotbar: {(string)o["code"]!} x {SetupSlotExpect.HotbarHeld(o, stacks)}";
    }
    int slot = SetupSlotExpect.SlotOf(o);
    ItemStack? stack = SlotStack(
      player.Player.InventoryManager.GetHotbarInventory(),
      slot
    );
    if (SetupSlotExpect.Mismatch(o, stack) is { } mismatch)
      throw new StepFailure($"hotbar slot {slot} {mismatch}.");
    if (SetupSlotExpect.GradeMismatch(o, Grades.Of(stack)) is { } grade)
      throw new StepFailure($"hotbar slot {slot} {grade}.");
    return $"slot {slot}: {SetupSlotExpect.Describe(stack)}";
  }

  private static string Health(ScenarioContext ctx, JObject o) {
    ScenarioPlayer player =
      ctx.Player
      ?? throw new StepFailure(
        "\"expect\" of the player needs the scenario player.",
        Suspect.Scenario
      );
    float health =
      player.Player.Entity.GetBehavior<EntityBehaviorHealth>()?.Health
      ?? throw new StepFailure(
        "the scenario player has no health behavior.",
        Suspect.Scenario
      );
    if (SetupPlayerExpect.Mismatch(o, health) is { } mismatch)
      throw new StepFailure($"{mismatch}.");
    return $"health {health}";
  }

  private static string Drops(ScenarioContext ctx, SetupStep step, JObject o) {
    BreakRecord last =
      ctx.LastBreak
      ?? throw new StepFailure("no break has run.", Suspect.Scenario);
    string? mismatch;
    if (o["drops"] is { Type: JTokenType.String } word) {
      if ((string)word! != "declared")
        throw new StepFailure(
          $"drops is a list or \"declared\", not \"{(string)word!}\".",
          Suspect.Scenario
        );
      mismatch = BreakStep.DeclaredMismatch(last.Declared, last.Dropped);
    } else
      mismatch = BreakStep.Mismatch(
        ListedDrops(o["drops"]),
        last.Dropped,
        (bool?)o["exact"] ?? false
      );
    if (mismatch != null)
      throw new StepFailure($"dropped {mismatch}.");
    if (
      o["attribute"] is JObject spec
      && BreakStep.AttributeMismatch(spec, last.Dropped) is { } differs
    )
      throw new StepFailure($"dropped {differs}.");
    return string.Join(
      ", ",
      BreakStep.Sum(last.Dropped).Select(d => $"{d.Key} x{d.Value}")
    );
  }

  private static List<(string Code, int Count)> ListedDrops(JToken? token) {
    if (token is not JArray list)
      throw new StepFailure(
        "drops is a list of { code, count } or \"declared\".",
        Suspect.Scenario
      );
    return
    [
      .. list.Select(e =>
        e is JObject { } entry
        && (string?)entry["code"] is { } code
        && (int?)entry["count"] is { } count
          ? (code, count)
          : throw new StepFailure(
            "a drops entry is { code, count }.",
            Suspect.Scenario
          )
      ),
    ];
  }

  private static string Footprint(ScenarioContext ctx, JObject o) {
    string mode = (string)o["footprint"]!;
    SetupPlacement placed =
      ctx.Setup.Placed((string)o["of"]!)
      ?? throw new StepFailure(
        $"\"{o["of"]}\" has placed nothing.",
        Suspect.Scenario
      );
    SetupFrame frame =
      placed.Frame
      ?? throw new StepFailure(
        $"\"{o["of"]}\" is no exlib structure.",
        Suspect.Scenario
      );
    Block principal = ctx.Setup.BlockAt(frame.Principal);
    BlockPos principalAbsolute = ctx.Setup.Absolute(frame.Principal);
    List<BlockPos> cells =
    [
      frame.Principal,
      .. frame.Footprint.Select(c => c.Pos),
    ];
    foreach (BlockPos cell in cells.Distinct()) {
      ctx.Touched.Add(cell.Copy());
      bool holds = mode switch {
        "air" => ctx.IsAir(cell),
        "filled" => ctx.Setup.BlockAt(cell).Id == principal.Id
          || (
            ctx.Setup.BlockEntityAt(cell)
              is BlockEntityStructureFiller { Principal: { } p }
            && p.Equals(principalAbsolute)
          ),
        _ => throw new StepFailure(
          $"footprint is \"filled\" or \"air\", not \"{mode}\".",
          Suspect.Scenario
        ),
      };
      if (!holds)
        throw new StepFailure(
          $"footprint cell {FailureDetail.Cell(cell)} holds {ctx.Setup.BlockAt(cell).Code}, expected {mode}."
        );
    }
    return $"{cells.Distinct().Count()} cell(s) {mode}";
  }

  private static string Same(ScenarioContext ctx, SetupStep step, JObject o) {
    string type =
      (string?)o["network"]
      ?? throw new StepFailure("\"same\" takes \"network\".", Suspect.Scenario);
    BlockPos at = ctx.Position(step, o["at"], "at");
    BlockPos other = ctx.Position(step, o["same"], "same");
    object? first = ctx.Setup.NetworkAt(at, type);
    object? second = ctx.Setup.NetworkAt(other, type);
    if (first == null || !ReferenceEquals(first, second))
      throw new StepFailure(
        $"{FailureDetail.Cell(at)} and {FailureDetail.Cell(other)} are not in one {type} network."
      );
    return $"one {type} network";
  }
}
