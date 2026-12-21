#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Scenarios;
using ExpandedLib.Structures;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ExpandedLib.Testing;

public sealed partial class SetupScene
{
  private void InteractStep(SetupStep step)
  {
    BlockPos at = At(step, "at");
    string[] keys =
      (step.Body["keys"] as JArray)?.Select(k => (string)k!).ToArray() ?? [];
    foreach (string key in keys)
      if (key is not ("sneak" or "ctrl" or "sprint"))
        throw Fail(
          step.Path,
          $"\"{key}\" is not a key the hold holds: sneak, ctrl or sprint."
        );
    float seconds = (float?)step.Body["seconds"] ?? 0f;
    if (!(seconds >= 0f))
      throw Fail(step.Path, $"seconds {seconds} is negative.");
    BlockFacing? face = null;
    if (step.Body["face"] is { } letter)
      face =
        SetupLayout.FaceOf((string)letter!)
        ?? throw Fail(
          step.Path,
          $"\"{(string)letter}\" is not one of n, e, s, w, u, d."
        );
    bool keep = (bool?)step.Body["keep"] ?? false;
    ItemStack? with = step.Body["with"] is { } held
      ? StackOf(held, step.Path)
      : null;
    if (with != null)
      Draw(step.Path, with);
    if (with != null)
      Player.Hold(with);
    ItemStack? offHand = step.Body["offHand"] is { } off
      ? StackOf(off, step.Path)
      : null;
    if (offHand != null)
      Draw(step.Path, offHand);
    Player.HoldOffHand(offHand);
    string? control = (string?)step.Body["control"];
    Vec3d? aim = step.Body["hit"] is JArray point
      ? new Vec3d((double)point[0], (double)point[1], (double)point[2])
      : null;
    Vec3d? eye = EyeOf(step);
    bool answer;
    try
    {
      answer =
        RaysStep(step)
          ? Player.Click(
            Ray(at, control, face, aim, eye),
            keys.Contains("sneak"),
            keys.Contains("ctrl"),
            keys.Contains("sprint"),
            seconds,
            TickSecond
          )
        : control == null
          ? Player.Interact(
            at,
            null,
            keys.Contains("sneak"),
            keys.Contains("ctrl"),
            keys.Contains("sprint"),
            seconds,
            face,
            TickSecond
          )
        : Player.UseControl(
          at,
          control,
          null,
          keys.Contains("sneak"),
          keys.Contains("ctrl"),
          keys.Contains("sprint"),
          seconds,
          face,
          TickSecond,
          aim
        );
    }
    catch (ArgumentException e)
    {
      throw Fail(step.Path, e.Message);
    }
    if (!keep)
      Give(Player.ActiveSlot.Itemstack);
    Give(Player.OffHandSlot.Itemstack);
    if (step.Body["returns"] is { } expected && (bool)expected != answer)
      throw Fail(
        step.Path,
        $"interact answered {answer}, not {(bool)expected}."
      );
    if (!keep)
      Player.Hold(null);
    Player.HoldOffHand(null);
  }

  private bool RaysStep(SetupStep step) =>
    ((string?)step.Body["aim"] ?? Model.Aim) == "ray";

  private static Vec3d? EyeOf(SetupStep step) =>
    step.Body["eye"] is JArray point
      ? new Vec3d((double)point[0], (double)point[1], (double)point[2])
      : null;

  private BlockSelection Ray(
    BlockPos at,
    string? control,
    BlockFacing? face,
    Vec3d? hit,
    Vec3d? eye
  )
  {
    IBlockAccessor accessor = World.World.BlockAccessor;
    return eye != null
      ? control == null
        ? SetupRay.BodyFrom(accessor, at, eye)
        : SetupRay.ControlFrom(accessor, at, control, eye, hit)
      : control == null
        ? SetupRay.Body(accessor, at, face)
        : SetupRay.Control(accessor, at, control, face, hit);
  }

