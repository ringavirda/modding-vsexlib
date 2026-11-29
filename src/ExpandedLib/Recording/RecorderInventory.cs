#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ExpandedLib.Recording;

/// <summary>What the recording player's hotbar, backpack, character and mouse inventories hold, and each change
/// to a slot with the cause the game's own hooks gave it. A change is held until <see cref="Read"/>, so
/// the events of the same tick can name its cause.</summary>
internal sealed class RecorderInventory
{
  /// <summary>One stack as the recording keeps it; the temperature is not part of its identity.</summary>
  internal readonly record struct Stack(
    string Code,
    int Size,
    double Temperature,
    int? Durability
  );

  /// <summary>A move of one stack between the player and a block's open dialog.</summary>
  internal readonly record struct DialogMove(
    long T,
    BlockPos Pos,
    string Block,
    int Slot,
    bool Put,
    string Code,
    int Count
  );

  /// <summary>What <see cref="Read"/> settled: <c>inventory</c> entry fields with their time, and dialog moves.</summary>
  internal sealed class Written
  {
    public List<(long T, JObject Fields)> Entries { get; } = [];
    public List<DialogMove> Moves { get; } = [];
  }

  internal static readonly string[] Classes =
  [
    GlobalConstants.hotBarInvClassName,
    GlobalConstants.backpackInvClassName,
    GlobalConstants.characterInvClassName,
    GlobalConstants.mousecursorInvClassName,
  ];

  private sealed class Watch
  {
    public required string Name;
    public required IInventory Inventory;
    public required Stack?[] Shadow;
    public required Action<int> Handler;
    public BlockPos? Pos;
  }

  private sealed class Change
  {
    public required Watch Watch;
    public required int Slot;
    public required Stack? Before;
    public required Stack? After;
    public required long T;
    public string? Cause;
    public JObject? Detail;
  }

  private readonly record struct Token(string Code, int Size, JObject? Recipe);

  private readonly record struct Container(
    Watch Watch,
    int Slot,
    Stack? Before,
    Stack? After,
    long T,
    string Block
  );

  private readonly IServerPlayer player;
  private readonly IWorldAccessor world;
  private readonly Func<long> now;
  private readonly List<Watch> own = [];
  private readonly Dictionary<IInventory, Watch> opened = [];
  private readonly List<Change> changes = [];
  private readonly List<Token> collected = [];
  private readonly List<Token> crafted = [];
  private readonly List<Container> containers = [];
  private readonly Dictionary<ItemSlot, string> worn = [];
  private IInventory? ground;
  private Action<int>? groundHandler;
  private int drops;
  private bool eaten;

  /// <summary>Takes the slots of the player's inventories as the ones the first <see cref="Read"/> compares
  /// with, and starts watching them. An inventory the player has not got is left out.</summary>
  /// <param name="now">The recording time, in milliseconds.</param>
  public RecorderInventory(
    IServerPlayer player,
    IWorldAccessor world,
    Func<long> now
  )
  {
    this.player = player;
    this.world = world;
    this.now = now;
    foreach (string name in Classes)
      if (player.InventoryManager.GetOwnInventory(name) is { } inventory)
        own.Add(Watching(name, inventory, null));
    ground = player.InventoryManager.GetOwnInventory(
      GlobalConstants.groundInvClassName
    );
    if (ground != null)
    {
      groundHandler = _ => drops++;
      ground.SlotModified += groundHandler;
    }
  }

  /// <summary>Every slot of the player's hotbar, backpack, character and mouse inventories now.</summary>
  /// <returns>One array per inventory that exists, under its class name, each slot its stack as
  /// <c>code</c>, <c>size</c>, <c>temperature</c> and <c>durability</c> or null when empty.</returns>
  public static JObject State(IServerPlayer player, IWorldAccessor world)
  {
    var state = new JObject();
    foreach (string name in Classes)
    {
      if (player.InventoryManager.GetOwnInventory(name) is not { } inventory)
        continue;
      var slots = new JArray();
      for (int i = 0; i < inventory.Count; i++)
        slots.Add(Json(Take(world, inventory[i])));
      state[name] = slots;
    }
    return state;
  }

