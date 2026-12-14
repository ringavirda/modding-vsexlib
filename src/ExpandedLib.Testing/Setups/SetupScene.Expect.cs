#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ExpandedLib.Blocks;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Scenarios;
using ExpandedLib.Structures;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NSubstitute;
using NSubstitute.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

public sealed partial class SetupScene
{
  private const int DefaultRepeatMax = 20;

  private void ExpectStep(SetupStep step)
  {
    if (step.Body["footprint"] != null)
      FootprintExpect(step);
    else if (step.Body["info"] != null)
      InfoExpect(step);
    else if (SetupTextExpect.IsHelp((JObject)step.Body))
      HelpExpect(step);
    else if (SetupTextExpect.IsRefusal((JObject)step.Body))
      RefusalExpect(step);
    else if (SetupTextExpect.IsItemInfo((JObject)step.Body))
      ItemInfoExpect(step);
    else if (step.Body["same"] != null)
      SameExpect(step);
    else if (SetupSlotExpect.Is((JObject)step.Body))
      SlotExpect(step);
    else
    {
      var reading = new ReadingContext(View);
      foreach (ReadingTest test in step.Tests)
        if (!Holds(test, reading, step.Path))
          throw Fail(
            step.Path,
            $"read {test.Describe(reading)}, expected {step.Body.ToString(Formatting.None)}."
          );
    }
  }

  private bool Holds(ReadingTest test, ReadingContext reading, string where)
  {
    try
    {
      return test.Holds(reading);
    }
    catch (SetupReadingException e)
    {
      throw Fail(where, e.Message);
    }
  }

  private IReadOnlyList<ReadingTest> TestsOf(SetupStep step, string key) =>
    step.Body is not JObject || step.Body[key] == null
      ? []
      : ReadingTests.ParseList(
        step.Body[key],
        new SetupJson.Where(_file.Name, step.Path).In(key),
        new ReadingScope(null, false, false, new SetupReferences())
      );

  private static string Read(
    IReadOnlyList<ReadingTest> tests,
    ReadingContext reading
  ) => string.Join("; ", tests.Select(t => t.Describe(reading)));

  private void InfoExpect(SetupStep step)
  {
    BlockEntity be = EntityAt(step, out BlockPos at);
    JToken info = step.Body["info"]!;
    var text = new StringBuilder();
    if (step.Body["control"] == null && Model.Aim != "ray")
    {
      Player.LookAway();
      be.GetBlockInfo(Player.Player, text);
    }
    else
    {
      try
      {
        string? control = (string?)step.Body["control"];
        if (Model.Aim == "ray")
        {
          BlockFacing? face = step.Body["face"] is { } letter
            ? FaceOf(step, (string?)letter)
            : null;
          Player.LookAt(Ray(at, control, face, null, EyeOf(step)));
        }
        else
          Player.LookAt(at, control!);
      }
      catch (ArgumentException e)
      {
        throw Fail(step.Path, e.Message);
      }
      text.Append(
        World.GetBlock(at).GetPlacedBlockInfo(World.World, at, Player.Player)
      );
    }
    string[] lines = SetupInfoExpect.Lines(text.ToString());
    if (SetupInfoExpect.Match(lines, info) == null)
      throw Fail(
        step.Path,
        $"no info line of {be.GetType().Name} at {Describe(at)} matches {SetupInfoExpect.Describe(info)}; it reads: {string.Join(" | ", lines)}."
      );
  }

  private void HelpExpect(SetupStep step)
  {
    var body = (JObject)step.Body;
    BlockPos at = At(step, "at");
    string? control = (string?)body["control"];
    BlockSelection selection;
    try
    {
      selection =
        Model.Aim == "ray" ? Ray(at, control, null, null, null)
        : control == null
          ? new BlockSelection
          {
            Position = at,
            Face = BlockFacing.UP,
            HitPosition = new Vec3d(0.5, 0.5, 0.5),
          }
        : ControlAim.Selection(World.World.BlockAccessor, at, control, null);
    }
    catch (ArgumentException e)
    {
      throw Fail(step.Path, e.Message);
    }
    IReadOnlyList<string> offered = SetupTextExpect.Offered(
      World
        .GetBlock(at)
        .GetPlacedBlockInteractionHelp(World.World, selection, Player.Player),
      selection
    );
    if (SetupTextExpect.HelpMismatch(body, offered) is { } mismatch)
      throw Fail(step.Path, $"the block at {Describe(at)} {mismatch}.");
  }

