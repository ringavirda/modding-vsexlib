using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>Optional contract for a principal block whose interactions depend on which footprint cell was clicked.</summary>
public interface IFillerInteractionTarget {
  bool OnFillerInteractStart(
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection principalSel,
    BlockPos clickedCell
  );

  bool OnFillerInteractStep(
    float secondsUsed,
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection principalSel,
    BlockPos clickedCell
  );

  void OnFillerInteractStop(
    float secondsUsed,
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection principalSel,
    BlockPos clickedCell
  );

  WorldInteraction[] GetFillerInteractionHelp(
    IWorldAccessor world,
    BlockSelection principalSel,
    IPlayer forPlayer,
    BlockPos clickedCell
  );

  /// <summary>Asked when a player holding a placeable block clicks a footprint cell, before the filler
  /// decides whether the engine places it, and on the client before hand assembly claims an unsneaked
  /// click or shows its projection there. True makes the click go to this principal instead; false (the
  /// default) leaves a held block to the engine and to hand assembly. Called on both sides; answer from
  /// state the client has.</summary>
  /// <param name="world">World the click happens in.</param>
  /// <param name="byPlayer">Player holding the block.</param>
  /// <param name="clickedCell">Position of the footprint cell that was clicked.</param>
  /// <returns>True when this principal takes the held block at that cell.</returns>
  bool TakesHeldBlock(
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockPos clickedCell
  ) => false;

  /// <summary>Asked when a player holding a placeable block clicks a footprint cell on a face its filler does not
  /// attach, before the click is swallowed. True lets the engine place the held block against that face, for a
  /// block this principal's structure takes there and no other. False (the default) leaves the face to the
  /// cell's <c>attachFaces</c>.</summary>
  /// <param name="world">World the click happens in.</param>
  /// <param name="held">The block the player holds.</param>
  /// <param name="principal">Position of this principal.</param>
  /// <param name="clickedCell">Position of the footprint cell that was clicked.</param>
  /// <param name="face">The face of the clicked cell the click lands on.</param>
  /// <returns>True when the held block attaches to that face of the cell.</returns>
  bool AttachesHeldBlock(
    IWorldAccessor world,
    Block held,
    BlockPos principal,
    BlockPos clickedCell,
    BlockFacing face
  ) => false;

  /// <summary>Where and as what the held block stands once this principal takes it at <paramref name="aimed"/>;
  /// the placement preview draws that block there instead of across the aimed face. Asked on the client only
  /// when <see cref="TakesHeldBlock"/> answers true for the aimed cell.</summary>
  /// <param name="world">World the aim is in; read only.</param>
  /// <param name="byPlayer">Player holding the block.</param>
  /// <param name="aimed">The selection the player looks at, on a footprint cell of this principal.</param>
  /// <returns>The variant the held block parks as, the cell it stands in (world coordinates) and the lang key
  /// of why the click will refuse to park it there, null when it will not refuse; null (the default) when the
  /// preview draws nothing for the held block.</returns>
  (Block Placed, BlockPos Cell, string? Refusal)? ParkedPose(
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection aimed
  ) => null;
}
