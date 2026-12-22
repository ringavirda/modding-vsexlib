using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Blocks;

/// <summary>Composes a cell's collision and selection boxes from its <see cref="CellBoxes"/> and the
/// states of its controls, and finds a filler's row on its principal's definition.</summary>
public static class ControlBoxes {
  private static readonly Cuboidf[] FullCube =
  [
    new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f),
  ];

  /// <summary>
  /// The collision and selection boxes of one cell for the given control states: door leaves, control boxes,
  /// then the body. A Hidden control drops its box. On 1.22 they carry their id, and each
  /// <see cref="CellBoxes.Reaches"/> entry follows as <see cref="ReachBox"/>es moved by its offset.
  /// </summary>
  /// <remarks>A door whose <see cref="DoorLeaf.Within"/> is not Shown drops its leaves. With no
  /// <see cref="CellBoxes.Selection"/> the body is one box over the collision when the cell has no leaves or
  /// controls, else one per collision box.</remarks>
  /// <param name="turned">The cell's boxes already turned into the placed orientation. When the cell has a
  /// <see cref="CellBoxes.Selection"/>, each <see cref="ControlBox.Box"/> must be the same instance as the
  /// entry it names: Compose drops that entry by reference and substitutes the id-carrying copy.</param>
  /// <param name="state">The state of a control id; ids nothing owns are <see cref="ControlState.Shown"/>.</param>
  public static (Cuboidf[] Collision, Cuboidf[] Selection) Compose(
    CellBoxes turned,
    System.Func<string, ControlState> state
  ) => Compose(turned, state, false);

  /// <summary>
  /// As <see cref="Compose(CellBoxes, System.Func{string, ControlState})"/> for the cell as it stands at
  /// <paramref name="builtStage"/>: only the boxes and controls whose <see cref="StageSpan"/> holds it. A cell
  /// with nothing standing composes no collision and no selection.
  /// </summary>
  /// <param name="builtStage">A construction's built stage, see <see cref="BuiltStage"/>.</param>
  public static (Cuboidf[] Collision, Cuboidf[] Selection) Compose(
    CellBoxes turned,
    System.Func<string, ControlState> state,
    int builtStage
  ) => Compose(turned.At(builtStage), state, false);

  /// <summary>The stage a principal's construction has built.</summary>
  /// <returns><see cref="int.MaxValue"/> when <paramref name="principal"/> is null or has no construction,
  /// so every box stands.</returns>
  public static int BuiltStage(BlockEntity? principal) =>
    principal?.GetBehavior<ExRightClickConstructable>()?.CurrentCompletedStage
    ?? int.MaxValue;

  /// <summary>As the public Compose; <paramref name="keepEmpty"/> leaves an emptied selection empty instead
  /// of falling back to the collision body.</summary>
  internal static (Cuboidf[] Collision, Cuboidf[] Selection) Compose(
    CellBoxes turned,
    System.Func<string, ControlState> state,
    bool keepEmpty
  ) {
    Cuboidf[] body = turned.Collision ?? FullCube;
    var collision = new List<Cuboidf>();
    var selection = new List<Cuboidf>();
    bool hidden = false;

    foreach (DoorLeaf door in turned.Doors ?? []) {
      if (door.Within != null && state(door.Within) != ControlState.Shown)
        continue;
      ControlState s = state(door.Control);
      if (s == ControlState.Hidden) {
        hidden = true;
        continue;
      }
      bool open = s == ControlState.Open;
      Cuboidf[] leaves = open ? door.Open : door.Shut;
      foreach (Cuboidf leaf in leaves)
        selection.Add(WithId(leaf, door.Control));
      if (!open || door.OpenCollides)
        collision.AddRange(leaves);
    }
    collision.AddRange(body);

    foreach (ControlBox control in turned.Controls ?? []) {
      if (state(control.Id) == ControlState.Hidden)
        hidden = true;
      else
        selection.Add(WithId(control.Box, control.Id));
    }

    if (turned.Selection == null)
      selection.AddRange(BodyBoxes(turned, body));
    else
      foreach (Cuboidf box in turned.Selection)
        if (!IsControlBox(turned.Controls, box))
          selection.Add(box);

    if (selection.Count == 0 && hidden && !keepEmpty)
      selection.AddRange(BodyBoxes(turned, body));
#if GAME_GE_1_22
    foreach (CellReach reach in turned.Reaches ?? [])
    {
      (Cuboidf[] reachCollision, Cuboidf[] reachSelection) = Compose(
        CellBoxes.Reached(reach),
        state,
        keepEmpty
      );
      foreach (Cuboidf box in reachCollision)
        collision.Add(Reaching(box, reach.Offset));
      foreach (Cuboidf box in reachSelection)
        selection.Add(Reaching(box, reach.Offset));
    }
#endif
    return ([.. collision], [.. selection]);
  }

#if GAME_GE_1_22
  private static ReachBox Reaching(Cuboidf box, Vec3i offset) =>
    new(
      new Cuboidf(
        box.X1 + offset.X,
        box.Y1 + offset.Y,
        box.Z1 + offset.Z,
        box.X2 + offset.X,
        box.Y2 + offset.Y,
        box.Z2 + offset.Z
      ),
      offset,
      (box as CuboidfWithId)?.Id
    );
