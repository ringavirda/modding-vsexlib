using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Helpers;
using ExpandedLib.Machines;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace ExpandedLib.Assembling;

/// <summary>The client's control of hand assembly: what the held part or cap and the aim offer, the press of the right button and the packet it sends. Draws nothing. Used from one thread.</summary>
/// <remarks>The game repeats a held right button's press every build repeat delay and never reports its release, so a press stays one press until a frame reads the button up: its repeats neither step again nor send another packet.</remarks>
internal sealed class HandAssemblyControl {
  private const string TakeOffKey = "takeoff";
  private const string CapKey = "cap";
  private const string KeyKey = "key";
  private const string FitKey = "fit";
  private const string TakenKey = "taken";

  private readonly IClientNetworkChannel _channel;
  private readonly Action<string, string[]> _refuse;
  private readonly HandAssemblyStepper _stepper = new();

  private IReadOnlyList<AssemblyCandidate> _candidates = [];
  private BlockPos? _takeOff;
  private Vec3d _hit = new(0.5, 0.5, 0.5);
  private HandFitRemoval? _fitRemoval;
  private HandAssemblySpec? _takeOffSpec;
  private string _capCode = "";
  private string _fitCode = "";
  private string _target = "";
  private BlockFacing? _anchor;
  private AssemblyCandidate? _kept;
  private BlockFacing? _keptAnchor;
  private int _slot;
  private bool _pressed;

  /// <param name="channel">Receives the <see cref="AssemblyFix"/>, <see cref="AssemblyTakeOff"/>, <see cref="AssemblyCap"/>, <see cref="AssemblyKey"/> or <see cref="AssemblyFit"/> a click sends.</param>
  /// <param name="refuse">Shows a refusal: the placement failure code and the arguments its line formats.</param>
  public HandAssemblyControl(
    IClientNetworkChannel channel,
    Action<string, string[]> refuse
  ) {
    _channel = channel;
    _refuse = refuse;
  }

  /// <summary>The aimed block while a part is held; null otherwise.</summary>
  public BlockSelection? Aim { get; private set; }

  /// <summary>The held part when it is opted in; null otherwise.</summary>
  public Block? Part { get; private set; }

  /// <summary>The held part's assembly spec; null when no part is held.</summary>
  public HandAssemblySpec? Spec { get; private set; }

  /// <summary>The fitted part the aim would take off; null when the aim is not on one.</summary>
  internal HandFitRemoval? FitRemoval => _fitRemoval;

  /// <summary>The HUD line of the fixed piece the wrench in the main hand is aimed at when its take-off keeps the fasteners back, read from the records the block entities hold.</summary>
  /// <param name="world">The world read.</param>
  /// <param name="player">The local player.</param>
  /// <param name="get">Translates a lang key with its arguments; <c>Lang.Get</c> in the game.</param>
  /// <returns>The line; null when no fixed piece is aimed with the wrench, when the aim is on a fitted part, or when the take-off keeps nothing back.</returns>
  public string? TakeOffLine(
    IWorldAccessor world,
    IPlayer? player,
    System.Func<string, object[], string> get
  ) {
    if (_takeOff == null || player == null || _fitRemoval != null)
      return null;
    IBlockAccessor accessor = world.BlockAccessor;
    (IReadOnlyList<ItemStack> stacks, bool anyFree) =
      HandAssemblyServer.TakeOffReturns(accessor, _takeOff);
    return HandAssemblyHud.TakeOffLine(
      get,
      accessor.GetBlock(_takeOff).GetPlacedBlockName(world, _takeOff),
      HandAssemblyServer.Grouped(stacks),
      anyFree,
      HandAssemblyGate.IsCreative(player)
    );
  }

  /// <summary>The fixed piece a cap held in the main hand is aimed at; null otherwise.</summary>
  public BlockPos? CapAt { get; private set; }

  /// <summary>The end of <see cref="CapAt"/> the held cap goes on: the arm nearest the hit among those that take a cap, or the nearest arm of all when none does; null when no cap is aimed.</summary>
  public BlockFacing? CapFace { get; private set; }

  /// <summary>The aimed piece's assembly spec while a cap is aimed; null otherwise.</summary>
  public HandAssemblySpec? CapSpec { get; private set; }

  /// <summary>The fixed piece a fastener held in the main hand is aimed at to key an open joint of; null otherwise.</summary>
  public BlockPos? KeyAt { get; private set; }

