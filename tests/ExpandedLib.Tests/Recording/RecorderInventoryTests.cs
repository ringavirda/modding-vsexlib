#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExpandedLib.Recording;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A crafting grid that exposes the recipe it matched as the game's does.</summary>
internal sealed class FakeGrid(int slots, string id, ICoreAPI api)
  : InventoryGeneric(slots, id, api)
{
  public GridRecipe? MatchingRecipe;
}

/// <summary>Pins the <c>inventory</c> entries of the server half: the header's slots, the change that gives an entry
/// and the ones that do not, each cause the game's hooks name, the dialog move, and the removal of every
/// subscription.</summary>
public sealed class RecorderInventoryTests : IDisposable
{
  private readonly BlockPos ChestAt = new(103, 64, 200);

  private readonly RecorderRig _rig = new();
  private readonly Item _ore;
  private readonly Item _ingot;
  private readonly Item _axe;
  private readonly InventoryGeneric _hotbar;
  private readonly InventoryGeneric _backpack;
  private readonly InventoryGeneric _character;
  private readonly InventoryGeneric _mouse;
  private readonly InventoryGeneric _ground;
  private readonly FakeGrid _grid;

  public RecorderInventoryTests()
  {
    _ore = _rig.World.RegisterItem("game:ore-iron");
    _ingot = _rig.World.RegisterItem("game:ingot-iron");
    _axe = _rig.World.RegisterItem("game:axe-iron");
    _axe.Durability = 100;
    _hotbar = Own("hotbar");
    _mouse = Own("mouse");
    _backpack = Add(
      "backpack",
      TestInventory.Of(_rig.World, 4, Id("backpack"))
    );
    _character = Add(
      "character",
      TestInventory.Of(_rig.World, 3, Id("character"))
    );
    _ground = Add("ground", TestInventory.Of(_rig.World, 1, Id("ground")));
    _grid = new FakeGrid(9, Id("craftinggrid"), _rig.World.Api);
    Add("craftinggrid", _grid);
    _rig.Player.Entity.EntityId = 7;
    _rig.World.Mods.Register(_rig.System);
  }

  public void Dispose() => _rig.Dispose();

  private string Id(string name) => $"{name}-{_rig.Player.PlayerUID}";

  private InventoryGeneric Own(string name) =>
    (InventoryGeneric)_rig.Player.InventoryManager.GetOwnInventory(name);

  private InventoryGeneric Add(string name, InventoryGeneric inventory)
  {
    _rig.Player.InventoryManager.Inventories[Id(name)] = inventory;
    return inventory;
  }

  private IReadOnlyList<JObject> Of(string kind) =>
    [.. _rig.Entries().Where(e => (string?)e["kind"] == kind)];

  private void Wait(int ms) => _rig.World.AdvanceBlockEntityTime(ms);

  private void BeginSettled()
  {
    _rig.Begin();
    Wait(300);
  }

  private static void Set(
    InventoryGeneric inventory,
    int slot,
    ItemStack? stack
  )
  {
    inventory[slot].Itemstack = stack;
    inventory[slot].MarkDirty();
  }

  private JObject Header() =>
    (JObject)
      JObject.Parse(
        _rig.Channels.SentToClients.OfType<RecorderControlPacket>()
          .First(c => c.Op == RecorderOp.Start)
          .HeaderJson
      )["inventory"]!;

  private void Push(string name, ItemStack stack, long entityId = 7)
  {
    var tree = new TreeAttribute();
    tree["itemstack"] = new ItemstackAttribute(stack);
    tree["byentityid"] = new LongAttribute(entityId);
    Push(name, tree);
  }

  private void Push(string name, IAttribute tree)
  {
    var listener = _rig
      .World.Api.Event.ReceivedCalls()
      .Where(c =>
        c.GetMethodInfo().Name == nameof(IEventAPI.RegisterEventBusListener)
      )
      .Select(c => (EventBusListenerDelegate)c.GetArguments()[0]!)
      .Last();
    var handling = EnumHandling.PassThrough;
    listener(name, ref handling, tree);
  }

