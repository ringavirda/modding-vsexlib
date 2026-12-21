#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Catalogues;
using ExpandedLib.Machines;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Scenarios;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

public sealed partial class SetupScene
{
  private ItemSlot[] _handGrid = [];

  /// <summary>The slots of the hand grid the last <c>craft</c> step without an <c>at</c> laid and
  /// consumed; empty before one.</summary>
  internal IReadOnlyList<ItemSlot> HandGridSlots => _handGrid;

  private void CraftStep(SetupStep step)
  {
    var wanted = new AssetLocation((string)step.Body["output"]!);
    string? recipe = (string?)step.Body["recipe"];
    int times = (int?)step.Body["times"] ?? 1;
    var with = step.Body["with"] as JObject;
    BlockEntity? entity = null;
    string station = "the hand grid";
    IReadOnlyList<CraftOrder> orders;
    if (step.Body["at"] != null)
    {
      entity = EntityAt(step, out BlockPos at);
      station = $"{World.GetBlock(at).Code} at {Describe(at)}";
      orders = entity is ICraftStation craft
        ? craft.Orders(World.World)
        : throw Fail(step.Path, $"{station} is not a craft station.");
    }
    else
      orders = HandGrid.Orders(World.World);

    CraftOrder[] makes =
    [
      .. orders.Where(o => CraftBills.Makes(o, wanted, recipe)),
    ];
    if (makes.Length == 0)
      throw Fail(
        step.Path,
        $"{station} has no order that makes {wanted}"
          + (recipe == null ? "" : $" by {recipe}")
          + $"; made at: {StationsMaking(wanted, recipe)}."
      );
    CraftOrder order = makes[0];
    RefuseStrayWith(step.Path, order, with);

    DrawBill(step.Path, order, with, times);
    var made = new List<ItemStack>();
    for (int i = 0; i < times; i++)
      made.AddRange(
        entity == null
          ? CraftInHand(step.Path, order, with)
          : CraftAt(step.Path, entity, station, order, with)
      );
    Verify(step.Path, station, made, order, times);
    made.ForEach(Give);
    if (_pack == null)
      Stow(made);
  }

  /// <summary>Crafts <paramref name="order"/> once at <paramref name="entity"/>, or in the hand
  /// grid when it is null, and checks what came out against the order's product and its sequence's
  /// byproducts. A station holds the steps of a recipe that has a craft sequence, with tools made
  /// without a pack.</summary>
  /// <param name="where">What a failure message names.</param>
  /// <param name="entity">The placed station, or null for the hand grid.</param>
  /// <param name="order">An order of the hand grid or of <paramref name="entity"/>.</param>
  /// <param name="with">The collectible to lay for each input, by input name; null for the
  /// ingredient's first loaded variant.</param>
  /// <returns>The stacks the craft made.</returns>
  /// <exception cref="InvalidOperationException">A <paramref name="with"/> key is no input of the
  /// order, the matcher refuses the bill, the station takes less than it is laid or yields
  /// nothing, or the product is not the order's.</exception>
  internal IReadOnlyList<ItemStack> CraftOnce(
    string where,
    BlockEntity? entity,
    CraftOrder order,
    JObject? with
  )
  {
    string station = entity == null ? "the hand grid" : $"{entity.Block.Code}";
    RefuseStrayWith(where, order, with);
    List<ItemStack> made =
    [
      .. entity == null
        ? CraftInHand(where, order, with)
        : CraftAt(where, entity, station, order, with),
    ];
    Verify(where, station, made, order, 1);
    return made;
  }

  private void RefuseStrayWith(string where, CraftOrder order, JObject? with)
  {
    if (
      with
        ?.Properties()
        .Select(p => p.Name)
        .FirstOrDefault(n => order.Inputs.All(i => i.Name != n)) is
      { } stray
    )
      throw Fail(
        where,
        $"with {stray} is no input of {order.Recipe}; its inputs are {string.Join(", ", order.Inputs.Select(i => i.Name))}."
      );
  }