  /// <summary>The end of <see cref="KeyAt"/> the held fastener keys: the arm nearest the hit; null when no key is aimed.</summary>
  public BlockFacing? KeyFace { get; private set; }

  /// <summary>The aimed piece's assembly spec while a key is aimed; null otherwise.</summary>
  public HandAssemblySpec? KeySpec { get; private set; }

  /// <summary>The placed block the item in the main hand is aimed at and fits onto; null otherwise.</summary>
  public BlockPos? FitAt { get; private set; }

  /// <summary>What the aimed fit onto a cell target costs besides the held item; null when no such fit is aimed.</summary>
  internal HandFitAim.Cell? FitCell { get; private set; }

  /// <summary>The block the aimed fit would make; null when no fit is aimed, or the fit is onto an <see cref="IHandFitCellTarget"/>, which makes none.</summary>
  public Block? FitBlock { get; private set; }

  /// <summary>The aimed block's assembly spec while a fit is aimed; null otherwise.</summary>
  public HandAssemblySpec? FitSpec { get; private set; }

  /// <summary>The code the target refused the aimed fit with; null when no fit is aimed or the target accepts it. A refused fit sends nothing.</summary>
  public string? FitRefusal { get; private set; }

  /// <summary>The refusal code of <see cref="CapFace"/> when the end takes no cap (capped, joined or closed); null when it does.</summary>
  public string? CapRefusal { get; private set; }

  /// <summary>The refusal code of the aimed cell while a part is held: a cap standing in it, or the reason the filters gave when they dropped every placement (<see cref="HandAssemblyCandidates.EmptyRefusal"/>); null otherwise.</summary>
  public string? Refusal { get; private set; }

  /// <summary>The filter that gave <see cref="Refusal"/>: <c>cap</c>, <c>part</c>, <c>arms</c> or <c>place</c>; null when there is no refusal.</summary>
  public string? RefusalFilter { get; private set; }

  /// <summary>Whether the tool or the fasteners for the shown placement, the aimed cap or the aimed fit are missing, the aimed end takes no cap, the aimed fit is refused, or the main hand lacks the tool the aimed fitted part comes off with.</summary>
  public bool Short { get; private set; }

  /// <summary>The shown placement's position in the offer, from 0.</summary>
  public int Index => _stepper.Index;

  /// <summary>How many placements are offered.</summary>
  public int Count => _stepper.Count;

  /// <summary>The placement shown; null when none is offered.</summary>
  public AssemblyCandidate? Shown =>
    _stepper.Shown is { } code
      ? _candidates.FirstOrDefault(c => c.Block.Code.ToString() == code)
      : null;