#endif

  /// <summary>The body selection of a cell with no selection list: each box of <paramref name="body"/> when
  /// the cell has door leaves or control boxes, so a proud frame covers only its own stiles; else the one
  /// box over <paramref name="body"/>.</summary>
  private static Cuboidf[] BodyBoxes(CellBoxes turned, Cuboidf[] body) =>
    (turned.Doors?.Count ?? 0) + (turned.Controls?.Count ?? 0) > 0
      ? [.. System.Linq.Enumerable.Select(body, b => b.Clone())]
      : BodyBox(body);

  /// <summary>The one box over <paramref name="boxes"/>.</summary>
  /// <returns>No box when there is nothing to bound.</returns>
  internal static Cuboidf[] BodyBox(IEnumerable<Cuboidf> boxes) {
    var all = new List<Cuboidf>(boxes);
    if (all.Count == 0)
      return [];
    var bounds = all[0].Clone();
    foreach (Cuboidf box in all) {
      bounds.X1 = System.Math.Min(bounds.X1, box.X1);
      bounds.Y1 = System.Math.Min(bounds.Y1, box.Y1);
      bounds.Z1 = System.Math.Min(bounds.Z1, box.Z1);
      bounds.X2 = System.Math.Max(bounds.X2, box.X2);
      bounds.Y2 = System.Math.Max(bounds.Y2, box.Y2);
      bounds.Z2 = System.Math.Max(bounds.Z2, box.Z2);
    }
    return [bounds];
  }

  /// <summary>
  /// The state of <paramref name="controlId"/> on a principal: the answers of
  /// <paramref name="principal"/> and of each of its behaviours that implement
  /// <see cref="IControlStates"/>, combined as Hidden if any says Hidden, else Open if any says Open.
  /// </summary>
  /// <returns><see cref="ControlState.Shown"/> when <paramref name="principal"/> is null or nothing owns the id.</returns>
  public static ControlState StateOf(BlockEntity? principal, string controlId) {
    if (principal == null)
      return ControlState.Shown;
    ControlState result = ControlState.Shown;
    if (principal is IControlStates self)
      result = Combine(result, self.StateOf(controlId));
    foreach (BlockEntityBehavior behavior in principal.Behaviors)
      if (behavior is IControlStates answers)
        result = Combine(result, answers.StateOf(controlId));
    return result;
  }

  private static ControlState Combine(ControlState so, ControlState? answer) =>
    answer switch {
      ControlState.Hidden => ControlState.Hidden,
      ControlState.Open when so != ControlState.Hidden => ControlState.Open,
      _ => so,
    };

  private static bool IsControlBox(
    IReadOnlyList<ControlBox>? controls,
    Cuboidf box
  ) {
    foreach (ControlBox control in controls ?? [])
      if (ReferenceEquals(control.Box, box))
        return true;
    return false;
  }

  private static Cuboidf WithId(Cuboidf box, string id) {
#if GAME_GE_1_22
    if (box is CuboidfWithId { Id: { } have } && have == id)
      return box;
    return new CuboidfWithId(box) { Id = id };
#else
    return box;
#endif
  }

  #region Tracked controls

  private const float VoxelsPerBlock = 16f;

  private static (string Clip, float Frame)? PoseOf(BlockEntity? principal) {
    if (principal is IControlPose self && self.ControlPose is { } pose)
      return pose;
    foreach (BlockEntityBehavior behavior in principal?.Behaviors ?? [])
      if (behavior is IControlPose answers && answers.ControlPose is { } posed)
        return posed;
    return null;
  }

  private static (string Clip, float Frame)? PreviousPoseOf(
    BlockEntity? principal
  ) {
    if (principal is IControlPose self && self.PreviousControlPose is { } pose)
      return pose;
    foreach (BlockEntityBehavior behavior in principal?.Behaviors ?? [])
      if (
        behavior is IControlPose answers
        && answers.PreviousControlPose is { } posed
      )
        return posed;
    return null;
  }

  internal static bool HasExtras(BlockEntity? principal) {
    if (principal is IControlBoxSource)
      return true;
    foreach (BlockEntityBehavior behavior in principal?.Behaviors ?? [])
      if (behavior is IControlBoxSource)
        return true;
    return false;
  }

  /// <summary>The extra boxes of control <paramref name="id"/> from the entity and its behaviours, in blocks of the
  /// north frame from the principal cell's min corner.</summary>
  private static List<Cuboidf> ExtrasOf(BlockEntity? principal, string id) {
    var extras = new List<Cuboidf>();
    if (principal is IControlBoxSource self)
      AddExtras(extras, self.ControlBoxesOf(id));
    foreach (BlockEntityBehavior behavior in principal?.Behaviors ?? [])
      if (behavior is IControlBoxSource answers)
        AddExtras(extras, answers.ControlBoxesOf(id));
    return extras;
  }

  private static void AddExtras(
    List<Cuboidf> into,
    IReadOnlyList<Cuboidf> voxels
  ) {
    foreach (Cuboidf box in voxels)
      into.Add(
        new Cuboidf(
          box.X1 / VoxelsPerBlock,
          box.Y1 / VoxelsPerBlock,
          box.Z1 / VoxelsPerBlock,
          box.X2 / VoxelsPerBlock,
          box.Y2 / VoxelsPerBlock,
          box.Z2 / VoxelsPerBlock
        )
      );
  }

  private static bool HasTracked(Block principal) {
    foreach (BlockControl control in BlockControls.Of(principal))
      if (control.Track != null)
        return true;
    return false;
  }

  /// <summary>The box of tracked control <paramref name="control"/> at the entity's pose, in blocks of the
  /// north frame from the principal cell's min corner.</summary>
  private static Cuboidf TrackedAt(BlockControl control, BlockEntity? principal) {
    (string Clip, float Frame)? pose = PoseOf(principal);
    Cuboidf voxels = control.Track!.BoxAt(pose?.Clip, pose?.Frame ?? 0f);
    return new Cuboidf(
      voxels.X1 / VoxelsPerBlock,
      voxels.Y1 / VoxelsPerBlock,
      voxels.Z1 / VoxelsPerBlock,
      voxels.X2 / VoxelsPerBlock,
      voxels.Y2 / VoxelsPerBlock,
      voxels.Z2 / VoxelsPerBlock
    );
  }

  /// <summary>The hull, in blocks of the north frame, of the box of tracked control <paramref name="control"/> at
  /// every pose the entity passed between its previous and current <see cref="IControlPose"/>: both end boxes
  /// and, within one clip, the box at each key frame strictly between them.</summary>
  private static Cuboidf SweptAt(BlockControl control, BlockEntity? principal) {
    ControlTrack track = control.Track!;
    (string Clip, float Frame)? now = PoseOf(principal);
    (string Clip, float Frame)? before = PreviousPoseOf(principal);
    var voxels = new List<Cuboidf>
    {
      track.BoxAt(before?.Clip, before?.Frame ?? 0f),
      track.BoxAt(now?.Clip, now?.Frame ?? 0f),
    };
    if (
      before is { } from
      && now is { } to
      && from.Clip == to.Clip
      && track.Clips.TryGetValue(from.Clip, out ControlTrackKey[]? keys)
    ) {
      float low = System.Math.Min(from.Frame, to.Frame);
      float high = System.Math.Max(from.Frame, to.Frame);
      foreach (ControlTrackKey key in keys)
        if (key.Frame > low && key.Frame < high)
          voxels.Add(key.Box);
    }
    var hull = new Cuboidf(
      float.MaxValue,
      float.MaxValue,
      float.MaxValue,
      float.MinValue,
      float.MinValue,
      float.MinValue
    );
    foreach (Cuboidf box in voxels) {
      hull.X1 = System.Math.Min(hull.X1, box.X1);
      hull.Y1 = System.Math.Min(hull.Y1, box.Y1);
      hull.Z1 = System.Math.Min(hull.Z1, box.Z1);
      hull.X2 = System.Math.Max(hull.X2, box.X2);
      hull.Y2 = System.Math.Max(hull.Y2, box.Y2);
      hull.Z2 = System.Math.Max(hull.Z2, box.Z2);
    }
    return new Cuboidf(
      hull.X1 / VoxelsPerBlock,
      hull.Y1 / VoxelsPerBlock,
      hull.Z1 / VoxelsPerBlock,
      hull.X2 / VoxelsPerBlock,
      hull.Y2 / VoxelsPerBlock,
      hull.Z2 / VoxelsPerBlock
    );
  }

  private static Cuboidf? ClipToCell(Cuboidf box, Vec3i north, int angle) {
    float x1 = System.Math.Max(box.X1 - north.X, 0f);
    float y1 = System.Math.Max(box.Y1 - north.Y, 0f);
    float z1 = System.Math.Max(box.Z1 - north.Z, 0f);
    float x2 = System.Math.Min(box.X2 - north.X, 1f);
    float y2 = System.Math.Min(box.Y2 - north.Y, 1f);
    float z2 = System.Math.Min(box.Z2 - north.Z, 1f);
    if (x1 >= x2 || y1 >= y2 || z1 >= z2)
      return null;
    return ExOrientation.RotateBoxes(
      [new Cuboidf(x1, y1, z1, x2, y2, z2)],
      angle
    )[0];
  }

  private static Cuboidf[] WithTracked(
    Cuboidf[] selection,
    Block principal,
    BlockEntity? entity,
    Vec3i north,
    int angle,
    bool principalCell = false
  ) {
    bool extras = HasExtras(entity);
    if (!extras && !HasTracked(principal))
      return selection;
    var all = new List<Cuboidf>(selection);
#if GAME_GE_1_22
    if (principalCell)
      foreach (
        (Vec3i reach, Cuboidf piece, string id) in ExtraReaches(
          principal,
          entity,
          angle,
          false
        )
      )
        all.Add(Reaching(WithId(piece, id), reach));
#endif
    foreach (BlockControl control in BlockControls.Of(principal)) {
      if (
        (control.Track == null && !extras)
        || StateOf(entity, control.Id) == ControlState.Hidden
      )
        continue;
      if (
        control.Track != null
        && ClipToCell(TrackedAt(control, entity), north, angle) is { } clipped
      )
        all.Add(WithId(clipped, control.Id));
      if (extras)
        foreach (Cuboidf extra in ExtrasOf(entity, control.Id))
          if (ClipToCell(extra, north, angle) is { } part)
            all.Add(WithId(part, control.Id));
    }
    return [.. all];
  }

  /// <summary>The cells a box in blocks overlaps, as offsets from the cell its frame starts in; none for an
  /// empty box.</summary>
  internal static IEnumerable<Vec3i> CellsOf(Cuboidf box) {
    for (
      int x = (int)System.Math.Floor(box.X1);
      x < System.Math.Ceiling(box.X2);
      x++
    )
      for (
        int y = (int)System.Math.Floor(box.Y1);
        y < System.Math.Ceiling(box.Y2);
        y++
      )
        for (
          int z = (int)System.Math.Floor(box.Z1);
          z < System.Math.Ceiling(box.Z2);
          z++
        )
          yield return new Vec3i(x, y, z);
  }

  /// <summary>Whether <paramref name="box"/> is a <see cref="ReachBox"/>; always false before 1.22.</summary>
  internal static bool IsReach(Cuboidf box) {
#if GAME_GE_1_22
    return box is ReachBox;
#else
    return false;
#endif
  }

  /// <summary>The cells of <paramref name="principal"/> that serve their own part of the extra boxes: its own
  /// and each <c>fillerOffsets</c> row with boxes, as north-frame offsets.</summary>
  private static HashSet<(int, int, int)> StructureCells(Block principal) {
    var cells = new HashSet<(int, int, int)> { (0, 0, 0) };
    if (principal is IFillerHost host)
      foreach ((int, int, int) key in TableOf(principal, host).North.Keys)
        cells.Add(key);
    return cells;
  }

