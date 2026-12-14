using System.Collections.Generic;
using System.ComponentModel;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Blocks;

/// <summary>What a control or door looks like to the player right now.</summary>
public enum ControlState {
  /// <summary>The default: a control selectable, a door shut.</summary>
  Shown,

  /// <summary>A door open: its open leaves select, and collide when the door's row says so.</summary>
  Open,

  /// <summary>The control's part is not there: no box, no leaves, no verb.</summary>
  Hidden,
}

/// <summary>Implemented by a principal's block entity or one of its behaviours to answer for the controls it
/// owns. <see cref="ControlBoxes.StateOf"/> asks the entity, then each behaviour, and combines the
/// answers: Hidden if any says Hidden, else Open if any says Open, else Shown.</summary>
public interface IControlStates {
  /// <summary>The state of the control or door <paramref name="controlId"/>, or null for an id this
  /// object does not own. Read on physics threads through the box lookups, so it must not block or
  /// mutate.</summary>
  ControlState? StateOf(string controlId);
}

/// <summary>Implemented by a principal's block entity to name the pose its tracked controls stand in, so their
/// selection boxes follow the drawing.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IControlPose {
  /// <summary>The clip and frame the machine is posed at, or null at rest. Read on physics threads through the
  /// box lookups, so it reads synced state, or on the client the pose the entity draws; it must not block or
  /// mutate.</summary>
  (string Clip, float Frame)? ControlPose { get; }

  /// <summary>The clip and frame the machine stood at one server tick before <see cref="ControlPose"/>, or null at
  /// rest. A click on a tracked control is admitted anywhere in the box swept from this pose to
  /// <see cref="ControlPose"/>, grown by <c>ControlHold.ClickToleranceVoxels</c>, so a click that left the client
  /// before the last tick still lands. Read on physics threads through the box lookups, so it reads synced state,
  /// or on the client the pose the entity draws; it must not block or mutate.</summary>
  /// <remarks>The default answers <see cref="ControlPose"/>: a machine that does not move between ticks sweeps
  /// nothing and needs no override.</remarks>
  (string Clip, float Frame)? PreviousControlPose => ControlPose;
}

/// <summary>Implemented by a principal's block entity or one of its behaviours to add selection boxes to controls the
/// block declares, such as a box over a part the entity holds.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IControlBoxSource {
  /// <summary>The extra selection boxes of the control <paramref name="controlId"/>, voxels (16 to the metre) of the
  /// block's north frame from the principal cell's min corner. <see cref="ControlBoxes"/> adds them to that control's
  /// own boxes, clipped to each cell they cross, for selection only: they never collide. A Hidden control gets none.
  /// Read on physics threads through the box lookups, so it reads synced state; it must not block or mutate.</summary>
  /// <remarks>The part over a cell the structure holds no boxes in is served through
  /// <see cref="FreeCellReach"/>; the source calls <see cref="FreeCellReach.Refresh"/> each time it adds,
  /// removes or moves a box.</remarks>
  /// <param name="controlId">The control's id.</param>
  /// <returns>The boxes, empty for an id this object adds none to.</returns>
  IReadOnlyList<Cuboidf> ControlBoxesOf(string controlId);
}

/// <summary>Implemented by a principal's block entity to answer the collision of its cells from the entity's
/// state, for a body whose shape follows its contents. The answer replaces the cell's row collision; the
/// selection stays the row's.</summary>
/// <remarks>
/// The entity is asked for a filler whose <c>fillerOffsets</c> row carries box keys, and for the principal's own
/// cell of a block with a <c>principalCell</c> that is a mega-block, an <c>IFillerHost</c> node or a
/// <c>ControlBoxes.Collision</c> caller. Read on physics threads through the box lookups, so it must not block or
/// mutate.
/// The client answers from its copy of the entity's tree: the server writes the state into the tree and calls
/// <c>MarkDirty(true)</c> on every change, as vanilla's coal pile does.
/// </remarks>
public interface ICellCollision {
  /// <summary>The collision boxes of the cell at <paramref name="northOffset"/> from the principal, in the placed frame.</summary>
  /// <param name="northOffset">The cell's offset from the principal in cells, in the north-oriented footprint; (0, 0, 0)
  /// is the principal's own cell.</param>
  /// <param name="angle">The structure's angle in degrees, 0 to 359, that turns the north footprint into the placed one.</param>
  /// <returns>The cell's collision boxes in cell units from 0 to 1, or null to keep the row's boxes.</returns>
  Cuboidf[]? CollisionAt(Vec3i northOffset, int angle);
}