  /// <summary>Recomputes the offer from what <paramref name="player"/> holds and aims at.</summary>
  /// <param name="world">The world read.</param>
  /// <param name="player">The local player; null clears the offer.</param>
  /// <param name="selection">The block aimed at; null for none.</param>
  public void Refresh(
    IWorldAccessor world,
    IPlayer? player,
    BlockSelection? selection
  ) {
    AssemblyCandidate? was = Shown ?? _kept;
    BlockFacing? wasAnchor = _anchor ?? _keptAnchor;
    string? carried = null;
    _anchor = null;
    Part = null;
    Spec = null;
    Aim = null;
    Short = false;
    _takeOff = null;
    CapAt = null;
    CapFace = null;
    CapSpec = null;
    CapRefusal = null;
    KeyAt = null;
    KeyFace = null;
    KeySpec = null;
    FitAt = null;
    FitBlock = null;
    FitSpec = null;
    FitCell = null;
    FitRefusal = null;
    _fitRemoval = null;
    _takeOffSpec = null;
    Refusal = null;
    RefusalFilter = null;
    _candidates = [];
    if (player?.Entity == null)
      return;

    IBlockAccessor accessor = world.BlockAccessor;
    ItemSlot main = player.InventoryManager.ActiveHotbarSlot;
    _hit = selection?.HitPosition?.Clone() ?? new Vec3d(0.5, 0.5, 0.5);
    _slot = player.InventoryManager.ActiveHotbarSlotNumber;

    if (
      selection != null
      && !player.Entity.Controls.Sneak
      && BlockStructureFiller.TakesHeld(world, player, selection.Position)
    )
      _target = TakenKey;
    else if (
      main.Itemstack?.Block is { } part
      && HandAssemblySpec.Of(part) is { } spec
    ) {
      Part = part;
      Spec = spec;
      if (selection != null) {
        Aim = selection;
        _candidates = HandAssemblyCandidates.Of(world, player, part, selection);
        HandAssemblyTarget target = HandAssemblyTarget.Resolve(
          accessor,
          selection,
          part
        );
        _target = $"{target.Cell}|{target.Anchor.Code}";
        _anchor = target.Anchor;
        if (was != null && wasAnchor != null)
          carried = HandAssemblyStepper.Carried(
            was,
            wasAnchor,
            target.Anchor,
            _candidates
          );
        if (HandAssemblyCaps.InTheWay(accessor, target.Cell) != null) {
          Refusal = HandAssemblyServer.CapInWay;
          RefusalFilter = "cap";
        } else if (_candidates.Count == 0) {
          var reason = HandAssemblyCandidates.EmptyReason(
            world,
            player,
            part,
            selection
          );
          Refusal = reason?.Code;
          RefusalFilter = reason?.Filter;
        }
      }
    } else if (selection != null && AimCap(world, main, selection)) {
      _target = $"{CapKey}|{CapAt}|{CapFace!.Code}";
    } else if (selection != null && AimKey(world, main, selection)) {
      _target = $"{KeyKey}|{KeyAt}|{KeyFace!.Code}";
    } else if (selection != null && AimFit(world, main, selection)) {
      _target = $"{FitKey}|{FitAt}|{_hit.X:0.0}|{_hit.Y:0.0}|{_hit.Z:0.0}";
    } else if (selection != null && AimFitTakeOff(world, main, selection)) {
      _target =
        $"{TakeOffKey}|{_takeOff}|{_hit.X:0.0}|{_hit.Y:0.0}|{_hit.Z:0.0}";
    } else if (
        selection != null
        && HandAssemblySpec.Of(accessor.GetBlock(selection.Position)) is { } aimed
        && !aimed.Laid
        && HandAssemblyServer.HoldsTool(main, aimed.TakeOffTool)
        && IsFixed(accessor, selection.Position)
      ) {
      _takeOff = selection.Position.Copy();
      _target = $"{TakeOffKey}|{_takeOff}";
    }

    _stepper.Retarget(
      _target,
      [.. _candidates.Select(c => c.Block.Code.ToString())],
      carried
    );
    if (Part == null) {
      _stepper.Forget();
      _kept = null;
      _keptAnchor = null;
    } else if (Shown != null && _anchor != null) {
      _kept = Shown;
      _keptAnchor = _anchor;
    }
    Short =
      CapFace != null ? IsCapShort(player)
      : KeyAt != null ? IsKeyShort(player)
      : FitAt != null ? FitRefusal != null || IsFitShort(world, player)
      : _fitRemoval != null && _takeOffSpec != null
        ? !HandAssemblyServer.HoldsTool(
          main,
          _fitRemoval.Tool ?? _takeOffSpec.TakeOffTool
        )
      : Spec != null && Shown is { } shown && IsShort(player, shown);
  }

  /// <summary>Takes a right-button press: the first of a press steps the shown placement, or with sneak sends the fix, take-off, cap or key; a repeat of the same press does nothing. A press without sneak on an aimed cap is not hand assembly's, nor is a press without sneak on a cell whose block or filler principal takes the held stack (<see cref="IFillerInteractionTarget.TakesHeldBlock"/>).</summary>
  /// <param name="world">The world read.</param>
  /// <param name="player">The local player.</param>
  /// <param name="selection">The block aimed at; null for none.</param>
  /// <param name="sneak">Whether sneak is held.</param>
  /// <returns>Whether the press is hand assembly's, and the game's own use of it is to be skipped.</returns>
  public bool Press(
    IWorldAccessor world,
    IPlayer player,
    BlockSelection? selection,
    bool sneak
  ) {
    if (_pressed)
      return true;

    Refresh(world, player, selection);
    if (Part != null && Aim != null) {
      if (!sneak)
        _stepper.Step();
      else
        SendFix(world, player);
    } else if (FitAt != null) {
      if (FitRefusal != null) {
        (string code, string[] args) = HandAssemblyServer.SplitFailure(
          FitRefusal
        );
        _refuse(code, args);
      } else if (!sneak && !HandAssemblyGate.IsCreative(player)) {
        if (
          !HandAssemblyServer.HoldsTool(
            player.Entity.LeftHandItemSlot,
            FitSpec!.Tool
          )
        )
          ShowFitRefusal(world, player);
        else
          return false;
      } else
        SendFit(world, player);
    } else if (sneak && _takeOff != null) {
      if (_fitRemoval != null && Short)
        return false;
      Send();
    } else if (sneak && CapFace != null)
      SendCap(world, player);
    else if (sneak && KeyFace != null)
      SendKey(world, player);
    else
      return false;
    _pressed = true;
    return true;
  }