  private void Verify(
    string where,
    string station,
    List<ItemStack> made,
    CraftOrder order,
    int times
  )
  {
    Dictionary<string, int> wanted = CraftBills.Yield(
      order,
      CraftSequenceRegistry.Shared.Sequence(order.Recipe),
      times
    );
    if (!CraftBills.Yielded(made, wanted))
      throw Fail(
        where,
        $"{station} made {string.Join(", ", made.Select(s => $"{s.StackSize} {s.Collectible.Code}"))}, not {string.Join(", ", wanted.Select(w => $"{w.Value} {w.Key}"))}."
      );
  }

  private string StationsMaking(AssetLocation wanted, string? recipe) =>
    MadeAt(
      wanted,
      recipe,
      _placed.Select(p =>
        (
          p.Key,
          World.GetBlock(p.Value.Cell).Code.ToString(),
          World.GetBlockEntity(p.Value.Cell) is ICraftStation craft
            ? craft.Orders(World.World)
            : null
        )
      )
    );

  private string MadeAt(
    AssetLocation wanted,
    string? recipe,
    IEnumerable<(
      string Id,
      string Code,
      IReadOnlyList<CraftOrder>? Orders
    )> placed
  )
  {
    var names = new List<string>();
    if (
      HandGrid.Orders(World.World).Any(o => CraftBills.Makes(o, wanted, recipe))
    )
      names.Add("the hand grid");
    foreach (
      (string id, string code, IReadOnlyList<CraftOrder>? orders) in placed
    )
      if (orders?.Any(o => CraftBills.Makes(o, wanted, recipe)) == true)
        names.Add($"{id} ({code})");
    return names.Count == 0 ? "no loaded station" : string.Join(", ", names);
  }

  private IEnumerable<ItemStack> CraftInHand(
    string where,
    CraftOrder order,
    JObject? with
  )
  {
    GridRecipe recipe = order.Grid!;
    ItemSlot[] grid =
    [
      .. Enumerable
        .Range(0, HandGrid.Size * HandGrid.Size)
        .Select(_ => (ItemSlot)new DummySlot()),
    ];
    _handGrid = grid;
    foreach (CraftInput input in order.Inputs)
      grid[input.Slot].Itemstack = Laid(order, input, with, where);
    if (!recipe.Matches(Player.Player, World.World, grid, HandGrid.Size))
      throw Fail(
        where,
        $"the hand grid's matcher refuses the bill of {order.Recipe}."
      );
    var output = new DummySlot();
    recipe.GenerateOutputStack(grid, output);
    recipe.ConsumeInput(Player.Player, grid, HandGrid.Size);
    foreach (CraftInput input in order.Inputs.Where(i => i.Ingredient.IsTool))
      grid[input.Slot].Itemstack = null;
    return [output.Itemstack];
  }

  private IEnumerable<ItemStack> CraftAt(
    string where,
    BlockEntity entity,
    string station,
    CraftOrder order,
    JObject? with
  )
  {
    TestWindow window = Player.Window(entity);
    void Verb(Action verb)
    {
      try
      {
        verb();
      }
      catch (InvalidOperationException e)
      {
        throw Fail(where, e.Message);
      }
    }

    Verb(window.Open);
    foreach (CraftInput input in order.Inputs)
    {
      ItemStack laid = Laid(order, input, with, where);
      if (LaysByHand(entity, order, input, laid))
        continue;
      Player.Hold(laid);
      int left = 0;
      Verb(() => left = window.Put(input.Slot));
      if (left < laid.StackSize)
        throw Fail(
          where,
          $"slot {input.Slot} of {station} took {left} of the {laid.StackSize} {laid.Collectible.Code} laid for {input.Name}."
        );
    }
    IEnumerable<ItemSlot> carried = [.. Player.Hotbar];
    var before = CraftBills.Carried(carried);
    if (CraftSequenceRegistry.Shared.Sequence(order.Recipe) is { } sequence)
    {
      WorkSequence(where, entity, station, order, sequence);
      TakeKept(where, entity, station, order);
    }
    else
      Verb(() => window.Press(order.PressId!.Value, order.PressData));
    List<ItemStack> taken = CraftBills.HandedOver(before, carried);
    foreach (CraftInput input in order.Inputs.Where(i => i.Ingredient.IsTool))
    {
      Verb(() => window.Take(input.Slot));
      Player.Hold(null);
    }
    foreach (CraftInput input in order.Inputs.Where(i => !i.Ingredient.IsTool))
    {
      if (
        window.Entity is IBlockEntityContainer { Inventory: { } grid }
        && CraftBills.Vessel(order, grid[input.Slot].Itemstack)
      )
      {
        Verb(() => window.Take(input.Slot));
        Player.Hold(null);
      }
    }
    foreach (int slot in order.OutputSlots)
    {
      Verb(() => window.Take(slot));
      if (Player.ActiveSlot.Itemstack is { } got)
        taken.Add(got.Clone());
      Player.Hold(null);
    }
    Verb(window.Close);
    if (taken.Count == 0)
      throw Fail(
        where,
        $"the press of {order.Product.Collectible.Code} at {station} yielded nothing: the station refused."
      );
    return taken;
  }

