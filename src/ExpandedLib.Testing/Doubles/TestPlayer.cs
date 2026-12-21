using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Scenarios;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ExpandedLib.Testing;

/// <summary>
/// A player with a real hotbar, backed by a substituted <see cref="IPlayer"/>/
/// <see cref="EntityPlayer"/> whose active slot is the hotbar's slot at the active number.
/// </summary>
/// <remarks>The world answers <see cref="IWorldAccessor.PlayerByUid"/> for this player's uid with
/// <see cref="Player"/>, so <see cref="EntityPlayer.Player"/> resolves to it, as the game's
/// right-click construction reads it. Its inventory manager holds <see cref="Hotbar"/> and
/// <see cref="Mouse"/> under the engine's ids, and <c>OpenInventory</c>/<c>CloseInventory</c> add
/// and drop an inventory there and run its own <c>Open</c>/<c>Close</c>; <c>ActiveHotbarSlot</c>
/// answers <see cref="Hotbar"/>'s slot at <c>ActiveHotbarSlotNumber</c>. <c>TryGiveItemstack</c>
/// fills <see cref="Hotbar"/> as the game does: it merges into the held stack, fills the first
/// empty slot among the first ten (the skill and off hand slots only for a stack stored there),
/// drops a stack too hot to hold, sets the given stack's size to 0 once all of it is placed, and
/// returns false for a null or empty stack or when nothing is placed. A change to the active slot
/// raised through <c>ItemSlot.MarkDirty</c> drops a too hot stack there; a stack put in the slot
/// directly, through <see cref="Hold"/> or <c>Itemstack</c>, is not checked.</remarks>
public sealed class TestPlayer {
  /// <summary>The live scenario runner's tick, the step of a held interaction, in seconds.</summary>
  public const float InteractStepSeconds = 0.1f;

  /// <summary>Seconds between two starts of a block use while the button stays down, the client's
  /// <c>BuildRepeatDelay</c>.</summary>
  public const float RestartSeconds = 0.25f;

  private const float TickSeconds = 0.05f;

  private const int OffHandIndex = 11;

  /// <summary>The hotbar slots <see cref="Select"/> chooses among, numbered from 0.</summary>
  public const int HotbarSlots = 10;

  private readonly TestWorld _world;
  private int _activeNumber;

  private TestPlayer(
    TestWorld world,
    IPlayer player,
    IServerPlayer? serverPlayer,
    EntityPlayer entity,
    InventoryGeneric hotbar,
    InventoryGeneric mouse
  ) {
    _world = world;
    Player = player;
    ServerPlayer = serverPlayer;
    Entity = entity;
    Hotbar = hotbar;
    Mouse = mouse;
  }

  /// <summary>The substituted player, valid on every lane.</summary>
  public IPlayer Player { get; }

  /// <summary>The same object as <see cref="Player"/>, viewed as <see cref="IServerPlayer"/>, or
  /// <c>null</c> when this lane's game assembly cannot proxy it.</summary>
  public IServerPlayer? ServerPlayer { get; }

  /// <summary>The player's active hotbar slot: <see cref="Hotbar"/>'s slot at <see cref="ActiveNumber"/>, the
  /// slot <see cref="Entity"/>'s <c>RightHandItemSlot</c> and the inventory manager's <c>ActiveHotbarSlot</c>
  /// answer.</summary>
  public ItemSlot ActiveSlot => Hotbar[_activeNumber];

  /// <summary>The stack hotbar slot <paramref name="index"/> holds, numbered as <see cref="Select"/> numbers
  /// them; the slot of <see cref="Hotbar"/> at that index.</summary>
  /// <param name="index">The hotbar index, from 0 to 11.</param>
  /// <returns>The stack, or null for an empty slot.</returns>
  public ItemStack? StackInSlot(int index) => Hotbar[index].Itemstack;

  /// <summary>The inventory <c>InventoryManager.GetHotbarInventory()</c> returns: a real, empty
  /// 12-slot inventory, as the game's hotbar, the last slot the off hand. The stack in hand is its slot at
  /// <see cref="ActiveNumber"/>.</summary>
  public InventoryGeneric Hotbar { get; }

  /// <summary>The player's mouse cursor: a real, empty 1-slot inventory under the id
  /// <c>mouse-</c> with the uid, the slot the engine's slot protocol moves a clicked stack
  /// through and <c>InventoryManager.MouseItemSlot</c> answers.</summary>
  public InventoryGeneric Mouse { get; }

  /// <summary>The substituted entity behind <see cref="Player"/>; its <c>Controls</c> field is the
  /// genuine <see cref="EntityPlayer"/> initialiser, not a substitute, and the same object
  /// <see cref="Player"/>'s <c>WorldData.EntityControls</c> answers, so a key set on either reads
  /// on both.</summary>
  public EntityPlayer Entity { get; }