  /// <summary>Reads the button for a frame: the button up ends the press, so the next press acts again.</summary>
  /// <param name="down">Whether the right button is down now.</param>
  public void Frame(bool down) {
    if (!down)
      _pressed = false;
  }

  /// <summary>Ends the press.</summary>
  public void Release() => _pressed = false;

  private void SendFix(IWorldAccessor world, IPlayer player) {
    if (Refusal != null) {
      _refuse(Refusal, []);
      return;
    }
    if (Shown is not { } shown || Spec == null)
      return;
    if (Short) {
      ShowRefusal(world, player, Spec, shown);
      return;
    }
    Send();
  }

  private bool AimFit(
    IWorldAccessor world,
    ItemSlot main,
    BlockSelection selection
  ) {
    IBlockAccessor accessor = world.BlockAccessor;
    BlockPos pos = selection.Position;
    if (
      main.Itemstack?.Collectible != null
      && HandFitAim.OfCell(accessor, pos, _hit, main.Itemstack, out _)
        is { } cell
      && HandAssemblySpec.Of(cell.PrincipalBlock) is { } cellSpec
    ) {
      FitAt = pos.Copy();
      FitCell = cell;
      FitRefusal = cell.Refusal;
      FitSpec = cellSpec;
      _fitCode = main.Itemstack.Collectible.Code.ToString();
      return true;
    }
    if (
      main.Itemstack?.Collectible == null
      || HandFitAim.Of(accessor, pos, main.Itemstack, out _) is not { } aim
      || HandAssemblySpec.Of(accessor.GetBlock(pos)) is not { } spec
    )
      return false;
    FitAt = pos.Copy();
    FitBlock = aim.Result;
    FitRefusal = aim.Refusal;
    FitSpec = spec;
    _fitCode = main.Itemstack.Collectible.Code.ToString();
    return true;
  }

  private bool AimFitTakeOff(
    IWorldAccessor world,
    ItemSlot main,
    BlockSelection selection
  ) {
    IBlockAccessor accessor = world.BlockAccessor;
    BlockPos pos = selection.Position;
    BlockPos principal = HandFitAim.PrincipalOf(accessor, pos);
    if (
      accessor.GetBlock(principal) is not IHandFitTakeOff target
      || HandAssemblySpec.Of(accessor.GetBlock(principal)) is not { } spec
      || target.FittedAt(accessor, principal, new HandFitPoint(pos, _hit))
        is not { } removal
    )
      return false;
    _takeOff = pos.Copy();
    _fitRemoval = removal;
    _takeOffSpec = spec;
    return true;
  }

  private void SendFit(IWorldAccessor world, IPlayer player) {
    if (Short) {
      ShowFitRefusal(world, player);
      return;
    }
    Send();
  }

  private void ShowFitRefusal(IWorldAccessor world, IPlayer player) {
    if (FitShortfall(world, player) is { } short_)
      _refuse(short_.Code, short_.Args);
  }

  private bool IsFitShort(IWorldAccessor world, IPlayer player) =>
    FitShortfall(world, player) != null;

  // The first thing the aimed fit lacks, in the order the server checks it: the tool, the companions, the fasteners.
  private (string Code, string[] Args)? FitShortfall(
    IWorldAccessor world,
    IPlayer player
  ) {
    if (HandAssemblyGate.IsCreative(player))
      return null;
    HandAssemblySpec spec = FitSpec!;
    if (
      !HandAssemblyServer.HoldsTool(player.Entity.LeftHandItemSlot, spec.Tool)
    )
      return (
        HandAssemblyServer.NeedsTool,
        [HandAssemblyServer.ToolNoun(world, spec.Tool)]
      );
    if (FitCell is { } cell) {
      foreach (
        HandFitCompanion companion in cell
          .Plan.Companions.GroupBy(c => c.Code)
          .Select(g => new HandFitCompanion(g.Key, g.Sum(c => c.Count)))
      ) {
        int needed =
          companion.Count
          + (WildcardUtil.Match(companion.Code, _fitCode) ? 1 : 0);
        int carried = ExCarried.Count(player, companion.Code);
        if (carried < needed)
          return (
            HandAssemblyServer.NeedsCompanion,
            [
              needed.ToString(),
              HandAssemblyServer.ItemName(world, companion.Code, null),
              carried.ToString(),
            ]
          );
      }
    }
    int cost = FitCell?.Plan.Fasteners ?? spec.PerFit;
    int have = ExCarried.Count(player, spec.Fastener);
    return have < cost
      ? (
        HandAssemblyServer.NeedsFasteners,
        [
          cost.ToString(),
          HandAssemblyServer.FastenerName(world, spec.Fastener),
          have.ToString(),
        ]
      )
      : null;
  }