  // A player lays the one blank of a worked recipe with a click on the station where the station takes it so; a blank
  // the click leaves in the hand goes through the window.
  private bool LaysByHand(
    BlockEntity entity,
    CraftOrder order,
    CraftInput input,
    ItemStack blank
  )
  {
    if (
      order.Inputs.Count != 1
      || CraftSequenceRegistry.Shared.Sequence(order.Recipe) == null
      || entity is not IBlockEntityContainer { Inventory: { } slots }
      || !slots[input.Slot].Empty
    )
      return false;
    int count = blank.StackSize;
    Player.Hold(blank);
    Player.Interact(entity.Pos);
    return Player.ActiveSlot.Empty
      && slots[input.Slot].Itemstack is { } laid
      && laid.Collectible == blank.Collectible
      && laid.StackSize == count;
  }

  // A station may keep a finished part in the slot its blank stood in, as the blank of the part's next recipe. The
  // player takes it with an empty-handed click on the part, whose box is one the station itself adds.
  private void TakeKept(
    string where,
    BlockEntity entity,
    string station,
    CraftOrder order
  )
  {
    if (entity is not IBlockEntityContainer { Inventory: { } slots })
      return;
    ItemSlot? kept = order
      .Inputs.Where(i => !i.Ingredient.IsTool)
      .Select(i => slots[i.Slot])
      .FirstOrDefault(s =>
        s.Itemstack?.Collectible == order.Product.Collectible
      );
    if (kept == null)
      return;
    (BlockPos cell, string control) =
      HeldPart(entity)
      ?? throw Fail(
        where,
        $"{station} keeps the {order.Product.Collectible.Code} it made and shows no box to take it by."
      );
    Player.UseControl(cell, control);
    if (!kept.Empty)
      throw Fail(
        where,
        $"{station} keeps the {order.Product.Collectible.Code} it made: a click on its {control} with the hand empty does not take it."
      );
  }

  // How far from a station's principal cell a part it holds is looked for, in cells.
  private const int HeldPartReach = 3;

  private (BlockPos Cell, string Control)? HeldPart(BlockEntity entity)
  {
    IControlBoxSource[] sources =
    [
      .. new object[] { entity }
        .Concat(entity.Behaviors)
        .OfType<IControlBoxSource>(),
    ];
    (BlockPos, string)? found = null;
    World.Accessor.WalkBlocks(
      entity.Pos.AddCopy(-HeldPartReach, -HeldPartReach, -HeldPartReach),
      entity.Pos.AddCopy(HeldPartReach, HeldPartReach, HeldPartReach),
      (block, x, y, z) =>
      {
        var cell = new BlockPos(x, y, z, entity.Pos.dimension);
        BlockPos principal = World.Accessor.GetBlockEntity(cell)
          is BlockEntityStructureFiller { Principal: { } owner }
          ? owner
          : cell;
        if (found != null || !principal.Equals(entity.Pos))
          return;
        foreach (
          Cuboidf box in block.GetSelectionBoxes(World.Accessor, cell) ?? []
        )
          if (
            box is CuboidfWithId { Id: { } id }
            && sources.Any(s => s.ControlBoxesOf(id).Count > 0)
          )
          {
            found = (cell, id);
            return;
          }
      }
    );
    return found;
  }