  /// <summary>Whether the player is sneaking; backed by <see cref="Entity"/>'s own controls.</summary>
  public bool Sneaking {
    get => Entity.Controls.Sneak;
    set => Entity.Controls.Sneak = value;
  }

  /// <summary>Whether the player holds Ctrl; backed by <see cref="Entity"/>'s own controls, where
  /// exlib's creative construction reads it.</summary>
  public bool CtrlHeld {
    get => Entity.Controls.CtrlKey;
    set => Entity.Controls.CtrlKey = value;
  }

  /// <summary>The player's game mode, read through <c>Player.WorldData.CurrentGameMode</c>;
  /// <see cref="EnumGameMode.Guest"/> until set.</summary>
  public EnumGameMode GameMode {
    get => Player.WorldData.CurrentGameMode;
    set => Player.WorldData.CurrentGameMode.Returns(value);
  }

  /// <summary>Puts <paramref name="stack"/> in the active hotbar slot, or empties it for <c>null</c>.</summary>
  public void Hold(ItemStack? stack) => ActiveSlot.Itemstack = stack;

  /// <summary>The player's off-hand slot, the last slot of <see cref="Hotbar"/> and the slot
  /// <see cref="Entity"/>'s <c>LeftHandItemSlot</c> answers.</summary>
  public ItemSlot OffHandSlot => Hotbar[OffHandIndex];

  /// <summary>The number of the active hotbar slot, 0 until <see cref="Select"/> changes it.</summary>
  public int ActiveNumber => _activeNumber;

  /// <summary>Makes hotbar slot <paramref name="slot"/> the active one, as the player's number keys do, and
  /// raises the server's <c>AfterActiveSlotChanged</c> once with the old and the new number.</summary>
  /// <remarks>A <c>BeforeActiveSlotChanged</c> handler answering <see cref="EnumHandling.PreventDefault"/> or
  /// <see cref="EnumHandling.PreventSubsequent"/> vetoes the change. Only <see cref="ActiveNumber"/> changes: each
  /// stack stays in its own <see cref="Hotbar"/> slot. As <c>DropSlotIfHot</c> does, a stack in the new active
  /// slot hotter than <c>GlobalConstants.TooHotToTouchTemperature</c> is then dropped through
  /// <c>InventoryManager.DropItem</c>, unless the player is in creative mode, the collectible allows hot crafting
  /// or the off hand holds a <c>heatResistant</c> item. <c>InventoryManager.ActiveHotbarSlotNumber</c> answers the
  /// new number. Nothing happens, and no event is raised, when <paramref name="slot"/> is already active or the
  /// change is vetoed.</remarks>
  /// <param name="slot">The hotbar slot, 0 up to <see cref="HotbarSlots"/> exclusive.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="slot"/> is not a hotbar slot.</exception>
  /// <exception cref="InvalidOperationException">This lane's game assembly cannot proxy <see cref="IServerPlayer"/>, so there is no server event to raise.</exception>
  public void Select(int slot) {
    if (slot < 0 || slot >= HotbarSlots)
      throw new ArgumentOutOfRangeException(
        nameof(slot),
        slot,
        $"a hotbar slot is 0 to {HotbarSlots - 1}"
      );
    IServerPlayer server =
      ServerPlayer
      ?? throw new InvalidOperationException(
        "this lane cannot proxy IServerPlayer, so no slot-change event is raised"
      );
    int from = _activeNumber;
    if (slot == from)
      return;
    if (!AllowsChange(server, from, slot))
      return;
    _activeNumber = slot;
    DropIfTooHot();
    _world.Api.Event.AfterActiveSlotChanged += Raise.Event<
      Action<IServerPlayer, ActiveSlotChangeEventArgs>
    >(server, new ActiveSlotChangeEventArgs(from, slot));
  }

  private bool AllowsChange(IServerPlayer server, int from, int to) {
    var handlers =
      new List<Vintagestory.API.Common.Func<
        IServerPlayer,
        ActiveSlotChangeEventArgs,
        EnumHandling
      >>();
    foreach (NSubstitute.Core.ICall call in _world.Api.Event.ReceivedCalls()) {
      string name = call.GetMethodInfo().Name;
      if (name == "add_BeforeActiveSlotChanged")
        handlers.Add(
          (Vintagestory.API.Common.Func<
            IServerPlayer,
            ActiveSlotChangeEventArgs,
            EnumHandling
          >)
            call.GetOriginalArguments()[0]!
        );
      else if (name == "remove_BeforeActiveSlotChanged")
        handlers.Remove(
          (Vintagestory.API.Common.Func<
            IServerPlayer,
            ActiveSlotChangeEventArgs,
            EnumHandling
          >)
            call.GetOriginalArguments()[0]!
        );
    }
    var args = new ActiveSlotChangeEventArgs(from, to);
    bool allowed = true;
    foreach (var handler in handlers)
      switch (handler(server, args)) {
        case EnumHandling.PreventSubsequent:
          return false;
        case EnumHandling.PreventDefault:
          allowed = false;
          break;
      }
    return allowed;
  }