  private void PickUpStep(SetupStep step)
  {
    GiveSpawns();
    if (SetupPickUp.HandRefusal(Player.ActiveSlot.Itemstack) is { } held)
      throw Fail(step.Path, held);
    BlockPos at = At(step, "at");
    ItemStack? offHand = step.Body["offHand"] is { } off
      ? StackOf(off, step.Path)
      : null;
    if (offHand != null)
      Draw(step.Path, offHand);
    Player.HoldOffHand(offHand);
    try
    {
      var live = World
        .Spawns.Where(spawn => !_picked.Contains(spawn.Stack))
        .ToList();
      int? index = SetupPickUp.Pick(
        live,
        at,
        (string?)step.Body["code"],
        Describe(at),
        out string? problem
      );
      if (index == null)
        throw Fail(step.Path, problem!);
      ItemStack original = live[index.Value].Stack;
      if (SetupPickUp.HeatRefusal(World.World, original, offHand) is { } hot)
        throw Fail(step.Path, hot);
      _picked.Add(original);
      ItemStack clone = SetupPickUp.Taken(original);
      if (_given.Contains(original))
        Draw(step.Path, clone);
      Player.Hold(clone);
    }
    finally
    {
      Give(Player.OffHandSlot.Itemstack);
      Player.HoldOffHand(null);
    }
  }

  private void UseStep(SetupStep step)
  {
    BlockPos at = At(step, "at");
    string[] keys =
      (step.Body["keys"] as JArray)?.Select(k => (string)k!).ToArray() ?? [];
    foreach (string key in keys)
      if (key is not ("sneak" or "ctrl" or "sprint"))
        throw Fail(
          step.Path,
          $"\"{key}\" is not a key the hold holds: sneak, ctrl or sprint."
        );
    float seconds = (float)step.Body["seconds"]!;
    if (!(seconds >= 0f))
      throw Fail(step.Path, $"seconds {seconds} is negative.");
    BlockFacing? face = null;
    if (step.Body["face"] is { } letter)
      face =
        SetupLayout.FaceOf((string)letter!)
        ?? throw Fail(
          step.Path,
          $"\"{(string)letter}\" is not one of n, e, s, w, u, d."
        );
    Vec3d? hit = step.Body["hit"] is JArray cell
      ? new Vec3d(
        (double)cell[0] / 16,
        (double)cell[1] / 16,
        (double)cell[2] / 16
      )
      : null;
    bool keep = (bool?)step.Body["keep"] ?? false;
    ItemStack? with = step.Body["with"] is { } held
      ? StackOf(held, step.Path)
      : null;
    if (with != null)
    {
      Draw(step.Path, with);
      Player.Hold(with);
    }
    ItemStack? offHand = step.Body["offHand"] is { } off
      ? StackOf(off, step.Path)
      : null;
    if (offHand != null)
      Draw(step.Path, offHand);
    Dictionary<BlockPos, int>? before =
      step.Id == null
        ? null
        : World.SolidBlocks.ToDictionary(b => b.Key, b => b.Value.BlockId);
    EnumHandHandling handling = Player.UseHeld(
      at,
      null,
      hit,
      face,
      keys.Contains("sneak"),
      keys.Contains("ctrl"),
      keys.Contains("sprint"),
      seconds,
      TickSecond,
      offHand
    );
    string heldCode =
      Player.ActiveSlot.Itemstack?.Collectible.Code.ToString()
      ?? "an empty hand";
    if (!keep)
      Give(Player.ActiveSlot.Itemstack);
    Give(Player.OffHandSlot.Itemstack);
    Player.HoldOffHand(null);
    if (!keep)
      Player.Hold(null);
    if (handling == EnumHandHandling.NotHandled)
      throw Fail(
        step.Path,
        $"{heldCode} did not take the use at {Describe(at)}."
      );
    if (step.Id != null)
      RecordUsePlaced(step, before!);
  }

  private void RecordUsePlaced(SetupStep step, Dictionary<BlockPos, int> before)
  {
    List<(BlockPos Pos, bool Entity, bool Host)> appeared =
    [
      .. World
        .SolidBlocks.Where(b =>
          before.GetValueOrDefault(b.Key, 0) != b.Value.BlockId
        )
        .Select(b =>
          (
            b.Key.Copy(),
            World.GetBlockEntity(b.Key) != null,
            b.Value is IFillerHost
          )
        ),
    ];
    BlockPos placed =
      SetupUsePlaced.Of(appeared, step.Id!, out string? problem)
      ?? throw Fail(step.Path, problem!);
    Record(step.Id!, placed, World.GetBlock(placed));
  }