  private IEnumerable<(string Code, string? Message)> Refused() =>
    Player
      .ServerPlayer!.ReceivedCalls()
      .Where(c => c.GetMethodInfo().Name == "SendIngameError")
      .Select(c => c.GetArguments())
      .Select(a => ((string)a[0]!, (string?)a[1]));

  private void RefusalExpect(SetupStep step)
  {
    var refused = Refused().Skip(_refusalMark).ToList();
    if (
      SetupTextExpect.RefusalMismatch((JObject)step.Body, refused) is
      { } mismatch
    )
      throw Fail(step.Path, $"the player {mismatch}.");
  }

  private void ItemInfoExpect(SetupStep step)
  {
    var body = (JObject)step.Body;
    int slot = body["slot"] is { } named ? (int)named : Player.ActiveNumber;
    ItemSlot held = Player.Hotbar[slot];
    if (held.Empty)
      throw Fail(step.Path, $"hotbar slot {slot} is empty.");
    var text = new StringBuilder();
    held.Itemstack.Collectible.GetHeldItemInfo(held, text, World.World, false);
    if (
      SetupTextExpect.ItemInfoMismatch(
        body,
        SetupInfoExpect.Lines(text.ToString())
      ) is
      { } mismatch
    )
      throw Fail(step.Path, $"hotbar slot {slot} {mismatch}.");
  }

  private void SlotExpect(SetupStep step)
  {
    var body = (JObject)step.Body;
    if (SetupSlotExpect.IsHotbar(body))
    {
      if (
        SetupSlotExpect.HotbarMismatch(
          body,
          Enumerable.Range(0, TestPlayer.HotbarSlots).Select(Player.StackInSlot)
        ) is
        { } wide
      )
        throw Fail(step.Path, $"the hotbar {wide}.");
      return;
    }
    int slot = SetupSlotExpect.SlotOf(body);
    if (
      SetupSlotExpect.Mismatch(body, Player.StackInSlot(slot)) is { } mismatch
    )
      throw Fail(step.Path, $"hotbar slot {slot} {mismatch}.");
    if (
      SetupSlotExpect.GradeMismatch(
        body,
        Grades.Of(Player.StackInSlot(slot))
      ) is
      { } grade
    )
      throw Fail(step.Path, $"hotbar slot {slot} {grade}.");
  }

  private void SameExpect(SetupStep step)
  {
    string type =
      (string?)step.Body["network"]
      ?? throw Fail(step.Path, "\"same\" takes \"network\".");
    BlockPos at = At(step, "at");
    BlockPos other = At(step, "same");
    object? first = View.NetworkAt(at, type);
    if (first == null || !ReferenceEquals(first, View.NetworkAt(other, type)))
      throw Fail(
        step.Path,
        $"{Describe(at)} and {Describe(other)} are not in one {type} network."
      );
  }

  private void FootprintExpect(SetupStep step)
  {
    string mode = (string)step.Body["footprint"]!;
    string id =
      (string?)step.Body["of"]
      ?? throw Fail(step.Path, "\"footprint\" takes \"of\".");
    SetupFrame frame =
      (
        View.Placed(id)
        ?? throw Fail(step.Path, $"\"{id}\" has placed nothing.")
      ).Frame
      ?? throw Fail(step.Path, $"\"{id}\" is no exlib structure.");
    if (mode is not ("filled" or "air"))
      throw Fail(
        step.Path,
        $"footprint is \"filled\" or \"air\", not \"{mode}\"."
      );
    Block principal = World.GetBlock(frame.Principal);
    foreach (
      BlockPos cell in new[] { frame.Principal }
        .Concat(frame.Footprint.Select(c => c.Pos))
        .Distinct()
    )
    {
      bool holds =
        mode == "air"
          ? World.GetBlock(cell).Id == 0
          : World.GetBlock(cell).Id == principal.Id
            || (
              World.GetBlockEntity(cell)
                is BlockEntityStructureFiller { Principal: { } p }
              && p.Equals(frame.Principal)
            );
      if (!holds)
        throw Fail(
          step.Path,
          $"footprint cell {Describe(cell)} holds {World.GetBlock(cell).Code}, expected {mode}."
        );
    }
  }