  private bool GiveToHotbar(ItemStack? stack) {
    if (stack == null || stack.StackSize == 0)
      return false;
    ItemSlot active = ActiveSlot;
    ItemStack? held = active.Itemstack;
    int heldSize = held?.StackSize ?? 0;
    var source = new DummySlot(stack);
    var op = new ItemStackMoveOperation(
      _world.World,
      EnumMouseButton.Left,
      0,
      EnumMergePriority.AutoMerge,
      stack.StackSize
    );
    var skipped = new List<ItemSlot>();
    EnumItemStorageFlags flags = stack.Collectible.GetStorageFlags(stack);
    if ((flags & EnumItemStorageFlags.Skill) == 0)
      skipped.Add(Hotbar[10]);
    if ((flags & EnumItemStorageFlags.Offhand) == 0)
      skipped.Add(Hotbar[OffHandIndex]);
    bool placed = false;
    while (source.StackSize > 0) {
      ItemSlot? target = Hotbar.GetBestSuitedSlot(source, op, skipped).slot;
      if (target == null)
        break;
      skipped.Add(target);
      placed = true;
      op.RequestedQuantity = source.StackSize;
      source.TryPutInto(target, ref op);
    }
    if (source.Itemstack == null)
      stack.StackSize = 0;
    if (
      !ReferenceEquals(active.Itemstack, held)
      || (active.Itemstack?.StackSize ?? 0) != heldSize
    )
      DropIfTooHot();
    return placed;
  }

  private void DropIfTooHot() {
    ItemSlot active = ActiveSlot;
    ItemStack? stack = active.Itemstack;
    if (stack == null || GameMode == EnumGameMode.Creative)
      return;
    CollectibleObject collectible = stack.Collectible;
    if (
      collectible.Attributes?.IsTrue("allowHotCrafting") == true
      || collectible.GetTemperature(_world.World, stack)
#if GAME_GE_1_22
        <= GlobalConstants.TooHotToTouchTemperature
#else
        <= 300f
#endif
      || OffHandSlot.Itemstack?.Collectible.Attributes?.IsTrue("heatResistant")
        == true
    )
      return;
    Player.InventoryManager.DropItem(active, true);
    active.Itemstack = null;
  }

  /// <summary>Puts <paramref name="stack"/> in <see cref="OffHandSlot"/>, or empties it for <c>null</c>.</summary>
  /// <exception cref="ArgumentException">The game's off-hand slot refuses the stack (its storage flags
  /// lack Offhand); the slot is left as it was.</exception>
  public void HoldOffHand(ItemStack? stack) {
#if GAME_GE_1_22
    if (SetupOffHand.Refusal(stack) is { } refusal)
      throw new ArgumentException(refusal, nameof(stack));
#endif
    OffHandSlot.Itemstack = stack;
  }

  /// <summary>The window of <paramref name="entity"/> as this player works it; see
  /// <see cref="TestWindow"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="entity"/> is null.</exception>
  public TestWindow Window(BlockEntity entity) =>
    new(this, entity ?? throw new ArgumentNullException(nameof(entity)));

  /// <summary>Right-clicks the block at <paramref name="pos"/> as the server handles a block use:
  /// <see cref="Block.OnBlockInteractStart"/>, then, when it takes the click, <see cref="Block.OnBlockInteractStep"/>
  /// every <see cref="InteractStepSeconds"/> with the seconds held, and <see cref="Block.OnBlockInteractStop"/>
  /// once, when a step declines or the hold ends.</summary>
  /// <remarks>A spectator, or a player the claims refuse use of the cell, gets nothing. No world ticks run during
  /// the hold; the keys last for the call only. With <c>sneak</c> a block in hand is placed first, as the client
  /// does; the clicked block is reached when that fails or it sets <see cref="Block.PlacedPriorityInteract"/>. The
  /// held item's use and the reach test are not run; the selection stays <c>CurrentBlockSelection</c> after.</remarks>
  /// <param name="pos">The cell clicked.</param>
  /// <param name="held">Put in <see cref="ActiveSlot"/> first; null leaves the hand.</param>
  /// <param name="sneak">Holds <c>Sneak</c> and <c>ShiftKey</c>.</param>
  /// <param name="ctrl">Holds <c>CtrlKey</c> and <c>Sprint</c>.</param>
  /// <param name="seconds">The hold in seconds, 0 or more; 0 clicks with no step.</param>
  /// <param name="face">The face clicked, at its centre; null for <c>BlockFacing.UP</c>.</param>
  /// <returns><see cref="Block.OnBlockInteractStart"/>'s answer; false when not called or a block was placed.</returns>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or NaN.</exception>
  public bool Interact(
    BlockPos pos,
    ItemStack? held = null,
    bool sneak = false,
    bool ctrl = false,
    float seconds = 0f,
    BlockFacing? face = null
  ) => Interact(pos, held, sneak, ctrl, false, seconds, face, null);