#if GAME_GE_1_22
  /// <summary>The pieces of the entity's <see cref="IControlBoxSource"/> boxes that lie over cells the
  /// structure holds no boxes in, each as the part in one such cell, turned to the placed frame, with the
  /// control id and the cell's offset from the principal in the placed frame.</summary>
  /// <param name="every">Whether a Hidden control's pieces are listed too.</param>
  private static List<(Vec3i Reach, Cuboidf Piece, string Id)> ExtraReaches(
    Block principal,
    BlockEntity? entity,
    int angle,
    bool every
  )
  {
    var found = new List<(Vec3i, Cuboidf, string)>();
    if (!HasExtras(entity))
      return found;
    HashSet<(int, int, int)> held = StructureCells(principal);
    foreach (BlockControl control in BlockControls.Of(principal))
    {
      if (!every && StateOf(entity, control.Id) == ControlState.Hidden)
        continue;
      foreach (Cuboidf extra in ExtrasOf(entity, control.Id))
      foreach (Vec3i cell in CellsOf(extra))
        if (
          !held.Contains((cell.X, cell.Y, cell.Z))
          && ClipToCell(extra, cell, angle) is { } piece
        )
          found.Add(
            (ExOrientation.RotateOffset(cell, angle), piece, control.Id)
          );
    }
    return found;
  }