  /// <summary>Tells the recorder the player ate: a loss of stack in the same tick is an <c>eaten</c> one.</summary>
  public void Ate() => eaten = true;

  /// <summary>Tells the recorder the game is about to wear or break the tool in <paramref name="slot"/>.</summary>
  /// <param name="broken">True for a break; it outranks a wear of the same slot.</param>
  public void Tooled(ItemSlot slot, bool broken)
  {
    if (broken || !worn.ContainsKey(slot))
      worn[slot] = broken ? "break" : "wear";
  }

  /// <summary>Tells the recorder the game gave the player a collected stack.</summary>
  public void Collected(ItemStack stack)
  {
    if (stack.Collectible != null)
      collected.Add(
        new Token(stack.Collectible.Code.ToString(), stack.StackSize, null)
      );
  }

  /// <summary>Tells the recorder the game gave the player a crafted stack.</summary>
  /// <param name="recipe">The recipe it came from, or null.</param>
  public void Crafted(ItemStack stack, JObject? recipe)
  {
    if (stack.Collectible != null)
      crafted.Add(
        new Token(stack.Collectible.Code.ToString(), stack.StackSize, recipe)
      );
  }

  /// <summary>Stops watching every inventory. Does nothing when already stopped.</summary>
  public void Detach()
  {
    foreach (Watch watch in own.Concat(opened.Values))
      watch.Inventory.SlotModified -= watch.Handler;
    own.Clear();
    opened.Clear();
    if (ground != null && groundHandler != null)
      ground.SlotModified -= groundHandler;
    ground = null;
  }

  /// <summary>Settles the changes since the last call.</summary>
  /// <returns>One entry for each change of a player slot in code, size or durability, holding <c>inventory</c>,
  /// <c>slot</c>, <c>before</c>, <c>after</c> and <c>cause</c>: <c>pickup</c> and <c>craft</c> when the game
  /// pushed the event for the stack, <c>drop</c> when the ground slot was written, <c>dialog</c> when a block's open
  /// inventory moved the same code the other way, <c>eaten</c>, <c>wear</c> and <c>break</c> when the game was about
  /// to do it, else <c>unknown</c>; and the dialog moves.</returns>
  public Written Read()
  {
    Sync();
    var written = new Written();
    Claim(collected, "pickup");
    Claim(crafted, "craft");
    foreach (Change c in changes.Where(c => c.Cause == null && Lost(c)))
    {
      if (drops == 0)
        break;
      drops--;
      c.Cause = "drop";
    }
    foreach (Container box in containers)
      Dialog(box, written);
    foreach (Change c in changes)
      written.Entries.Add((c.T, Fields(c)));
    changes.Clear();
    containers.Clear();
    collected.Clear();
    crafted.Clear();
    worn.Clear();
    drops = 0;
    eaten = false;
    return written;
  }

  private void Sync()
  {
    var open = new HashSet<IInventory>();
    foreach (IInventory inventory in player.InventoryManager.OpenedInventories)
      if (
        inventory is InventoryBase { Pos: { } pos } and not InventoryBasePlayer
      )
      {
        open.Add(inventory);
        if (!opened.ContainsKey(inventory))
          opened[inventory] = Watching(
            inventory.ClassName,
            inventory,
            pos.Copy()
          );
      }
    foreach (
      IInventory gone in opened.Keys.Where(i => !open.Contains(i)).ToList()
    )
    {
      gone.SlotModified -= opened[gone].Handler;
      opened.Remove(gone);
    }
  }

  private Watch Watching(string name, IInventory inventory, BlockPos? pos)
  {
    var shadow = new Stack?[inventory.Count];
    for (int i = 0; i < shadow.Length; i++)
      shadow[i] = Take(world, inventory[i]);
    var watch = new Watch
    {
      Name = name,
      Inventory = inventory,
      Shadow = shadow,
      Handler = _ => { },
      Pos = pos,
    };
    watch.Handler = slot => Modified(watch, slot);
    inventory.SlotModified += watch.Handler;
    return watch;
  }