  internal bool Interact(
    BlockPos pos,
    ItemStack? held,
    bool sneak,
    bool ctrl,
    bool sprint,
    float seconds,
    BlockFacing? face,
    Action<int>? slices
  ) =>
    Use(
      pos,
      held,
      sneak,
      ctrl,
      sprint,
      seconds,
      FaceSelection(pos, face ?? BlockFacing.UP),
      slices
    );

  /// <summary>Uses the held item on the cell at <paramref name="pos"/> as the server handles a held use:
  /// <see cref="CollectibleObject.OnHeldUseStart"/>, then, when it takes the use,
  /// <see cref="CollectibleObject.OnHeldUseStep"/> every <see cref="InteractStepSeconds"/> while it answers
  /// other than <see cref="EnumHandInteract.None"/>, and <see cref="CollectibleObject.OnHeldUseStop"/> once.</summary>
  /// <remarks>A spectator, a player the claims refuse use of the cell, and an empty hand get nothing. No world
  /// ticks run; the keys last for the call, <c>Controls.HandUse</c> is <see cref="EnumHandInteract.HeldItemInteract"/>
  /// for the hold, and the aimed face is <c>CurrentBlockSelection</c> from the start on. The block's own interaction is not run.</remarks>
  /// <param name="pos">The cell the use is aimed at.</param>
  /// <param name="held">Put in <see cref="ActiveSlot"/> first; null leaves the hand.</param>
  /// <param name="hit">The point in the cell, each axis 0 to 1; null for the centre of <paramref name="face"/>.</param>
  /// <param name="face">The face aimed at; null for <c>BlockFacing.UP</c>.</param>
  /// <param name="sneak">Holds <c>Sneak</c> and <c>ShiftKey</c>.</param>
  /// <param name="ctrl">Holds <c>CtrlKey</c> and <c>Sprint</c>.</param>
  /// <param name="seconds">The hold in seconds, 0 or more; 0 starts with no step.</param>
  /// <returns>What the start left in the hand handling; <c>NotHandled</c> when it was not called.</returns>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or NaN.</exception>
  public EnumHandHandling UseHeld(
    BlockPos pos,
    ItemStack? held,
    Vec3d? hit,
    BlockFacing? face,
    bool sneak,
    bool ctrl,
    float seconds
  ) => UseHeld(pos, held, hit, face, sneak, ctrl, false, seconds, null, null);

  internal EnumHandHandling UseHeld(
    BlockPos pos,
    ItemStack? held,
    Vec3d? hit,
    BlockFacing? face,
    bool sneak,
    bool ctrl,
    bool sprint,
    float seconds,
    Action<int>? slices,
    ItemStack? offHand
  ) {
    if (!(seconds >= 0f))
      throw new ArgumentOutOfRangeException(
        nameof(seconds),
        seconds,
        "a hold lasts 0 seconds or more"
      );
    if (held != null)
      Hold(held);
    if (offHand != null)
      HoldOffHand(offHand);
    ItemSlot slot = ActiveSlot;
    if (
      slot.Empty
      || GameMode == EnumGameMode.Spectator
      || !_world.World.Claims.TryAccess(Player, pos, EnumBlockAccessFlags.Use)
    )
      return EnumHandHandling.NotHandled;
    BlockSelection selection = FaceSelection(pos, face ?? BlockFacing.UP);
    if (hit != null)
      selection.HitPosition = hit;
    Player.CurrentBlockSelection.Returns(selection);
    Action release = PressKeys(sneak, ctrl, sprint);
    try {
      return HoldItem(slot, selection, seconds, slices);
    } finally {
      release();
    }
  }

  private EnumHandHandling HoldItem(
    ItemSlot slot,
    BlockSelection selection,
    float seconds,
    Action<int>? slices
  ) {
    EnumHandInteract handUse = Entity.Controls.HandUse;
    Entity.Controls.HandUse = EnumHandInteract.HeldItemInteract;
    try {
      CollectibleObject item = slot.Itemstack.Collectible;
      EnumHandHandling handling = EnumHandHandling.NotHandled;
      item.OnHeldUseStart(
        slot,
        Entity,
        selection,
        null,
        EnumHandInteract.HeldItemInteract,
        true,
        ref handling
      );
      if (handling == EnumHandHandling.NotHandled)
        return handling;
      float used = HoldSteps(
        seconds,
        s =>
          item.OnHeldUseStep(s, slot, Entity, selection, null)
          != EnumHandInteract.None,
        slices
      );
      item.OnHeldUseStop(
        used,
        slot,
        Entity,
        selection,
        null,
        EnumHandInteract.HeldItemInteract
      );
      return handling;
    } finally {
      Entity.Controls.HandUse = handUse;
    }
  }