  private bool AimCap(
    IWorldAccessor world,
    ItemSlot main,
    BlockSelection selection
  ) {
    IBlockAccessor accessor = world.BlockAccessor;
    BlockPos pos = selection.Position;
    if (
      main.Itemstack?.Item == null
      || accessor.GetBlock(pos) is not BlockNetworkNode node
      || HandAssemblySpec.Of(node) is not { Cap: { } cap } spec
      || !HandAssemblyServer.HoldsTool(main, cap)
      || BEBehaviorAssembled.At(accessor, pos) is not { Fixed: true } record
    )
      return false;
    Vec3d hit = selection.HitPosition ?? new Vec3d(0.5, 0.5, 0.5);
    BlockFacing? face = HandAssemblyCaps.NearestArm(accessor, node, pos, hit);
    if (face == null)
      return false;
    CapAt = pos.Copy();
    CapFace = face;
    CapSpec = spec;
    CapRefusal = HandAssemblyCaps.FitRefusal(world, node, pos, record, face);
    _capCode = main.Itemstack.Collectible.Code.ToString();
    return true;
  }

  private bool AimKey(
    IWorldAccessor world,
    ItemSlot main,
    BlockSelection selection
  ) {
    IBlockAccessor accessor = world.BlockAccessor;
    BlockPos pos = selection.Position;
    if (
      main.Itemstack?.Item == null
      || accessor.GetBlock(pos) is not BlockNetworkNode node
      || HandAssemblySpec.Of(node) is not { Laid: false } spec
      || !HandAssemblyServer.HoldsTool(main, spec.Fastener)
      || BEBehaviorAssembled.At(accessor, pos) is not { Fixed: true }
    )
      return false;
    Vec3d hit = selection.HitPosition ?? new Vec3d(0.5, 0.5, 0.5);
    BlockFacing? face = HandAssemblyCaps.NearestArm(accessor, node, pos, hit);
    if (
      face == null
      || HandAssemblyServer.JointFaces(accessor, pos).Contains(face)
      || HandAssemblyCandidates.CrossingAt(accessor, pos, face, node)
        != HandAssemblyCandidates.Crossing.Mates
    )
      return false;
    KeyAt = pos.Copy();
    KeyFace = face;
    KeySpec = spec;
    return true;
  }

  private bool IsKeyShort(IPlayer player) {
    if (HandAssemblyGate.IsCreative(player))
      return false;
    HandAssemblySpec spec = KeySpec!;
    return !HandAssemblyServer.HoldsTool(
        player.Entity.LeftHandItemSlot,
        spec.Tool
      )
      || ExCarried.Count(player, spec.Fastener) < spec.PerJoint;
  }

  private void SendKey(IWorldAccessor world, IPlayer player) {
    if (Short) {
      HandAssemblySpec spec = KeySpec!;
      if (
        !HandAssemblyServer.HoldsTool(player.Entity.LeftHandItemSlot, spec.Tool)
      )
        _refuse(
          HandAssemblyServer.NeedsTool,
          [HandAssemblyServer.ToolNoun(world, spec.Tool)]
        );
      else
        _refuse(
          HandAssemblyServer.NeedsFasteners,
          [
            spec.PerJoint.ToString(),
            HandAssemblyServer.FastenerName(world, spec.Fastener),
            ExCarried.Count(player, spec.Fastener).ToString(),
          ]
        );
      return;
    }
    Send();
  }

  private void SendCap(IWorldAccessor world, IPlayer player) {
    if (Short) {
      ShowCapRefusal(world, player);
      return;
    }
    Send();
  }