  private void IgniteStep(SetupStep step)
  {
    BlockPos at = At(step, "at");
    Block block = World.GetBlock(at);
    if (
      SetupPlacers.For(block.Code.ToString()) is { } placer
      && placer.Ignite(this, at)
    )
      return;
    IIgnitable? ignitable = block.GetInterface<IIgnitable>(World.World, at);
    if (ignitable == null)
      throw Fail(
        step.Path,
        $"{block.Code} at {Describe(at)} is not ignitable."
      );
    float seconds = (float?)step.Body["seconds"] ?? 5f;
    EnumIgniteState? answer = null;
    float held = TestPlayer.HoldSteps(
      seconds,
      used =>
        (answer = ignitable.OnTryIgniteBlock(Player.Entity, at, used))
        == EnumIgniteState.Ignitable,
      TickSecond
    );
    if (answer == EnumIgniteState.IgniteNow)
    {
      EnumHandling handling = EnumHandling.PassThrough;
      ignitable.OnTryIgniteBlockOver(Player.Entity, at, held, ref handling);
      return;
    }
    throw Fail(
      step.Path,
      answer
        is EnumIgniteState.NotIgnitable
          or EnumIgniteState.NotIgnitablePreventDefault
        ? $"{block.Code} at {Describe(at)} is not ignitable."
        : $"{block.Code} at {Describe(at)} is not lit within {seconds} seconds."
    );
  }

  private void WindowStep(SetupStep step)
  {
    BlockEntity entity = EntityAt(step, out _);
    TestWindow window = Player.Window(entity);
    void Within(int slot)
    {
      if (
        entity is IBlockEntityContainer { Inventory: { } inventory }
        && slot >= inventory.Count
      )
        throw Fail(
          step.Path,
          $"slot {slot} is past the inventory's {inventory.Count}."
        );
    }
    void Verb(Action verb)
    {
      try
      {
        verb();
      }
      catch (InvalidOperationException e)
      {
        throw Fail(step.Path, e.Message);
      }
    }

    if (FlagOf(step, "open"))
      Verb(window.Open);
    if (step.Body["put"] is JObject put)
    {
      List<int> slots = SlotsOf(
        put["slot"] ?? throw Fail(step.Path, "put needs a slot."),
        step.Path
      );
      slots.ForEach(Within);
      foreach (int slot in slots)
      {
        ItemStack laid = StackOf(put, step.Path);
        Draw(step.Path, laid);
        Player.Hold(laid);
        int count = laid.StackSize;
        int moved = 0;
        Verb(() => moved = window.Put(slot));
        if (moved == 0)
          throw Fail(
            step.Path,
            $"{entity.Block.Code} at {Describe(entity.Pos)} took none of the {count} {laid.Collectible.Code} put in slot {slot}."
          );
      }
    }
    if (step.Body["take"] is JObject take)
    {
      JToken takeSlot =
        take["slot"] ?? throw Fail(step.Path, "take needs a slot.");
      if (takeSlot is JArray)
        throw Fail(
          step.Path,
          "take takes one slot; the [first, last] range is for put."
        );
      int index = SlotOf(takeSlot, step.Path);
      Within(index);
      if (!Player.ActiveSlot.Empty)
      {
        ItemStack held = Player.ActiveSlot.Itemstack!;
        throw Fail(
          step.Path,
          $"the hand holds {held.StackSize} {held.Collectible.Code}; a take needs it empty."
        );
      }
      Verb(() => window.Take(index));
      Give(Player.ActiveSlot.Itemstack);
    }
    if (step.Body["press"] is JObject press)
    {
      int id = WholeOf(
        press["id"] ?? throw Fail(step.Path, "press needs an id."),
        step.Path
      );
      if (id <= TestWindow.ClosePacketId)
        throw Fail(
          step.Path,
          $"press id {id} is a slot, open or close packet; a button's id is above {TestWindow.ClosePacketId}."
        );
      byte[]? data = press["data"] is JArray bytes
        ? BytesOf(bytes, step.Path)
        : null;
      Verb(() => window.Press(id, data));
    }
    if (FlagOf(step, "close"))
      Verb(window.Close);
  }