  private Action PressKeys(bool sneak, bool ctrl, bool sprint) {
    EntityControls controls = Entity.Controls;
    (bool, bool, bool, bool) was = (
      controls.Sneak,
      controls.ShiftKey,
      controls.CtrlKey,
      controls.Sprint
    );
    controls.Sneak = controls.ShiftKey = sneak;
    controls.CtrlKey = ctrl;
    controls.Sprint = ctrl || sprint;
    return () =>
      (controls.Sneak, controls.ShiftKey, controls.CtrlKey, controls.Sprint) =
        was;
  }

#if GAME_GE_1_22
  /// <summary>Right-clicks control <paramref name="control"/> of the block at <paramref name="pos"/>: as
  /// <see cref="Interact(BlockPos, ItemStack?, bool, bool, float, BlockFacing?)"/>, with the selection on the
  /// control's box, so the block reads the control's id from it.</summary>
  /// <param name="pos">The cell whose control is clicked.</param>
  /// <param name="control">The id of the control, as its box carries it.</param>
  /// <param name="held">Put in <see cref="ActiveSlot"/> first; null leaves the hand.</param>
  /// <param name="sneak">Holds <c>Sneak</c> and <c>ShiftKey</c>.</param>
  /// <param name="ctrl">Holds <c>CtrlKey</c> and <c>Sprint</c>.</param>
  /// <param name="seconds">The hold in seconds, 0 or more; 0 clicks with no step.</param>
  /// <param name="face">The side of the control's box clicked, at its centre; null for the top.</param>
  /// <returns><see cref="Block.OnBlockInteractStart"/>'s answer; false when not called or, with
  /// <paramref name="sneak"/>, a block in hand was placed first as in <see cref="Interact(BlockPos, ItemStack?, bool, bool, float, BlockFacing?)"/>.</returns>
  /// <exception cref="ArgumentException"><paramref name="control"/> is no box's id of the cell; the message
  /// names the ids the cell has.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or NaN.</exception>
  public bool UseControl(
    BlockPos pos,
    string control,
    ItemStack? held = null,
    bool sneak = false,
    bool ctrl = false,
    float seconds = 0f,
    BlockFacing? face = null
  ) => UseControl(pos, control, held, sneak, ctrl, false, seconds, face, null);

  /// <summary>Presses the use button on control <paramref name="control"/> and keeps it down as the client does:
  /// <see cref="Block.OnBlockInteractStart"/>, steps while they answer true, <see cref="Block.OnBlockInteractStop"/>
  /// once one declines, and the start again <see cref="RestartSeconds"/> after the last, until the button is let go
  /// with <see cref="Block.OnBlockInteractCancel"/> and the stop.</summary>
  /// <remarks>The aim stays on the box found at the press. No world ticks run; the keys last for the call
  /// only.</remarks>
  /// <param name="pos">The cell whose control is pressed.</param>
  /// <param name="control">The id of the control, as its box carries it.</param>
  /// <param name="seconds">How long the button is down, 0 or more.</param>
  /// <param name="sneak">Holds <c>Sneak</c> and <c>ShiftKey</c>.</param>
  /// <param name="face">The side of the control's box clicked, at its centre; null for the top.</param>
  /// <returns>How many times the block was started.</returns>
  /// <exception cref="ArgumentException"><paramref name="control"/> is no box's id of the cell.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or NaN.</exception>
  public int HoldButton(
    BlockPos pos,
    string control,
    float seconds,
    bool sneak = false,
    BlockFacing? face = null
  ) =>
    HoldButton(
      ControlAim.Selection(_world.Accessor, pos, control, face),
      seconds,
      sneak
    );