  private InventoryGeneric Chest()
  {
    _rig.Put(ChestAt, "game:chest", 55);
    InventoryGeneric chest = TestInventory.Of(_rig.World, 5, "chest-1");
    chest.Pos = ChestAt;
    _rig.Player.InventoryManager.OpenInventory(chest);
    return chest;
  }

  private static void Fire(InventoryBase inventory, int slot) =>
    (
      (Action<int>)
        typeof(InventoryBase)
          .GetField(
            "SlotModified",
            BindingFlags.NonPublic | BindingFlags.Instance
          )!
          .GetValue(inventory)!
    )(slot);

  private static int Handlers(InventoryBase inventory) =>
    (
      (Delegate?)
        typeof(InventoryBase)
          .GetField(
            "SlotModified",
            BindingFlags.NonPublic | BindingFlags.Instance
          )!
          .GetValue(inventory)
    )
      ?.GetInvocationList()
      .Length ?? 0;

  // Fails when the header leaves an inventory out, reads another's slots, or writes an empty slot as a stack.
  [Fact]
  public void The_header_holds_every_slot_of_the_four_inventories()
  {
    _hotbar[2].Itemstack = new ItemStack(_ore, 4);
    _backpack[1].Itemstack = new ItemStack(_ingot, 2);
    _character[2].Itemstack = new ItemStack(_axe, 1);
    _mouse[0].Itemstack = new ItemStack(_ore, 9);
    _rig.Begin();

    JObject header = Header();

    Assert.Equal(
      ["hotbar", "backpack", "character", "mouse"],
      header.Properties().Select(p => p.Name)
    );
    Assert.Equal(12, header["hotbar"]!.Count());
    Assert.Equal(4, header["backpack"]!.Count());
    Assert.Equal(3, header["character"]!.Count());
    Assert.Equal(1, header["mouse"]!.Count());
    Assert.Equal("game:ore-iron", (string?)header["hotbar"]![2]!["code"]);
    Assert.Equal(4, (int)header["hotbar"]![2]!["size"]!);
    Assert.Equal("game:ingot-iron", (string?)header["backpack"]![1]!["code"]);
    Assert.Equal(100, (int)header["character"]![2]!["durability"]!);
    Assert.Equal(9, (int)header["mouse"]![0]!["size"]!);
    Assert.Equal(JTokenType.Null, header["hotbar"]![0]!.Type);
  }

  // Fails when a slot change is not written, or is written with the before and after swapped.
  [Fact]
  public void A_slot_change_gives_one_entry_with_before_and_after()
  {
    BeginSettled();

    Set(_hotbar, 3, new ItemStack(_ore, 2));
    Wait(300);
    Set(_hotbar, 3, new ItemStack(_ore, 5));
    Wait(300);

    IReadOnlyList<JObject> entries = Of("inventory");
    Assert.Equal(2, entries.Count);
    JObject first = entries[0];
    Assert.Equal("hotbar", (string?)first["inventory"]);
    Assert.Equal(3, (int)first["slot"]!);
    Assert.Equal(JTokenType.Null, first["before"]!.Type);
    Assert.Equal("game:ore-iron", (string?)first["after"]!["code"]);
    Assert.Equal(2, (int)first["after"]!["size"]!);
    Assert.Equal(2, (int)entries[1]["before"]!["size"]!);
    Assert.Equal(5, (int)entries[1]["after"]!["size"]!);
    Assert.NotNull(first["costMs"]);
  }

  // Fails when a change in a backpack, character or mouse slot is not watched, or is named for another inventory.
  [Fact]
  public void Every_own_inventory_names_itself_in_its_entries()
  {
    BeginSettled();

    Set(_backpack, 1, new ItemStack(_ore, 1));
    Set(_character, 2, new ItemStack(_ore, 1));
    Set(_mouse, 0, new ItemStack(_ore, 1));
    Wait(300);

    Assert.Equal(
      ["backpack:1", "character:2", "mouse:0"],
      Of("inventory")
        .Select(e => $"{(string?)e["inventory"]}:{(int)e["slot"]!}")
    );
  }