  private void ShowCapRefusal(IWorldAccessor world, IPlayer player) {
    HandAssemblySpec spec = CapSpec!;
    if (CapRefusal != null)
      _refuse(CapRefusal, []);
    else if (
      !HandAssemblyServer.HoldsTool(player.Entity.LeftHandItemSlot, spec.Tool)
    )
      _refuse(
        HandAssemblyServer.NeedsTool,
        [HandAssemblyServer.ToolNoun(world, spec.Tool)]
      );
    else
      _refuse(
        HandAssemblyServer.NeedsFasteners,
        [
          spec.PerJoint.ToString(),
          HandAssemblyServer.FastenerName(world, spec.Fastener),
          ExCarried.Count(player, spec.Fastener).ToString(),
        ]
      );
  }

  private bool IsCapShort(IPlayer player) {
    if (CapRefusal != null)
      return true;
    if (HandAssemblyGate.IsCreative(player))
      return false;
    HandAssemblySpec spec = CapSpec!;
    return !HandAssemblyServer.HoldsTool(
        player.Entity.LeftHandItemSlot,
        spec.Tool
      )
      || ExCarried.Count(player, spec.Fastener) < spec.PerJoint;
  }

  private void ShowRefusal(
    IWorldAccessor world,
    IPlayer player,
    HandAssemblySpec spec,
    AssemblyCandidate shown
  ) {
    if (
      !HandAssemblyServer.HoldsTool(player.Entity.LeftHandItemSlot, spec.Tool)
    )
      _refuse(
        HandAssemblyServer.NeedsTool,
        [HandAssemblyServer.ToolNoun(world, spec.Tool)]
      );
    else
      _refuse(
        HandAssemblyServer.NeedsFasteners,
        [
          (shown.Joints * spec.PerJoint).ToString(),
          HandAssemblyServer.FastenerName(world, spec.Fastener),
          ExCarried.Count(player, spec.Fastener).ToString(),
        ]
      );
  }

  private static bool IsFixed(IBlockAccessor world, BlockPos pos) =>
    world.GetBlock(pos) is not BlockNetworkNode
    || BEBehaviorAssembled.At(world, pos) is { Fixed: true };

  private bool IsShort(IPlayer player, AssemblyCandidate shown) {
    if (HandAssemblyGate.IsCreative(player))
      return false;
    HandAssemblySpec spec = Spec!;
    int cost = shown.Joints * spec.PerJoint;
    return !HandAssemblyServer.HoldsTool(
        player.Entity.LeftHandItemSlot,
        spec.Tool
      ) || (cost > 0 && ExCarried.Count(player, spec.Fastener) < cost);
  }

  private void Send() {
    if (_takeOff != null) {
      _channel.SendPacket(
        new AssemblyTakeOff {
          X = _takeOff.X,
          Y = _takeOff.Y,
          Z = _takeOff.Z,
          Dimension = _takeOff.dimension,
          HitX = _hit.X,
          HitY = _hit.Y,
          HitZ = _hit.Z,
        }
      );
      return;
    }
    if (FitAt != null) {
      _channel.SendPacket(
        new AssemblyFit {
          X = FitAt.X,
          Y = FitAt.Y,
          Z = FitAt.Z,
          Dimension = FitAt.dimension,
          Slot = _slot,
          ItemCode = _fitCode,
          HitX = _hit.X,
          HitY = _hit.Y,
          HitZ = _hit.Z,
        }
      );
      return;
    }
    if (KeyAt != null && KeyFace != null) {
      _channel.SendPacket(
        new AssemblyKey {
          X = KeyAt.X,
          Y = KeyAt.Y,
          Z = KeyAt.Z,
          Dimension = KeyAt.dimension,
          Face = KeyFace.Index,
        }
      );
      return;
    }
    if (CapAt != null && CapFace != null) {
      _channel.SendPacket(
        new AssemblyCap {
          X = CapAt.X,
          Y = CapAt.Y,
          Z = CapAt.Z,
          Dimension = CapAt.dimension,
          Face = CapFace.Index,
          Slot = _slot,
          CapCode = _capCode,
        }
      );
      return;
    }
    if (Shown is not { } shown || Aim == null || Part == null)
      return;
    _channel.SendPacket(
      new AssemblyFix {
        X = Aim.Position.X,
        Y = Aim.Position.Y,
        Z = Aim.Position.Z,
        Dimension = Aim.Position.dimension,
        Face = Aim.Face.Index,
        HitX = Aim.HitPosition.X,
        HitY = Aim.HitPosition.Y,
        HitZ = Aim.HitPosition.Z,
        Slot = _slot,
        PartCode = Part.Code.ToString(),
        CandidateCode = shown.Block.Code.ToString(),
      }
    );
  }
}