  /// <summary>As <see cref="HoldButton(BlockPos, string, float, bool, BlockFacing?)"/>, with the aim given, for a
  /// control told by its cell and not by a box id.</summary>
  /// <param name="selection">What the player looks at for the whole press.</param>
  /// <param name="seconds">How long the button is down, 0 or more.</param>
  /// <param name="sneak">Holds <c>Sneak</c> and <c>ShiftKey</c>.</param>
  /// <returns>How many times the block was started.</returns>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or NaN.</exception>
  public int HoldButton(
    BlockSelection selection,
    float seconds,
    bool sneak = false
  )
  {
    if (!(seconds >= 0f))
      throw new ArgumentOutOfRangeException(
        nameof(seconds),
        seconds,
        "a hold lasts 0 seconds or more"
      );
    Player.CurrentBlockSelection.Returns(selection);
    EntityControls controls = Player.Entity.Controls;
    Action release = PressKeys(sneak, false, false);
    int starts = 0;
    float begun = 0f;
    Block At() => _world.Accessor.GetBlock(selection.Position);
    void Stop(float used)
    {
      controls.HandUse = EnumHandInteract.None;
      At().OnBlockInteractStop(used, _world.World, Player, selection);
    }
    try
    {
      for (int tick = 0; tick * TickSeconds <= seconds + 1e-4f; tick++)
      {
        float now = tick * TickSeconds;
        if (controls.HandUse == EnumHandInteract.BlockInteract)
        {
          if (
            !At()
              .OnBlockInteractStep(now - begun, _world.World, Player, selection)
          )
            Stop(now - begun);
        }
        else if (starts == 0 || now - begun >= RestartSeconds - 1e-4f)
        {
          starts++;
          begun = now;
          if (At().OnBlockInteractStart(_world.World, Player, selection))
            controls.HandUse = EnumHandInteract.BlockInteract;
        }
      }
      if (
        controls.HandUse == EnumHandInteract.BlockInteract
        && At()
          .OnBlockInteractCancel(
            seconds - begun,
            _world.World,
            Player,
            selection,
            EnumItemUseCancelReason.ReleasedMouse
          )
      )
        Stop(seconds - begun);
      return starts;
    }
    finally
    {
      controls.HandUse = EnumHandInteract.None;
      release();
    }
  }

  internal bool UseControl(
    BlockPos pos,
    string control,
    ItemStack? held,
    bool sneak,
    bool ctrl,
    bool sprint,
    float seconds,
    BlockFacing? face,
    Action<int>? slices,
    Vec3d? hit = null
  ) =>
    Use(
      pos,
      held,
      sneak,
      ctrl,
      sprint,
      seconds,
      ControlAim.Selection(_world.Accessor, pos, control, face, hit),
      slices
    );

  /// <summary>Makes control <paramref name="control"/> of the block at <paramref name="pos"/> the player's
  /// looked-at selection, the one a block's info reads.</summary>
  /// <param name="pos">The cell whose control is looked at.</param>
  /// <param name="control">The id of the control, as its box carries it.</param>
  /// <exception cref="ArgumentException"><paramref name="control"/> is no box's id of the cell; the message
  /// names the ids the cell has.</exception>
  public void LookAt(BlockPos pos, string control)
  {
    BlockSelection selection = ControlAim.Selection(
      _world.Accessor,
      pos,
      control,
      null
    );
    Player.CurrentBlockSelection.Returns(selection);
  }

  internal void LookAt(BlockSelection selection) =>
    Player.CurrentBlockSelection.Returns(selection);

  internal bool Click(
    BlockSelection selection,
    bool sneak,
    bool ctrl,
    bool sprint,
    float seconds,
    Action<int>? slices
  )
  {
    if (!(seconds >= 0f))
      throw new ArgumentOutOfRangeException(
        nameof(seconds),
        seconds,
        "a hold lasts 0 seconds or more"
      );
    BlockPos pos = selection.Position;
    if (GameMode == EnumGameMode.Spectator)
      return false;
    if (!_world.World.Claims.TryAccess(Player, pos, EnumBlockAccessFlags.Use))
      return false;

    Player.CurrentBlockSelection.Returns(selection);
    Action release = PressKeys(sneak, ctrl, sprint);
    try
    {
      Block block = _world.Accessor.GetBlock(pos);
      ItemSlot slot = ActiveSlot;
      bool holding = !slot.Empty;
      bool heldFirst =
        holding && (!sneak || slot.Itemstack.Collectible.HeldPriorityInteract);
      bool BlockUse() => BeginBlockUse(block, selection, seconds, slices);
      bool ItemUse() =>
        HoldItem(slot, selection, seconds, slices)
        != EnumHandHandling.NotHandled;

      if (!sneak && BlockUse())
        return true;
      if (heldFirst && ItemUse())
        return true;
      if (
        !sneak && ClientClick.PlacesLast(_world.World, Player, selection, out _)
      )
        return false;
      if (sneak && block.PlacedPriorityInteract && BlockUse())
        return true;
      if (ClientClick.PlacesFirst(_world.World, Player, selection, out _))
        return false;
      if (sneak && holding && !heldFirst && ItemUse())
        return true;
      return sneak && !block.PlacedPriorityInteract && BlockUse();
    }
    finally
    {
      release();
    }
  }

  private bool BeginBlockUse(
    Block block,
    BlockSelection selection,
    float seconds,
    Action<int>? slices
  )
  {
    if (!block.OnBlockInteractStart(_world.World, Player, selection))
      return false;
    float used = HoldSteps(
      seconds,
      s => block.OnBlockInteractStep(s, _world.World, Player, selection),
      slices
    );
    block.OnBlockInteractStop(used, _world.World, Player, selection);
    return true;
  }