  private bool FlagOf(SetupStep step, string key) =>
    step.Body[key] switch
    {
      null => false,
      { Type: JTokenType.Boolean } flag => (bool)flag,
      { } other => throw Fail(
        step.Path,
        $"{key} is {other.ToString(Formatting.None)}, not true or false."
      ),
    };

  /// <summary>The most game hours one <c>advance</c> tick moves the calendar by.</summary>
  private const double AdvanceChunkHours = 1.0;

  private void TickSecond() => TickSecond(TestWorld.GameHoursPerSecond);

  private void TickSecond(double hours) => TickSecond(hours, _lineListeners);

  /// <summary>Runs 1000 ms of the world from where the running second has got, in
  /// <see cref="TestWorld.SliceMs"/> slices through <see cref="RunSlices"/>.</summary>
  /// <param name="hours">Game hours the calendar moves when a second opens.</param>
  /// <param name="except">Ids of the listeners that do not fire; the line listeners belong in it.</param>
  private void TickSecond(double hours, IReadOnlySet<long> except) =>
    RunSlices(1000 / TestWorld.SliceMs, hours, except);

  // Set when a wait's last slice closed the second and nothing has run since.
  private bool _waitClosedSecond;

  /// <summary>Runs what is left of the running second, a whole second when none is running, and nothing when
  /// a wait has just run the second to its end.</summary>
  private void FinishSecond()
  {
    if (_waitClosedSecond)
    {
      _waitClosedSecond = false;
      return;
    }
    RunSlices(
      (1000 - World.MsIntoSecond) / TestWorld.SliceMs,
      TestWorld.GameHoursPerSecond,
      _lineListeners
    );
  }

  /// <summary>Runs <paramref name="count"/> slices of <see cref="TestWorld.SliceMs"/> of the world. A slice
  /// that opens a second first advances the calendar by <paramref name="hours"/>. Every block entity listener
  /// not in <paramref name="except"/> fires at its own registered interval with that interval as dt, and the
  /// network tick fires every 200 ms among them, each fire followed by 200 ms of the line listeners.</summary>
  /// <remarks>Listeners due together fire in tick order when the setup names one; the network fire comes
  /// after the listeners due with it, or in the place the tick order gives it.</remarks>
  /// <param name="count">Slices to run.</param>
  /// <param name="hours">Game hours the calendar moves when a second opens.</param>
  /// <param name="except">Ids of the listeners that do not fire; the line listeners belong in it.</param>
  private void RunSlices(int count, double hours, IReadOnlySet<long> except)
  {
    _waitClosedSecond = false;
    for (int i = 0; i < count; i++)
    {
      if (World.MsIntoSecond == 0)
        World.AdvanceHours(hours);
      World.RunSlice(TestWorld.SliceMs, except, NetworkTick, _networkBefore);
    }
  }

  private List<int> SlotsOf(JToken slot, string where)
  {
    if (slot is not JArray range)
      return [SlotOf(slot, where)];
    if (range.Count != 2)
      throw Fail(
        where,
        $"slot range needs [first, last], not {range.Count} entries."
      );
    int first = SlotOf(range[0], where);
    int last = SlotOf(range[1], where);
    return last < first
      ? throw Fail(where, $"slot range [{first}, {last}] runs backwards.")
      : Enumerable.Range(first, last - first + 1).ToList();
  }

  private int SlotOf(JToken slot, string where)
  {
    int index = WholeOf(slot, where);
    return index < 0 ? throw Fail(where, $"slot {index} is negative.") : index;
  }

  private int WholeOf(JToken value, string where)
  {
    if (value.Type != JTokenType.Integer)
      throw Fail(
        where,
        $"{value.ToString(Formatting.None)} is not a whole number."
      );
    return
      value is JValue { Value: int or long }
      && (long)value is >= int.MinValue and <= int.MaxValue
      ? (int)value
      : throw Fail(
        where,
        $"{value.ToString(Formatting.None)} is out of range."
      );
  }

  private byte[] BytesOf(JArray values, string where) =>
    values
      .Select(v => WholeOf(v, where))
      .Select(n =>
        n is >= 0 and <= 255
          ? (byte)n
          : throw Fail(where, $"{n} is not a byte, 0 to 255.")
      )
      .ToArray();
}
#endif