  /// <summary>The listeners a craft hold at <paramref name="crafted"/> leaves silent: those the other
  /// placed stations registered when they were placed, and the line listeners. A listener that
  /// belongs to no placed station, or to the crafted one, is not in the set.</summary>
  /// <param name="crafted">The cell of the station being crafted at.</param>
  private HashSet<long> ListenersBesides(BlockPos crafted)
  {
    HashSet<long> own = _listeners.GetValueOrDefault(crafted) ?? [];
    HashSet<long> silent = [.. _lineListeners];
    foreach ((BlockPos at, HashSet<long> ids) in _listeners)
      if (!at.Equals(crafted))
        silent.UnionWith(ids.Where(id => !own.Contains(id)));
    return silent;
  }

  // A step counted in hits is held once for each hit, one stroke each, as a station that ends the hold on every
  // hit needs; a timed step is one hold of its seconds.
  private void WorkSequence(
    string where,
    BlockEntity entity,
    string station,
    CraftOrder order,
    CraftSequence sequence
  )
  {
    HashSet<long> silent = ListenersBesides(entity.Pos);
    void Slices(int count) =>
      RunSlices(count, TestWorld.GameHoursPerSecond, silent);
    for (int n = 0; n < sequence.Steps.Length; n++)
    {
      CraftStep step = sequence.Steps[n];
      string label = $"step {n + 1} of {sequence.Recipe}";
      ItemStack? tool = Gesture(where, label, step.Tool);
      ItemStack? offhand = Gesture(where, label, step.Offhand);
      Player.Hold(tool);
      Player.HoldOffHand(offhand);
      try
      {
        int holds = Math.Max(step.Hits, 1);
        float seconds =
          (CraftBills.Duration(step, Player.ActiveSlot.Itemstack) / holds)
          + TestPlayer.InteractStepSeconds;
        for (int hold = 0; hold < holds; hold++)
          if (
            !Player.Interact(
              entity.Pos,
              null,
              false,
              false,
              false,
              seconds,
              null,
              Slices
            )
          )
            throw Fail(where, $"{station} does not take the hold of {label}.");
      }
      finally
      {
        if (Holds(Player.ActiveSlot, tool))
        {
          Give(tool);
          Player.Hold(null);
        }
        if (Holds(Player.OffHandSlot, offhand))
        {
          Give(offhand);
          Player.HoldOffHand(null);
        }
      }
    }
  }

  private static bool Holds(ItemSlot slot, ItemStack? tool) =>
    tool != null && slot.Itemstack?.Collectible == tool.Collectible;

  private ItemStack? Gesture(string where, string label, string? pattern)
  {
    if (pattern == null)
      return null;
    ItemStack tool;
    string? drawn;
    try
    {
      tool = SetupTools.Held(World.World, pattern, _pack, out drawn);
    }
    catch (InvalidOperationException e)
    {
      throw Fail(where, $"{label}: {e.Message}");
    }
    if (drawn != null)
      Draw(where, drawn, 1);
    return tool;
  }

  private ItemStack Laid(
    CraftOrder order,
    CraftInput input,
    JObject? with,
    string where
  )
  {
    try
    {
      ItemStack laid = SetupTools.Filled(
        World.World,
        order,
        _pack != null
        && with?[input.Name] == null
        && _pack.Laid(World.World, input) is { } held
          ? held
          : CraftBills.Laid(
            World.World,
            input,
            with,
            CraftBills.Ordinal(order, input)
          )
      );
      if (
        SetupCraftWith.Grade(
          CraftBills.Pick(with, input, CraftBills.Ordinal(order, input))
        ) is
        { } grade
      )
      {
        Grades.Set(laid, grade);
        if (Grades.Of(laid) != grade)
          throw new InvalidOperationException(
            $"with {input.Name}: {laid.Collectible.Code} has no grade {grade} on its ladder."
          );
      }
      return laid;
    }
    catch (InvalidOperationException e)
    {
      throw Fail(where, e.Message);
    }
  }

  private void Stow(IEnumerable<ItemStack> made)
  {
    Player.Hold(null);
    foreach (ItemStack stack in made)
    {
      ItemSlot? held = Player.Hotbar.FirstOrDefault(s =>
        !s.Empty
        && s.Itemstack.Equals(
          World.World,
          stack,
          GlobalConstants.IgnoredStackAttributes
        )
      );
      if (held != null)
        held.Itemstack.StackSize += stack.StackSize;
      else
        Player
          .Hotbar.Where((_, i) => i != Player.ActiveNumber)
          .First(s => s.Empty)
          .Itemstack = stack;
    }
  }
}
#endif