  internal void LookAway() =>
    Player.CurrentBlockSelection.Returns((BlockSelection)null!);
#endif

  private bool Use(
    BlockPos pos,
    ItemStack? held,
    bool sneak,
    bool ctrl,
    bool sprint,
    float seconds,
    BlockSelection selection,
    Action<int>? slices
  ) {
    if (!(seconds >= 0f))
      throw new ArgumentOutOfRangeException(
        nameof(seconds),
        seconds,
        "a hold lasts 0 seconds or more"
      );
    if (held != null)
      Hold(held);
    if (GameMode == EnumGameMode.Spectator)
      return false;
    if (!_world.World.Claims.TryAccess(Player, pos, EnumBlockAccessFlags.Use))
      return false;

    Player.CurrentBlockSelection.Returns(selection);
    Action release = PressKeys(sneak, ctrl, sprint);
    try {
      Block block = _world.Accessor.GetBlock(pos);
      if (ClientClick.PlacesFirst(_world.World, Player, selection, out _))
        return false;
      if (!block.OnBlockInteractStart(_world.World, Player, selection))
        return false;
      float used = HoldSteps(
        seconds,
        s => block.OnBlockInteractStep(s, _world.World, Player, selection),
        slices
      );
      block.OnBlockInteractStop(used, _world.World, Player, selection);
      return true;
    } finally {
      release();
    }
  }

  private static BlockSelection FaceSelection(BlockPos pos, BlockFacing side) =>
    new() {
      Position = pos.Copy(),
      Face = side,
      HitPosition = new Vec3d(
        0.5 + 0.5 * side.Normali.X,
        0.5 + 0.5 * side.Normali.Y,
        0.5 + 0.5 * side.Normali.Z
      ),
    };

  /// <summary>Calls <paramref name="step"/> every <see cref="InteractStepSeconds"/> of a hold and runs the
  /// world a held second at a time.</summary>
  /// <remarks>A held second that spans the end of the world's running second runs in two parts, split where
  /// that second ends, so the steps after it are taken with the clock past it.</remarks>
  /// <param name="seconds">The hold in seconds, 0 or more.</param>
  /// <param name="step">Takes the seconds held; false ends the hold.</param>
  /// <param name="slices">Runs the given number of <see cref="TestWorld.SliceMs"/> slices of the world; null
  /// runs none.</param>
  /// <returns>The seconds held when <paramref name="step"/> ended the hold, else <paramref name="seconds"/>.</returns>
  internal float HoldSteps(
    float seconds,
    System.Func<float, bool> step,
    Action<int>? slices
  ) {
    int perSecond = (int)Math.Round(1f / InteractStepSeconds);
    int steps = (int)Math.Floor(seconds / InteractStepSeconds + 1e-4);
    int whole = steps - steps % perSecond;
    int second = 1000 / TestWorld.SliceMs;
    int ran = 0;
    for (int i = 1; i <= steps; i++) {
      float used = i * InteractStepSeconds;
      if (!step(used))
        return used;
      if (slices == null || i > whole)
        continue;
      int held = (i - 1) % perSecond + 1;
      int left = second - _world.MsIntoSecond / TestWorld.SliceMs;
      if (held == perSecond) {
        slices(second - ran);
        ran = 0;
      } else if (ran == 0 && held * second == left * perSecond) {
        slices(left);
        ran = left;
      }
    }
    return seconds;
  }