  // Fails when a tick with nothing changed writes an entry, or a slot marked dirty with the same stack does.
  [Fact]
  public void An_unchanged_tick_and_an_unchanged_slot_give_none()
  {
    _hotbar[1].Itemstack = new ItemStack(_ore, 3);
    BeginSettled();

    Wait(600);
    _hotbar[1].MarkDirty();
    Wait(300);

    Assert.Empty(Of("inventory"));
  }

  // Fails when the temperature is part of what makes a change.
  [Fact]
  public void A_temperature_only_change_gives_none()
  {
    ItemStack stack = new(_ingot, 1);
    _hotbar[1].Itemstack = stack;
    BeginSettled();

    _ingot.SetTemperature(_rig.World.Api.World, stack, 900f);
    _hotbar[1].MarkDirty();
    Wait(300);

    Assert.Empty(Of("inventory"));
  }

  // Fails when a change of size alone is not a change.
  [Fact]
  public void A_size_only_change_gives_an_entry()
  {
    _hotbar[1].Itemstack = new ItemStack(_ore, 3);
    BeginSettled();

    _hotbar[1].Itemstack.StackSize = 4;
    _hotbar[1].MarkDirty();
    Wait(300);

    Assert.Equal(4, (int)Assert.Single(Of("inventory"))["after"]!["size"]!);
  }

  // Fails when a change of durability alone is not a change.
  [Fact]
  public void A_durability_only_change_gives_an_entry()
  {
    ItemStack stack = new(_axe, 1);
    _hotbar[1].Itemstack = stack;
    BeginSettled();

    _axe.SetDurability(stack, 90);
    _hotbar[1].MarkDirty();
    Wait(300);

    JObject entry = Assert.Single(Of("inventory"));
    Assert.Equal(100, (int)entry["before"]!["durability"]!);
    Assert.Equal(90, (int)entry["after"]!["durability"]!);
  }