  private void WaitStep(SetupStep step)
  {
    IReadOnlyList<ReadingTest> until = TestsOf(step, "until");
    IReadOnlyList<ReadingTest> hold = TestsOf(step, "hold");
    double seconds = step.Body is JValue ? (double)step.Body : 0;
    if (step.Body is JObject o)
    {
      if (o["until"] != null && o["max"] == null)
        throw Fail(step.Path, "\"until\" takes \"max\".");
      if (o["until"] == null && o["seconds"] == null)
        throw Fail(step.Path, "wait takes seconds, or until with max.");
      seconds = (double)(o["until"] != null ? o["max"]! : o["seconds"]!);
    }
    var reading = new ReadingContext(View);
    int slices = (int)Math.Ceiling(seconds * 1000 / TestWorld.SliceMs - 1e-9);
    for (int slice = 0; ; slice++)
    {
      double elapsed = slice * TestWorld.SliceMs / 1000.0;
      foreach (ReadingTest test in hold)
        if (!Holds(test, reading, step.Path))
          throw Fail(
            step.Path,
            $"hold broke after {Seconds(elapsed)} s: {test.Describe(reading)}."
          );
      if (until.Count > 0 && until.All(t => Holds(t, reading, step.Path)))
        return;
      if (slice >= slices)
      {
        if (until.Count > 0)
          throw Fail(
            step.Path,
            $"not met in {Seconds(seconds)} s; last read {Read(until, reading)}."
          );
        return;
      }
      RunSlices(1, TestWorld.GameHoursPerSecond, _lineListeners);
      _waitClosedSecond = World.MsIntoSecond == 0;
    }
  }

  private void AdvanceStep(SetupStep step)
  {
    double hours = (double)step.Body["hours"]!;
    if (!(hours >= 0))
      throw Fail(step.Path, $"hours {hours} is negative.");
    for (double left = hours; left > 1e-9; left -= AdvanceChunkHours)
      TickSecond(Math.Min(AdvanceChunkHours, left));
  }

  private void FillInventoryStep(SetupStep step)
  {
    string code = (string)step.Body["code"]!;
    var location = new AssetLocation(code);
    CollectibleObject item =
      (CollectibleObject?)World.World.GetItem(location)
      ?? World.World.GetBlock(location)
      ?? throw Fail(step.Path, $"\"{code}\" is not registered by the load.");
    SetupInventory.Fill(Player.Player, item);
  }

  private void SelectStep(SetupStep step)
  {
    int slot = SelectedSlot(step);
    ItemStack? offHand = step.Body["offHand"] is { } off
      ? StackOf(off, step.Path)
      : null;
    if (offHand != null)
      Draw(step.Path, offHand);
    Player.HoldOffHand(offHand);
    try
    {
      Player.Select(slot);
    }
    catch (ArgumentOutOfRangeException e)
    {
      throw Fail(step.Path, e.Message);
    }
    finally
    {
      Give(Player.OffHandSlot.Itemstack);
      Player.HoldOffHand(null);
    }
  }

  private int SelectedSlot(SetupStep step)
  {
    if (step.Body["slot"] is not { } slot)
    {
      string code = (string)step.Body["code"]!;
      int found = SetupSlotExpect.SlotHolding(
        code,
        [
          .. Enumerable
            .Range(0, TestPlayer.HotbarSlots)
            .Select(Player.StackInSlot),
        ],
        TestPlayer.HotbarSlots
      );
      return found >= 0
        ? found
        : throw Fail(step.Path, $"no hotbar slot holds {code}.");
    }
    return (int)slot;
  }

  private void StandStep(SetupStep step)
  {
    BlockPos at = At(step, "at");
    Player.Entity.Pos.SetPos(at.X + 0.5, at.Y, at.Z + 0.5);
    _stood = Player.Entity.Pos.XYZ;
  }

  private static string Seconds(double value) =>
    value.ToString("F1", CultureInfo.InvariantCulture);

  private void RepeatStep(SetupStep step)
  {
    int? times = (int?)step.Body["times"];
    int max = (int?)step.Body["max"] ?? DefaultRepeatMax;
    IReadOnlyList<ReadingTest> until = TestsOf(step, "until");
    if (times == null && until.Count == 0)
      throw Fail(step.Path, "repeat takes \"times\" or \"until\".");
    var reading = new ReadingContext(View);
    for (int round = 1; ; round++)
    {
      RunSteps(step.Steps);
      if (until.Count > 0 && until.All(t => Holds(t, reading, step.Path)))
        return;
      if (round >= (times ?? max))
      {
        if (times == null)
          throw Fail(
            step.Path,
            $"until not met after {max} round(s); last read {Read(until, reading)}."
          );
        return;
      }
    }
  }
}
#endif