  /// <summary>
  /// Builds a player standing in <paramref name="world"/>, as a substituted
  /// <see cref="IServerPlayer"/> or, failing that, a plain <see cref="IPlayer"/>.
  /// </summary>
  /// <remarks>The entity stands at the origin until a caller moves it, with a zero eye offset, as the
  /// game's placement reads both. Its collision and selection boxes are the game player's 0.6 x 1.85, as
  /// breaking a held tool reads the selection box. Makes <paramref name="world"/> answer <see cref="IWorldAccessor.PlayerByUid"/> for
  /// <paramref name="uid"/> with the new player, replacing an earlier player of that uid. The
  /// entity's <c>Api</c> is the world's, as a recipe's <c>Matches</c> reads it.</remarks>
  public static TestPlayer Create(
    TestWorld world,
    string uid = "test",
    string name = "Tester"
  ) {
    int firstMade = world.MadeCount;
    EntityPlayer entity = world.Made<EntityPlayer>();
    entity.World = world.World;
    entity.Api = world.Api;
    entity.LocalEyePos = new Vec3d();
    entity.CollisionBox = Box(0.6f, 1.85f);
    entity.OriginCollisionBox = entity.CollisionBox.Clone();
    entity.SelectionBox = Box(0.6f, 1.85f);
    entity.OriginSelectionBox = entity.SelectionBox.Clone();
    entity.WatchedAttributes.SetString("playerUID", uid);

    TestPlayer? made = null;
    IPlayer player;
    IServerPlayer? serverPlayer;
    try {
      serverPlayer = world.Made<IServerPlayer>();
      player = serverPlayer;
    } catch (TypeLoadException) {
      serverPlayer = null;
      player = world.Made<IPlayer>();
    }

    player.Entity.Returns(entity);
    entity.RightHandItemSlot.Returns(_ => made!.ActiveSlot);
    player.PlayerUID.Returns(uid);
    player.PlayerName.Returns(name);
#if GAME_GE_1_22
#pragma warning disable CS0618 // The member is obsolete ahead of a 1.23 signature change; there is no other entry point yet.
    player
      .IsInInteractionRangeOf(Arg.Any<BlockPos>(), Arg.Any<float>())
      .Returns(true);
#pragma warning restore CS0618
#endif
    player.WorldData.PlayerUID.Returns(uid);
    player.WorldData.PickingRange.Returns(GlobalConstants.DefaultPickingRange);
    player.WorldData.EntityControls.Returns(entity.Controls);
    world.AddPlayer(uid, player);

    InventoryGeneric hotbar = TestInventory.Of(world, 12, $"hotbar-{uid}");
    entity.LeftHandItemSlot.Returns(hotbar[OffHandIndex]);
    InventoryGeneric mouse = TestInventory.Of(world, 1, $"mouse-{uid}");
    IPlayerInventoryManager manager = Inventories(
      world,
      player,
      () => made!.ActiveSlot,
      hotbar,
      mouse
    );
    player.InventoryManager.Returns(manager);

    made = new TestPlayer(world, player, serverPlayer, entity, hotbar, mouse);
    hotbar.SlotModified += slot => {
      if (slot == made._activeNumber)
        made.DropIfTooHot();
    };
    world.OwnMade(uid, firstMade);
    manager.ActiveHotbarSlotNumber.Returns(_ => made._activeNumber);
    manager
      .TryGiveItemstack(Arg.Any<ItemStack>(), Arg.Any<bool>())
      .Returns(ci => made.GiveToHotbar(ci.Arg<ItemStack>()));
    return made;
  }

  private static Cuboidf Box(float length, float height) =>
    new() {
      X1 = -length / 2,
      Z1 = -length / 2,
      X2 = length / 2,
      Z2 = length / 2,
      Y2 = height,
    };

  private static IPlayerInventoryManager Inventories(
    TestWorld world,
    IPlayer player,
    System.Func<ItemSlot> activeSlot,
    InventoryGeneric hotbar,
    InventoryGeneric mouse
  ) {
    var held = new Dictionary<string, IInventory> {
      [hotbar.InventoryID] = hotbar,
      [mouse.InventoryID] = mouse,
    };
    var manager = world.Made<IPlayerInventoryManager>();
    manager.ActiveHotbarSlot.Returns(_ => activeSlot());
#if GAME_GE_1_21
    manager.OffhandHotbarSlot.Returns(hotbar[OffHandIndex]);
    manager.OffhandTool.Returns(_ =>
#if GAME_GE_1_22
      hotbar[OffHandIndex].Itemstack?.Collectible.GetTool(hotbar[OffHandIndex])
#else
      hotbar[OffHandIndex].Itemstack?.Collectible.Tool
#endif
    );
#endif
    manager.GetHotbarInventory().Returns(hotbar);
    manager.MouseItemSlot.Returns(_ => mouse[0]);
    manager.Inventories.Returns(held);
    manager.OpenedInventories.Returns(_ =>
      held.Values.Where(i => i.HasOpened(player)).ToList()
    );
    manager
      .GetInventory(Arg.Any<string>())
      .Returns(ci => held.GetValueOrDefault(ci.Arg<string>()));
    manager
      .GetInventory(Arg.Any<string>(), out InventoryBase? _)
      .Returns(ci => {
        ci[1] = held.GetValueOrDefault(ci.ArgAt<string>(0)) as InventoryBase;
        return ci[1] != null;
      });
    manager
      .GetOwnInventory(Arg.Any<string>())
      .Returns(ci =>
        held.GetValueOrDefault($"{ci.Arg<string>()}-{player.PlayerUID}")
      );
    manager
      .HasInventory(Arg.Any<IInventory>())
      .Returns(ci => held.ContainsValue(ci.Arg<IInventory>()));
    manager
      .OpenInventory(Arg.Any<IInventory>())
      .Returns(ci => {
        IInventory inventory = ci.Arg<IInventory>();
        held[inventory.InventoryID] = inventory;
        return inventory.Open(player);
      });
    manager
      .CloseInventory(Arg.Any<IInventory>())
      .Returns(ci => {
        IInventory inventory = ci.Arg<IInventory>();
        if (inventory.RemoveOnClose)
          held.Remove(inventory.InventoryID);
        return inventory.Close(player);
      });
    return manager;
  }
}