#endif

  /// <summary>The cells outside the structure that its entity's <see cref="IControlBoxSource"/> boxes reach
  /// into, whatever the control states.</summary>
  /// <returns>One pair per piece, the principal cell and the reached cell, both world positions in
  /// <paramref name="pos"/>'s dimension; new positions. Empty before 1.22.</returns>
  internal static List<(BlockPos Owner, BlockPos Reached)> ExtraReachesOf(
    Block principal,
    BlockEntity? entity,
    BlockPos pos
  ) {
    var pairs = new List<(BlockPos, BlockPos)>();
#if GAME_GE_1_22
    PlacedFor(principal, out int angle);
    foreach (
      (Vec3i reach, _, _) in ExtraReaches(principal, entity, angle, true)
    )
      pairs.Add((pos.Copy(), pos.AddCopy(reach.X, reach.Y, reach.Z)));
#endif
    return pairs;
  }

  /// <summary>
  /// Every piece of control <paramref name="id"/>, whole: a tracked control as one box at the entity's
  /// <see cref="IControlPose"/>, a fixed one as its rows' boxes of every cell, then the entity's
  /// <see cref="IControlBoxSource"/> boxes.
  /// </summary>
  /// <returns>Boxes in blocks relative to the principal's position, turned by the structure angle; empty when
  /// the control is unknown or Hidden. The tracked and extra boxes are not clipped to the footprint. A fixed
  /// control's pieces are those standing at the entity's <see cref="BuiltStage"/>.</returns>
  internal static Cuboidf[] BoxesOf(
    Block principal,
    BlockEntity? entity,
    string id
  ) {
    if (
      BlockControls.Find(principal, id) is not { } control
      || StateOf(entity, id) == ControlState.Hidden
    )
      return [];
    PlacedCell? own = PlacedFor(principal, out int angle);
    if (control.Track != null)
      return ExOrientation.RotateBoxes(
        [TrackedAt(control, entity), .. ExtrasOf(entity, id)],
        angle
      );

    int stage = BuiltStage(entity);
    var boxes = new List<Cuboidf>();
    AddPieces(boxes, own?.Boxes, id, new Vec3i(0, 0, 0), stage);
    if (principal is IFillerHost host)
      foreach (
        KeyValuePair<(int, int, int), CellBoxes> row in TableOf(
          principal,
          host
        ).North
      ) {
        Vec3i off = ExOrientation.RotateOffset(
          row.Key.Item1,
          row.Key.Item2,
          row.Key.Item3,
          angle
        );
        AddPieces(boxes, row.Value.Turned(angle), id, off, stage);
      }
    return
    [
      .. boxes,
      .. ExOrientation.RotateBoxes([.. ExtrasOf(entity, id)], angle),
    ];
  }

  /// <summary>
  /// The boxes <see cref="BoxesOf"/> gives, except that a tracked control's box is the hull of its boxes between
  /// the entity's <see cref="IControlPose.PreviousControlPose"/> and <see cref="IControlPose.ControlPose"/>.
  /// </summary>
  /// <returns>Boxes in blocks relative to the principal's position, turned by the structure angle; empty when
  /// the control is unknown or Hidden.</returns>
  internal static Cuboidf[] SweptBoxesOf(
    Block principal,
    BlockEntity? entity,
    string id
  ) {
    if (
      BlockControls.Find(principal, id) is not { Track: not null } control
      || StateOf(entity, id) == ControlState.Hidden
    )
      return BoxesOf(principal, entity, id);
    PlacedFor(principal, out int angle);
    return ExOrientation.RotateBoxes(
      [SweptAt(control, entity), .. ExtrasOf(entity, id)],
      angle
    );
  }

  private static void AddPieces(
    List<Cuboidf> into,
    CellBoxes? cell,
    string id,
    Vec3i offset,
    int stage
  ) {
    foreach (ControlBox control in cell?.Controls ?? [])
      if (control.Id == id && control.Span.Holds(stage))
        into.Add(control.Box.Clone().Translate(offset.X, offset.Y, offset.Z));
  }

  #endregion

  #region Filler lookup

  private sealed class RowTable(
    Dictionary<(int, int, int), CellBoxes> north,
    bool keepEmpty
  ) {
    public readonly Dictionary<(int, int, int), CellBoxes> North = north;
    public readonly bool KeepEmpty = keepEmpty;
    public readonly bool Reaching = north.Values.Any(r => r.Reaches != null);
    public readonly HashSet<(int, int, int)> Overhanging =
    [
      .. north.Where(r => r.Value.Overhang).Select(r => r.Key),
    ];
    public readonly ConcurrentDictionary<
      (int, int, int, int),
      PlacedCell
    > Turned = new();
  }

  internal sealed class PlacedCell {
    private sealed class View(CellBoxes boxes, bool keepEmpty) {
      public readonly CellBoxes Boxes = boxes;
      public readonly (Cuboidf[] Collision, Cuboidf[] Selection)? Static =
        HasStates(boxes)
        || (boxes.Reaches?.Any(r => HasStates(r.Boxes)) ?? false)
          ? null
          : Compose(boxes, _ => ControlState.Shown, keepEmpty);

      private static bool HasStates(CellBoxes boxes) =>
        boxes.Controls is { Count: > 0 } || boxes.Doors is { Count: > 0 };

      public (Cuboidf[] Collision, Cuboidf[] Selection) At(
        BlockEntity? principal
      ) => Static ?? Compose(Boxes, id => StateOf(principal, id), keepEmpty);
    }

    public readonly CellBoxes Boxes;
    private readonly bool _keepEmpty;
    private readonly bool _staged;
    private readonly int _lastChange;
    private readonly View _plain;
    private readonly ConcurrentDictionary<int, View> _stages = new();

    public PlacedCell(CellBoxes boxes, bool keepEmpty) {
      Boxes = boxes;
      _keepEmpty = keepEmpty;
      _staged = boxes.IsStaged;
      _lastChange = boxes.LastChange;
      _plain = new View(boxes, keepEmpty);
    }

    private View ViewOf(BlockEntity? principal) =>
      !_staged
        ? _plain
        : _stages.GetOrAdd(
          System.Math.Min(BuiltStage(principal), _lastChange),
          static (stage, a) => new View(a.Boxes.At(stage), a.KeepEmpty),
          (Boxes, KeepEmpty: _keepEmpty)
        );

    public (Cuboidf[] Collision, Cuboidf[] Selection) At(
      IBlockAccessor accessor,
      BlockPos principalPos
    ) {
      if (!_staged && _plain.Static is { } cached)
        return cached;
      BlockEntity? principalBe = accessor.GetBlockEntity(principalPos);
      return ViewOf(principalBe).At(principalBe);
    }

    /// <summary>The cell's boxes as they stand at the principal's built stage.</summary>
    public CellBoxes BoxesAt(IBlockAccessor accessor, BlockPos principalPos) =>
      _staged ? ViewOf(accessor.GetBlockEntity(principalPos)).Boxes : Boxes;
  }

  private static readonly ConditionalWeakTable<Block, RowTable> Tables = new();

  private static RowTable TableOf(Block principal, IFillerHost host) =>
    Tables.GetValue(
      principal,
      _ => {
        var north = new Dictionary<(int, int, int), CellBoxes>();
        foreach (
          FillerOffset off in StructureFillers.ReadOffsets(host.FillerOffsets)
        )
          if (off.Boxes != null)
            north[(off.Offset.X, off.Offset.Y, off.Offset.Z)] = off.Boxes;
        return new RowTable(north, BlockControls.HasParts(principal));
      }
    );

  internal static Cuboidf[]? EntityCollision(
    IBlockAccessor accessor,
    BlockPos principalPos,
    Vec3i northOffset,
    int angle
  ) =>
    accessor.GetBlockEntity(principalPos) is ICellCollision answers
      ? answers.CollisionAt(northOffset, angle)
      : null;

  /// <summary>
  /// The boxes a filler at <paramref name="pos"/> answers with, composed from its principal's
  /// <c>fillerOffsets</c> row.
  /// </summary>
  /// <remarks>
  /// The row is read at the north offset <c>RotateOffset(pos - principal, (360 - angle) % 360)</c>, <c>angle</c>
  /// the host's <see cref="IFillerHost.StructureAngle"/>. An <see cref="ICellCollision"/> entity on the principal
  /// replaces the composed collision when it answers non-null.
  /// </remarks>
  /// <returns>False when the filler has no principal, the principal is gone or is not an
  /// <see cref="IFillerHost"/>, or its definition has no row with box keys at that offset.</returns>
  internal static bool TryFiller(
    IBlockAccessor accessor,
    BlockPos pos,
    BlockEntityStructureFiller? filler,
    out (Cuboidf[] Collision, Cuboidf[] Selection) boxes
  ) {
    try {
      return ComposeFiller(accessor, pos, filler, out boxes);
    } catch (System.Exception error) {
      Failed(error, accessor.GetBlock(pos), pos);
      boxes = default;
      return false;
    }
  }

  private static readonly ConcurrentDictionary<
    (string Code, int X, int Y, int Z),
    byte
  > Reported = new();

  /// <summary>Lets every block and position be logged again; run when a world starts loading.</summary>
  internal static void ResetForWorld() => Reported.Clear();

  /// <summary>Runs a box query and answers <paramref name="fallback"/> in its place when it throws, logging the
  /// failure once per block and position. Box queries run off the main thread (physics, the sound reverb scan, the
  /// ray walk), where an exception ends the client, while the main thread changes the state they read.</summary>
  /// <typeparam name="T">What the query answers.</typeparam>
  /// <param name="block">The block whose boxes are asked, named in the log line; null names none.</param>
  /// <param name="pos">The block's position, in the log line and the once-only key.</param>
  /// <param name="compose">The query; runs on the caller's thread.</param>
  /// <param name="fallback">The answer when <paramref name="compose"/> throws.</param>
  /// <returns><paramref name="compose"/>'s answer, or <paramref name="fallback"/> when it threw.</returns>
  public static T Guarded<T>(
    Block? block,
    BlockPos pos,
    System.Func<T> compose,
    T fallback
  ) {
    try {
      return compose();
    } catch (System.Exception error) {
      Failed(error, block, pos);
      return fallback;
    }
  }

  /// <summary>Logs a box path that threw once per block and position.</summary>
  private static void Failed(System.Exception error, Block? block, BlockPos pos) {
    string code = block?.Code?.ToString() ?? "";
    if (Reported.TryAdd((code, pos.X, pos.Y, pos.Z), 0))
      ExDefinitions.Logger?.Error(
        "Boxes of {0} at {1} failed, stand-in boxes answer: {2}",
        code,
        pos,
        error
      );
  }

  private static bool ComposeFiller(
    IBlockAccessor accessor,
    BlockPos pos,
    BlockEntityStructureFiller? filler,
    out (Cuboidf[] Collision, Cuboidf[] Selection) boxes
  ) {
    boxes = default;
    if (
      !FindCell(
        accessor,
        pos,
        filler,
        out Block? principal,
        out BlockPos? principalPos,
        out Vec3i? north,
        out int angle,
        out PlacedCell? placed
      )
    )
      return false;

    (Cuboidf[] collision, Cuboidf[] selection) = placed!.At(
      accessor,
      principalPos!
    );
    boxes = (
      EntityCollision(accessor, principalPos!, north!, angle) ?? collision,
      WithTracked(
        selection,
        principal!,
        accessor.GetBlockEntity(principalPos!),
        north!,
        angle
      )
    );
    return true;
  }

  /// <summary>
  /// The particle collision boxes of the filler at <paramref name="pos"/>: its row's
  /// <see cref="CellBoxes.ParticleCollision"/> turned to the placed orientation, else the cell's composed
  /// collision.
  /// </summary>
  /// <returns>False when <see cref="TryFiller"/> is.</returns>
  internal static bool TryFillerParticles(
    IBlockAccessor accessor,
    BlockPos pos,
    BlockEntityStructureFiller? filler,
    out Cuboidf[] boxes
  ) {
    try {
      return ComposeParticles(accessor, pos, filler, out boxes);
    } catch (System.Exception error) {
      Failed(error, accessor.GetBlock(pos), pos);
      boxes = [];
      return false;
    }
  }

  private static bool ComposeParticles(
    IBlockAccessor accessor,
    BlockPos pos,
    BlockEntityStructureFiller? filler,
    out Cuboidf[] boxes
  ) {
    boxes = [];
    if (
      !FindCell(
        accessor,
        pos,
        filler,
        out _,
        out BlockPos? principalPos,
        out Vec3i? north,
        out int angle,
        out PlacedCell? placed
      )
    )
      return false;
    boxes =
      placed!.BoxesAt(accessor, principalPos!).ParticleCollision
      ?? EntityCollision(accessor, principalPos!, north!, angle)
      ?? placed.At(accessor, principalPos!).Collision;
    return true;
  }

  private static bool FindCell(
    IBlockAccessor accessor,
    BlockPos pos,
    BlockEntityStructureFiller? filler,
    out Block? principal,
    out BlockPos? principalPos,
    out Vec3i? north,
    out int angle,
    out PlacedCell? placed
  ) {
    principal = null;
    principalPos = null;
    north = null;
    angle = 0;
    placed = null;
    if (filler?.Principal is not { } pp)
      return false;
    principalPos = pp;
    principal = accessor.GetBlock(pp);
    if (
      principal == null
      || principal.Id == 0
      || principal is not IFillerHost host
    )
      return false;

    angle = ((host.StructureAngle % 360) + 360) % 360;
    north = ExOrientation.RotateOffset(
      pos.X - pp.X,
      pos.Y - pp.Y,
      pos.Z - pp.Z,
      (360 - angle) % 360
    );
    RowTable table = TableOf(principal, host);
    if (
      !table.North.TryGetValue((north.X, north.Y, north.Z), out CellBoxes? row)
    )
      return false;

    placed = PlacedOf(table, (north.X, north.Y, north.Z), row, angle);
    return true;
  }

  private static PlacedCell PlacedOf(
    RowTable table,
    (int, int, int) north,
    CellBoxes row,
    int angle
  ) =>
    table.Turned.GetOrAdd(
      (north.Item1, north.Item2, north.Item3, angle),
      static (_, a) => new PlacedCell(a.row.Turned(a.angle), a.KeepEmpty),
      (row, angle, table.KeepEmpty)
    );

  /// <summary>The collision boxes a filler at <paramref name="cell"/> stands with once <paramref name="principal"/>
  /// is placed at <paramref name="principalPos"/>: its <c>fillerOffsets</c> row turned and every control shown,
  /// at stage 0 when the block declares <see cref="ExRightClickConstructable"/>, else as it stands built.</summary>
  /// <returns>Null when <paramref name="principal"/> is no <see cref="IFillerHost"/> or has no row with box keys
  /// at the cell; empty when the row stands no collision then.</returns>
  internal static Cuboidf[]? PlacingCollision(
    Block principal,
    BlockPos principalPos,
    BlockPos cell
  ) {
    if (principal is not IFillerHost host)
      return null;
    int angle = ((host.StructureAngle % 360) + 360) % 360;
    Vec3i north = ExOrientation.RotateOffset(
      cell.X - principalPos.X,
      cell.Y - principalPos.Y,
      cell.Z - principalPos.Z,
      (360 - angle) % 360
    );
    (int, int, int) key = (north.X, north.Y, north.Z);
    RowTable table = TableOf(principal, host);
    if (!table.North.TryGetValue(key, out CellBoxes? row))
      return null;
    bool constructed =
      principal.BlockEntityBehaviors?.Any(b =>
        b.Name == "ExRightClickConstructable"
      ) ?? false;
    CellBoxes turned = PlacedOf(table, key, row, angle).Boxes;
    return Compose(
      turned.At(constructed ? 0 : turned.LastChange),
      _ => ControlState.Shown,
      table.KeepEmpty
    ).Collision;
  }

  /// <summary>
  /// The collision boxes that stand in each cell of <paramref name="principal"/> at <paramref name="to"/> and
  /// did not at <paramref name="from"/>: its own cell and every filler cell of its <c>fillerOffsets</c>.
  /// </summary>
  /// <param name="principal">The principal's block, placed at <paramref name="principalPos"/>.</param>
  /// <param name="principalPos">The principal's position.</param>
  /// <param name="from">The built stage the construction stands at.</param>
  /// <param name="to">The stage it is about to stand at.</param>
  /// <returns>One entry per cell that gains a box, with its world position and the boxes in cell coordinates
  /// turned to the placed orientation; empty when no cell gains one. Entity-answered collision is not
  /// read.</returns>
  internal static List<(BlockPos Cell, Cuboidf[] Boxes)> ArrivingCollision(
    Block principal,
    BlockPos principalPos,
    int from,
    int to
  ) {
    var arriving = new List<(BlockPos, Cuboidf[])>();
    void Add(BlockPos cell, PlacedCell placed) {
      Cuboidf[] before = placed.Boxes.At(from).Collision ?? [];
      Cuboidf[] gained =
      [
        .. (placed.Boxes.At(to).Collision ?? []).Where(b =>
          !before.Any(o => o.Equals(b))
        ),
      ];
      if (gained.Length > 0)
        arriving.Add((cell, gained));
    }
    if (PlacedFor(principal, out _) is { } own)
      Add(principalPos, own);
    if (principal is IFillerHost host) {
      int angle = ((host.StructureAngle % 360) + 360) % 360;
      RowTable table = TableOf(principal, host);
      foreach (((int X, int Y, int Z) north, CellBoxes row) in table.North) {
        Vec3i turned = ExOrientation.RotateOffset(
          new Vec3i(north.X, north.Y, north.Z),
          angle
        );
        Add(
          principalPos.AddCopy(turned.X, turned.Y, turned.Z),
          PlacedOf(table, north, row, angle)
        );
      }
    }
    return arriving;
  }

  /// <summary>Whether any cell of <paramref name="block"/>, its own or a <c>fillerOffsets</c> row, carries a
  /// <see cref="CellBoxes.Reaches"/> entry.</summary>
  internal static bool HasReaches(Block block) =>
    PrincipalOf(block).Reaching
    || (block is IFillerHost host && TableOf(block, host).Reaching);

  /// <summary>
  /// Every cell a structure's cells reach into, for <paramref name="principal"/> placed at
  /// <paramref name="pos"/>: its own cell's and each filler row's <see cref="CellBoxes.Reaches"/> at every
  /// stage, turned to the placed orientation.
  /// </summary>
  /// <returns>One pair per reach, the carrying cell and the reached cell, both world positions in
  /// <paramref name="pos"/>'s dimension; new positions. Empty when <see cref="HasReaches"/> is false.</returns>
  internal static List<(BlockPos Owner, BlockPos Reached)> ReachesOf(
    Block principal,
    BlockPos pos
  ) {
    var pairs = new List<(BlockPos, BlockPos)>();
    void Add(BlockPos owner, CellBoxes turned) {
      foreach (CellReach reach in turned.Reaches ?? [])
        pairs.Add(
          (owner, owner.AddCopy(reach.Offset.X, reach.Offset.Y, reach.Offset.Z))
        );
    }
    if (PlacedFor(principal, out _) is { Boxes.Reaches: not null } own)
      Add(pos.Copy(), own.Boxes);
    if (principal is IFillerHost host) {
      int angle = ((host.StructureAngle % 360) + 360) % 360;
      RowTable table = TableOf(principal, host);
      foreach (((int X, int Y, int Z) north, CellBoxes row) in table.North) {
        if (row.Reaches == null)
          continue;
        Vec3i turned = ExOrientation.RotateOffset(
          new Vec3i(north.X, north.Y, north.Z),
          angle
        );
        Add(
          pos.AddCopy(turned.X, turned.Y, turned.Z),
          PlacedOf(table, north, row, angle).Boxes
        );
      }
    }
    return pairs;
  }

  /// <summary>The cells of <paramref name="principal"/> placed at <paramref name="pos"/> that its
  /// <c>fillerOffsets</c> rows with boxes give, turned to the placed orientation, each with whether its row's
  /// boxes reach past the cell in any state or stage (<see cref="CellBoxes.Overhang"/>).</summary>
  /// <returns>New positions in <paramref name="pos"/>'s dimension; empty for a block that is no filler host.</returns>
  internal static List<(BlockPos Cell, bool Overhangs)> RowCellsOf(
    Block principal,
    BlockPos pos
  ) {
    var cells = new List<(BlockPos, bool)>();
    if (principal is not IFillerHost host)
      return cells;
    int angle = ((host.StructureAngle % 360) + 360) % 360;
    RowTable table = TableOf(principal, host);
    foreach ((int X, int Y, int Z) north in table.North.Keys) {
      Vec3i turned = ExOrientation.RotateOffset(
        new Vec3i(north.X, north.Y, north.Z),
        angle
      );
      cells.Add(
        (
          pos.AddCopy(turned.X, turned.Y, turned.Z),
          table.Overhanging.Contains(north)
        )
      );
    }
    return cells;
  }

  #endregion

  #region Principal cell

  private sealed class PrincipalTable(CellBoxes? row, bool keepEmpty) {
    public readonly CellBoxes? Row = row;
    public readonly bool KeepEmpty = keepEmpty;
    public readonly bool Reaching = row?.Reaches != null;
    public readonly ConcurrentDictionary<int, PlacedCell> Turned = new();
  }

  private static readonly ConditionalWeakTable<
    Block,
    PrincipalTable
  > Principals = new();

  private static PrincipalTable PrincipalOf(Block block) =>
    Principals.GetValue(
      block,
      b => new PrincipalTable(PrincipalRow(b), BlockControls.HasParts(b))
    );

  /// <summary>The block's own cell from its layout or <c>attributes.principalCell</c>, or null without
  /// one.</summary>
  internal static CellBoxes? PrincipalRow(Block block) =>
    BlockLayouts.PrincipalCell(block);

  private static PlacedCell? PlacedFor(Block block, out int angle) {
    angle =
      (
        (
          block is IFillerHost host
            ? host.StructureAngle
            : ExOrientation.AngleFromSide(
              block.Variant?["side"] ?? block.Variant?["orientation"]
            )
        ) % 360
        + 360
      ) % 360;
    PrincipalTable table = PrincipalOf(block);
    if (table.Row == null)
      return null;
    return table.Turned.GetOrAdd(
      angle,
      static (_, a) => new PlacedCell(a.Row.Turned(a.angle), a.KeepEmpty),
      (table.Row, angle, table.KeepEmpty)
    );
  }

  /// <summary>
  /// The collision boxes of <paramref name="block"/>'s own cell at <paramref name="pos"/>, from its
  /// <c>principalCell</c> and the control states there.
  /// </summary>
  /// <remarks>
  /// The cell is turned by <see cref="IFillerHost.StructureAngle"/> (else its <c>side</c> or <c>orientation</c>).
  /// An <see cref="ICellCollision"/> entity at <paramref name="pos"/> that answers non-null replaces those boxes.
  /// For a principal that is no mega-block or node.
  /// </remarks>
  /// <returns>Null when the block has no <c>principalCell</c>; the caller then answers as its base does.</returns>
  public static Cuboidf[]? Collision(
    Block block,
    IBlockAccessor accessor,
    BlockPos pos
  ) {
    try {
      PlacedCell? cell = PlacedFor(block, out int angle);
      if (cell == null)
        return null;
      return EntityCollision(accessor, pos, new Vec3i(0, 0, 0), angle)
        ?? cell.At(accessor, pos).Collision;
    } catch (System.Exception error) {
      Failed(error, block, pos);
      return null;
    }
  }

  /// <summary>The particle collision boxes of <paramref name="block"/>'s own cell: its
  /// <c>principalCell</c>'s <see cref="CellBoxes.ParticleCollision"/> turned to the placed orientation, else
  /// <see cref="Collision"/>.</summary>
  /// <returns>Null when the block has no <c>principalCell</c>.</returns>
  public static Cuboidf[]? ParticleCollision(
    Block block,
    IBlockAccessor accessor,
    BlockPos pos
  ) {
    try {
      PlacedCell? cell = PlacedFor(block, out _);
      if (cell?.BoxesAt(accessor, pos).ParticleCollision is { } particles)
        return particles;
    } catch (System.Exception error) {
      Failed(error, block, pos);
    }
    return Collision(block, accessor, pos);
  }

#if GAME_GE_1_22
  /// <summary>The selection boxes of <paramref name="block"/>'s own cell, as <see cref="Collision"/>
  /// composes the collision, then the tracked controls' boxes at the entity's <see cref="IControlPose"/>,
  /// clipped to the cell. Available on 1.22 only.</summary>
  /// <returns>Null when the block has no <c>principalCell</c>.</returns>
  public static Cuboidf[]? Selection(
    Block block,
    IBlockAccessor accessor,
    BlockPos pos
  )
  {
    try
    {
      PlacedCell? cell = PlacedFor(block, out int angle);
      if (cell == null)
        return null;
      return WithTracked(
        cell.At(accessor, pos).Selection,
        block,
        accessor.GetBlockEntity(pos),
        new Vec3i(0, 0, 0),
        angle,
        true
      );
    }
    catch (System.Exception error)
    {
      Failed(error, block, pos);
      return null;
    }
  }
#endif

  #endregion
}