  // Fails when a change nobody hooked is given a cause.
  [Fact]
  public void A_change_with_no_hook_is_unknown()
  {
    _hotbar[1].Itemstack = new ItemStack(_ore, 3);
    BeginSettled();

    Set(_hotbar, 1, null);
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when the collected event is not read, or its stack is not matched to the slot it landed in.
  [Fact]
  public void A_collected_stack_is_a_pickup()
  {
    BeginSettled();

    Set(_hotbar, 4, new ItemStack(_ore, 2));
    Push("onitemcollected", new ItemStack(_ore, 2));
    Wait(300);

    Assert.Equal("pickup", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when the event's code is not compared with the change's, so any gain takes the cause.
  [Fact]
  public void A_collected_event_of_another_code_leaves_the_change_unknown()
  {
    BeginSettled();

    Set(_hotbar, 4, new ItemStack(_ore, 2));
    Push("onitemcollected", new ItemStack(_ingot, 2));
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when an event of another entity is taken for the recording player's.
  [Fact]
  public void A_collected_event_of_another_entity_is_not_the_players()
  {
    BeginSettled();

    Set(_hotbar, 4, new ItemStack(_ore, 2));
    Push("onitemcollected", new ItemStack(_ore, 2), entityId: 8);
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when a loss is given a pickup, which only a gain can be.
  [Fact]
  public void A_collected_event_does_not_claim_a_loss()
  {
    _hotbar[4].Itemstack = new ItemStack(_ore, 2);
    BeginSettled();

    Set(_hotbar, 4, null);
    Push("onitemcollected", new ItemStack(_ore, 2));
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when a pickup event is allowed to claim a change that only shrank a stack of its code.
  [Fact]
  public void A_collected_event_does_not_claim_a_smaller_stack_of_its_code()
  {
    _hotbar[4].Itemstack = new ItemStack(_ore, 5);
    BeginSettled();

    Set(_hotbar, 4, new ItemStack(_ore, 3));
    Push("onitemcollected", new ItemStack(_ore, 2));
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when the crafted event is not read or the recipe is left out.
  [Fact]
  public void A_crafted_stack_is_a_craft_with_its_output()
  {
    BeginSettled();

    Set(_mouse, 0, new ItemStack(_ingot, 1));
    Push("onitemcrafted", new ItemStack(_ingot, 1));
    Wait(300);

    JObject entry = Assert.Single(Of("inventory"));
    Assert.Equal("craft", (string?)entry["cause"]);
    Assert.Equal("game:ingot-iron", (string?)entry["recipe"]!["output"]);
    Assert.Null(entry["recipe"]!["name"]);
  }

  // Fails when the matched recipe of the crafting grid is not read, or its name is written as something else.
  [Fact]
  public void A_craft_names_the_recipe_the_grid_matched()
  {
    _grid.MatchingRecipe = new GridRecipe
    {
      Name = new AssetLocation("game:ingot-iron"),
    };
    BeginSettled();

    Set(_mouse, 0, new ItemStack(_ingot, 1));
    Push("onitemcrafted", new ItemStack(_ingot, 1));
    Wait(300);

    Assert.Equal(
      "game:ingot-iron",
      (string?)Assert.Single(Of("inventory"))["recipe"]!["name"]
    );
  }

  // Fails when the ground slot's write is not a drop, or the loss it pairs with is not the player's slot.
  [Fact]
  public void A_loss_with_a_ground_write_is_a_drop()
  {
    _hotbar[4].Itemstack = new ItemStack(_ore, 2);
    BeginSettled();

    Set(_hotbar, 4, null);
    _ground[0].MarkDirty();
    Wait(300);

    Assert.Equal("drop", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when a loss is a drop without a ground write in its tick.
  [Fact]
  public void A_loss_without_a_ground_write_is_not_a_drop()
  {
    _hotbar[4].Itemstack = new ItemStack(_ore, 2);
    BeginSettled();

    Set(_hotbar, 4, null);
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when one ground write is spent on more than one loss.
  [Fact]
  public void One_ground_write_is_one_drop()
  {
    _hotbar[4].Itemstack = new ItemStack(_ore, 2);
    _hotbar[5].Itemstack = new ItemStack(_ore, 2);
    BeginSettled();

    Set(_hotbar, 4, null);
    _ground[0].MarkDirty();
    Set(_hotbar, 5, null);
    Wait(300);

    Assert.Equal(
      ["drop", "unknown"],
      Of("inventory").Select(e => (string?)e["cause"])
    );
  }

  private RecorderEating Eating() =>
    _rig
      .Player.Entity.ReceivedCalls()
      .Where(c => c.GetMethodInfo().Name == nameof(Entity.AddBehavior))
      .Select(c => c.GetArguments()[0])
      .OfType<RecorderEating>()
      .Last();

  // Fails when the saturation call is not noted, or a loss in its tick is not eaten.
  [Fact]
  public void A_loss_after_the_player_ate_is_eaten()
  {
    _hotbar[4].Itemstack = new ItemStack(_ore, 2);
    BeginSettled();

    Eating().OnEntityReceiveSaturation(100);
    _hotbar[4].Itemstack.StackSize = 1;
    _hotbar[4].MarkDirty();
    Wait(300);

    Assert.Equal("eaten", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when eating gives its cause to a gain as well as a loss.
  [Fact]
  public void Eating_does_not_name_a_gain()
  {
    BeginSettled();

    Eating().OnEntityReceiveSaturation(100);
    Set(_hotbar, 4, new ItemStack(_ore, 1));
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when the eaten note outlives its tick.
  [Fact]
  public void The_eaten_note_ends_with_the_tick()
  {
    _hotbar[4].Itemstack = new ItemStack(_ore, 2);
    BeginSettled();

    Eating().OnEntityReceiveSaturation(100);
    Wait(300);
    Set(_hotbar, 4, null);
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  private void Patch(Entity? by, ItemSlot slot, bool broken)
  {
    IWorldAccessor world = _rig.World.Api.World;
    if (broken)
      RecorderToolPatches.Break.Prefix(world, by!, slot);
    else
      RecorderToolPatches.Wear.Prefix(world, by!, slot);
  }

  // Fails when the damage prefix does not reach the recorder, or the durability change is not a wear.
  [Fact]
  public void A_tool_the_game_wears_is_a_wear()
  {
    ItemStack stack = new(_axe, 1);
    _hotbar[1].Itemstack = stack;
    BeginSettled();

    Patch(_rig.Player.Entity, _hotbar[1], false);
    _axe.SetDurability(stack, 99);
    _hotbar[1].MarkDirty();
    Wait(300);

    Assert.Equal("wear", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when the destroy prefix does not reach the recorder, or the emptied slot is not a break.
  [Fact]
  public void A_tool_the_game_destroys_is_a_break()
  {
    _hotbar[1].Itemstack = new ItemStack(_axe, 1);
    BeginSettled();

    Patch(_rig.Player.Entity, _hotbar[1], true);
    Set(_hotbar, 1, null);
    Wait(300);

    Assert.Equal("break", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when a break does not outrank a wear of the slot, or a wear after a break replaces it.
  [Fact]
  public void A_break_outranks_a_wear_in_either_order()
  {
    _hotbar[1].Itemstack = new ItemStack(_axe, 1);
    _hotbar[2].Itemstack = new ItemStack(_axe, 1);
    BeginSettled();

    Patch(_rig.Player.Entity, _hotbar[1], false);
    Patch(_rig.Player.Entity, _hotbar[1], true);
    Patch(_rig.Player.Entity, _hotbar[2], true);
    Patch(_rig.Player.Entity, _hotbar[2], false);
    Set(_hotbar, 1, null);
    Set(_hotbar, 2, null);
    Wait(300);

    Assert.Equal(
      ["break", "break"],
      Of("inventory").Select(e => (string?)e["cause"])
    );
  }

  // Fails when a tool another entity wears is taken for the player's.
  [Fact]
  public void A_tool_a_non_player_entity_wears_is_unknown()
  {
    ItemStack stack = new(_axe, 1);
    _hotbar[1].Itemstack = stack;
    BeginSettled();

    var animal = Substitute.For<Entity>();
    animal.EntityId = _rig.Player.Entity.EntityId;
    Patch(animal, _hotbar[1], false);
    _axe.SetDurability(stack, 99);
    _hotbar[1].MarkDirty();
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when the wear of a slot is given to a change of another slot.
  [Fact]
  public void A_wear_is_kept_to_its_slot()
  {
    _hotbar[1].Itemstack = new ItemStack(_axe, 1);
    _hotbar[2].Itemstack = new ItemStack(_ore, 2);
    BeginSettled();

    Patch(_rig.Player.Entity, _hotbar[1], false);
    _hotbar[2].Itemstack.StackSize = 1;
    _hotbar[2].MarkDirty();
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when a put into a block's dialog is not a dialog change with the block, or has no window step.
  [Fact]
  public void A_put_into_a_dialog_is_a_dialog_cause_and_a_window_step()
  {
    _hotbar[1].Itemstack = new ItemStack(_ore, 5);
    InventoryGeneric chest = Chest();
    BeginSettled();

    Set(_hotbar, 1, null);
    Set(chest, 2, new ItemStack(_ore, 5));
    Wait(300);

    JObject entry = Assert.Single(Of("inventory"));
    Assert.Equal("dialog", (string?)entry["cause"]);
    Assert.Equal("game:chest", (string?)entry["block"]);
    Assert.Equal([103, 64, 200], entry["pos"]!.Select(v => (int)v));
    JObject action = Assert.Single(
      Of("action"),
      a => a["step"]!["window"] != null
    );
    Assert.Equal(
      """{"window":{"at":[3,0,0],"put":{"slot":2,"stack":"game:ore-iron","count":5}}}""",
      action["step"]!.ToString(Newtonsoft.Json.Formatting.None)
    );
    Assert.Equal("game:chest", (string?)action["result"]!["block"]);
  }

  // Fails when a take from a block's dialog is written as a put, or its slot is the player's.
  [Fact]
  public void A_take_from_a_dialog_is_a_dialog_cause_and_a_take_step()
  {
    InventoryGeneric chest = Chest();
    chest[3].Itemstack = new ItemStack(_ingot, 2);
    BeginSettled();

    Set(chest, 3, null);
    Set(_hotbar, 6, new ItemStack(_ingot, 2));
    Wait(300);

    Assert.Equal("dialog", (string?)Assert.Single(Of("inventory"))["cause"]);
    JObject action = Assert.Single(
      Of("action"),
      a => a["step"]!["window"] != null
    );
    Assert.Equal(
      """{"window":{"at":[3,0,0],"take":{"slot":3}}}""",
      action["step"]!.ToString(Newtonsoft.Json.Formatting.None)
    );
  }

  // Fails when a dialog change takes any player change as its own, whatever the code.
  [Fact]
  public void A_dialog_change_of_another_code_names_nothing()
  {
    _hotbar[1].Itemstack = new ItemStack(_ore, 5);
    InventoryGeneric chest = Chest();
    BeginSettled();

    Set(_hotbar, 1, null);
    Set(chest, 2, new ItemStack(_ingot, 5));
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
    Assert.DoesNotContain(Of("action"), a => a["step"]!["window"] != null);
  }

  // Fails when a change in a dialog that was not open at the tick is watched.
  [Fact]
  public void A_closed_dialog_is_not_watched()
  {
    _hotbar[1].Itemstack = new ItemStack(_ore, 5);
    InventoryGeneric chest = Chest();
    BeginSettled();
    _rig.Player.InventoryManager.CloseInventory(chest);
    Wait(300);

    Set(_hotbar, 1, null);
    Set(chest, 2, new ItemStack(_ore, 5));
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
    Assert.Equal(0, Handlers(chest));
  }

  // Fails when an event of another name is read as a pickup.
  [Fact]
  public void An_event_of_another_name_is_not_read()
  {
    BeginSettled();

    Set(_hotbar, 4, new ItemStack(_ore, 2));
    Push("onitemsmelted", new ItemStack(_ore, 2));
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when an event with no stack in its tree is not skipped.
  [Fact]
  public void An_event_with_no_stack_is_not_read()
  {
    BeginSettled();

    Set(_hotbar, 4, new ItemStack(_ore, 2));
    Push(
      "onitemcollected",
      new TreeAttribute { ["byentityid"] = new LongAttribute(7) }
    );
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when a stack the event carries unresolved is not resolved before its code is read.
  [Fact]
  public void A_collected_stack_not_yet_resolved_is_still_a_pickup()
  {
    BeginSettled();

    Set(_hotbar, 4, new ItemStack(_ore, 2));
    Push(
      "onitemcollected",
      new ItemStack
      {
        Id = _ore.ItemId,
        Class = EnumItemClass.Item,
        StackSize = 2,
      }
    );
    Wait(300);

    Assert.Equal("pickup", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when a slot index the shadow has no room for is read, whichever side of the range it is on.
  [Theory]
  [InlineData(-1)]
  [InlineData(12)]
  public void A_slot_outside_the_inventory_is_ignored(int slot)
  {
    BeginSettled();

    Fire(_hotbar, slot);
    Wait(300);

    Assert.Empty(Of("inventory"));
  }

  // Fails when a note of the game wearing a tool is taken on a client's world.
  [Fact]
  public void A_wear_on_the_client_side_is_ignored()
  {
    ItemStack stack = new(_axe, 1);
    _hotbar[1].Itemstack = stack;
    BeginSettled();
    _rig.World.Api.Side.Returns(EnumAppSide.Client);

    Patch(_rig.Player.Entity, _hotbar[1], false);
    _axe.SetDurability(stack, 99);
    _hotbar[1].MarkDirty();
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when a wear by a player who is not recording is handed to this recording.
  [Fact]
  public void A_wear_by_another_player_is_not_this_ones()
  {
    ItemStack stack = new(_axe, 1);
    _hotbar[1].Itemstack = stack;
    BeginSettled();
    var other = Substitute.For<EntityPlayer>();
    other.EntityId = 99;

    Patch(other, _hotbar[1], false);
    _axe.SetDurability(stack, 99);
    _hotbar[1].MarkDirty();
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when a put counts the whole stack of the chest's slot and not what was added to it.
  [Fact]
  public void A_put_onto_a_part_filled_slot_counts_what_was_added()
  {
    _hotbar[1].Itemstack = new ItemStack(_ore, 5);
    InventoryGeneric chest = Chest();
    chest[2].Itemstack = new ItemStack(_ore, 2);
    BeginSettled();

    Set(_hotbar, 1, new ItemStack(_ore, 2));
    Set(chest, 2, new ItemStack(_ore, 5));
    Wait(300);

    JObject action = Assert.Single(
      Of("action"),
      a => a["step"]!["window"] != null
    );
    Assert.Equal(3, (int)action["step"]!["window"]!["put"]!["count"]!);
  }

  // Fails when a block inventory with no position is watched as a dialog.
  [Fact]
  public void An_opened_inventory_with_no_position_is_not_watched()
  {
    InventoryGeneric other = TestInventory.Of(_rig.World, 5, "other-1");
    _rig.Player.InventoryManager.OpenInventory(other);
    BeginSettled();
    Wait(300);

    Assert.Equal(0, Handlers(other));
  }

  // Fails when a take takes any player gain as its own, whatever the code.
  [Fact]
  public void A_take_of_another_code_names_nothing()
  {
    InventoryGeneric chest = Chest();
    chest[3].Itemstack = new ItemStack(_ingot, 2);
    BeginSettled();

    Set(chest, 3, null);
    Set(_hotbar, 6, new ItemStack(_ore, 2));
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
    Assert.DoesNotContain(Of("action"), a => a["step"]!["window"] != null);
  }

  // Fails when a wear noted in one tick is kept for the next.
  [Fact]
  public void A_wear_is_kept_to_its_tick()
  {
    ItemStack stack = new(_axe, 1);
    _hotbar[1].Itemstack = stack;
    BeginSettled();

    Patch(_rig.Player.Entity, _hotbar[1], false);
    Wait(300);
    _axe.SetDurability(stack, 99);
    _hotbar[1].MarkDirty();
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when a collected event of one tick is kept for the next.
  [Fact]
  public void A_collected_event_is_kept_to_its_tick()
  {
    BeginSettled();

    Push("onitemcollected", new ItemStack(_ore, 2));
    Wait(300);
    Set(_hotbar, 4, new ItemStack(_ore, 2));
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when a crafted event of one tick is kept for the next.
  [Fact]
  public void A_crafted_event_is_kept_to_its_tick()
  {
    BeginSettled();

    Push("onitemcrafted", new ItemStack(_ingot, 1));
    Wait(300);
    Set(_mouse, 0, new ItemStack(_ingot, 1));
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when a ground write of one tick is kept for the next.
  [Fact]
  public void A_ground_write_is_kept_to_its_tick()
  {
    _hotbar[4].Itemstack = new ItemStack(_ore, 2);
    BeginSettled();

    _ground[0].MarkDirty();
    Wait(300);
    Set(_hotbar, 4, null);
    Wait(300);

    Assert.Equal("unknown", (string?)Assert.Single(Of("inventory"))["cause"]);
  }

  // Fails when a recording that ends leaves a subscription on an inventory, a dialog or the event bus.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void Ending_the_recording_removes_every_subscription(bool disconnect)
  {
    InventoryGeneric chest = Chest();
    InventoryBase[] watched = [_hotbar, _backpack, _character, _mouse, _ground];
    int[] before = [.. watched.Select(Handlers)];
    BeginSettled();
    Wait(300);
    Assert.All(
      watched.Zip(before),
      p => Assert.Equal(p.Second + 1, Handlers(p.First))
    );
    Assert.Equal(1, Handlers(chest));

    if (disconnect)
      _rig.World.Api.Event.PlayerDisconnect += Raise.Event<PlayerDelegate>(
        _rig.Player
      );
    else
      _rig.System.Stop(_rig.Player);

    Assert.All(
      watched.Zip(before),
      p => Assert.Equal(p.Second, Handlers(p.First))
    );
    Assert.Equal(0, Handlers(chest));
    _rig.Player.Entity.Received().RemoveBehavior(Eating());
    _rig.World.Api.Event.Received()
      .UnregisterEventBusListener(Arg.Any<EventBusListenerDelegate>());
  }
}
#endif