  private void Modified(Watch watch, int slot)
  {
    if (
      slot < 0
      || slot >= watch.Shadow.Length
      || watch.Inventory[slot] is not { } item
    )
      return;
    Stack? before = watch.Shadow[slot];
    Stack? after = Take(world, item);
    watch.Shadow[slot] = after;
    if (Same(before, after))
      return;
    long t = now();
    if (watch.Pos is { } pos)
    {
      containers.Add(
        new Container(
          watch,
          slot,
          before,
          after,
          t,
          world.BlockAccessor.GetBlock(pos).Code.ToString()
        )
      );
      return;
    }
    var change = new Change
    {
      Watch = watch,
      Slot = slot,
      Before = before,
      After = after,
      T = t,
    };
    if (worn.TryGetValue(item, out string? tool))
      change.Cause = tool;
    else if (eaten && Lost(change))
      change.Cause = "eaten";
    changes.Add(change);
  }

  private void Claim(List<Token> tokens, string cause)
  {
    foreach (Token token in tokens)
    {
      Change? match = changes.FirstOrDefault(c =>
        c.Cause == null && Gained(c) && c.After!.Value.Code == token.Code
      );
      if (match == null)
        continue;
      match.Cause = cause;
      if (token.Recipe != null)
        match.Detail = new JObject { ["recipe"] = token.Recipe };
    }
  }

  private void Dialog(Container box, Written written)
  {
    bool put = box.After is { } held && Gained(box.Before, held);
    string? code = put ? box.After!.Value.Code : box.Before?.Code;
    if (code == null)
      return;
    Change? match = changes.FirstOrDefault(c =>
      c.Cause == null
      && (
        put
          ? Lost(c) && c.Before!.Value.Code == code
          : Gained(c) && c.After!.Value.Code == code
      )
    );
    if (match == null)
      return;
    match.Cause = "dialog";
    match.Detail = new JObject
    {
      ["block"] = box.Block,
      ["pos"] = new JArray(box.Watch.Pos!.X, box.Watch.Pos.Y, box.Watch.Pos.Z),
    };
    int count = put ? box.After!.Value.Size - (box.Before?.Size ?? 0) : 0;
    written.Moves.Add(
      new DialogMove(
        box.T,
        box.Watch.Pos,
        box.Block,
        box.Slot,
        put,
        code,
        count
      )
    );
  }

  private static JObject Fields(Change change)
  {
    var fields = new JObject
    {
      ["inventory"] = change.Watch.Name,
      ["slot"] = change.Slot,
      ["before"] = Json(change.Before),
      ["after"] = Json(change.After),
      ["cause"] = change.Cause ?? "unknown",
    };
    if (change.Detail != null)
      fields.Merge(change.Detail);
    return fields;
  }

  private static bool Same(Stack? a, Stack? b) =>
    a is not { } x || b is not { } y
      ? a == null && b == null
      : x.Code == y.Code && x.Size == y.Size && x.Durability == y.Durability;

  private static bool Gained(Change c) =>
    c.After is { } after && Gained(c.Before, after);

  private static bool Gained(Stack? before, Stack after) =>
    before is not { } b || b.Code != after.Code || after.Size > b.Size;

  private static bool Lost(Change c) =>
    c.Before is { } before
    && (
      c.After is not { } after
      || after.Code != before.Code
      || after.Size < before.Size
    );

  private static Stack? Take(IWorldAccessor world, ItemSlot slot)
  {
    ItemStack? stack = slot.Itemstack;
    if (stack?.Collectible == null)
      return null;
    CollectibleObject item = stack.Collectible;
    return new Stack(
      item.Code.ToString(),
      stack.StackSize,
      item.GetTemperature(world, stack),
      item.GetMaxDurability(stack) > 0
        ? item.GetRemainingDurability(stack)
        : null
    );
  }

  private static JToken Json(Stack? stack) =>
    stack is not { } s
      ? JValue.CreateNull()
      : new JObject
      {
        ["code"] = s.Code,
        ["size"] = s.Size,
        ["temperature"] = Math.Round(s.Temperature, 1),
        ["durability"] = s.Durability,
      };
}
#endif
