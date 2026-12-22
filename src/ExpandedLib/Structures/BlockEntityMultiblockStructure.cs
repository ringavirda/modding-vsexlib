using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using ExpandedLib.Machines;
using ExpandedLib.Networks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace ExpandedLib.Structures;

/// <summary>
/// Base block entity for a multiblock machine. Runs a monitor tick that detects completion or
/// breakage and publishes the pattern as readiness for a hosted production process.
/// </summary>
public abstract class BlockEntityMultiblockStructure
  : BlockEntity,
    IProductionReadiness {
  protected MultiblockStructure? _structure;
  protected MultiblockStructure? _highlightedStructure;
  protected int _currentAngle = -1;
  private ExBlockState? _state;

  /// <summary>This structure's declared fields, built on first use.</summary>
  protected ExBlockState Persisted =>
    BlockEntityStateHost.GetOrCreate(this, ref _state, DeclareState);

  /// <summary>Declares the fields this structure persists. Called once, lazily. Default: nothing.</summary>
  protected virtual void DeclareState(ExBlockState state) { }

  /// <summary>The angle handed to <c>InitForUse</c> (<c>_currentAngle + initAngleOffset</c>).</summary>
  private int _structureInitAngle;
  private MultiblockFacings _facings = MultiblockFacings.None;
  private MultiblockCellRoles _roles = MultiblockCellRoles.None;
  private MultiblockConnectors _connectors = MultiblockConnectors.None;
  private MultiblockFreeTurns _freeTurns = MultiblockFreeTurns.None;

  /// <summary>The layout's connector demands as last loaded, authored in the north frame;
  /// <see cref="MultiblockConnectors.None"/> before the structure loads.</summary>
  internal MultiblockConnectors Connectors => _connectors;

  /// <summary>The angle, in degrees, the layout is turned to (<c>InitForUse</c>'s argument),
  /// loading the structure first when it is not loaded.</summary>
  internal int LayoutAngle {
    get {
      EnsureStructureLoaded();
      return _structureInitAngle;
    }
  }
  private long _completionTickId;

  /// <summary>Whether every block of the multiblock structure is currently in place.</summary>
  public bool StructureComplete { get; protected set; }

  /// <summary>Interval (ms) of the structure-completion monitor tick.</summary>
  protected internal virtual int CompletionTickMs => 3000;

  /// <summary>Whether the machine may run production this tick.</summary>
  protected virtual bool CanRunProduction => StructureComplete;

  /// <summary>This form's readiness answer, for a hosted process and anything else that asks.</summary>
  public bool IsReadyToProduce => CanRunProduction;

  public override void Initialize(ICoreAPI api) {
    base.Initialize(api);
    if (api.Side == EnumAppSide.Server) {
      // Must run before any tick reads the angle; _currentAngle starts at -1.
      UpdateStructureRotation();
      // FromTreeAttributes may have loaded the structure while Api was still null.
      MarkNoSnowCells();
      StartMonitorTick();
    }
  }

  /// <summary>Starts both the completion monitor and the production tick.</summary>
  protected void StartStructureTick() {
    StartMonitorTick();
    ProductionProcess.Start(this);
  }

  protected void StartMonitorTick() {
    if (_completionTickId == 0 && Api.Side == EnumAppSide.Server)
      _completionTickId = RegisterGameTickListener(
        OnMonitorStructureTick,
        CompletionTickMs
      );
  }

  /// <summary>Stops both ticks (used on block removal).</summary>
  protected void StopStructureTick() {
    ProductionProcess.Stop(this);
    if (_completionTickId != 0) {
      UnregisterGameTickListener(_completionTickId);
      _completionTickId = 0;
    }
  }

  private void OnMonitorStructureTick(float dt) {
    UpdateStructureRotation();
    if (_structure == null)
      return;

    bool nowComplete = IncompleteBlockCount() == 0;
    if (nowComplete == StructureComplete)
      return;

    StructureComplete = nowComplete;
    if (nowComplete) {
      OnStructureCompleted();
      ProductionProcess.Start(this);
    } else {
      OnStructureLost();
      if (ProductionReadiness.StopsProductionWhenNotReady(this))
        ProductionProcess.Stop(this);
    }
    MarkDirty(true);
  }

  /// <summary>Called when a previously complete structure becomes incomplete. Default: no-op.</summary>
  protected virtual void OnStructureLost() { }

  /// <summary>One unsatisfied footprint cell: what stands there, the wanted code, and the position.</summary>
  public readonly record struct MissingCell(
    Block Actual,
    AssetLocation Wanted,
    BlockPos At,
    string? OutwardFace
  ) {
    /// <summary>True when the wanted block stands but its <see cref="ExRightClickConstructable"/> has stages left
    /// to build; <see cref="OutwardFace"/> is then null. False by default.</summary>
    public bool Unfinished { get; init; }

    /// <summary>The side letter (<c>n</c>, <c>e</c>, <c>s</c> or <c>w</c>) the wanted block must face when the cell
    /// holds that block at another side; null otherwise.</summary>
    public string? TurnedTo { get; init; }
  }

  /// <summary>The unsatisfied cells sorted by what the player must do about them.</summary>
  internal sealed class MissingTally {
    /// <summary>Cells to gather, by wanted code; fillers and air-satisfied cells are not listed.</summary>
    public Dictionary<AssetLocation, int> ByCode { get; } = [];

    /// <summary>Connector cells whose block does not open the way the layout says.</summary>
    public List<MissingCell> Misfacing { get; } = [];

    /// <summary>Cells holding the wanted block at another side.</summary>
    public List<MissingCell> Turned { get; } = [];

    /// <summary>Cells holding the wanted block with construction stages left.</summary>
    public List<MissingCell> Unfinished { get; } = [];

    /// <summary>The number of cells the player reads in the report.</summary>
    public int Count =>
      ByCode.Values.Sum() + Misfacing.Count + Turned.Count + Unfinished.Count;
  }

  /// <summary>Whether losing the structure also unregisters the production tick. True by default.</summary>
  protected virtual bool StopsProductionOnStructureLost => true;

  /// <summary>Published readiness answer, mirroring <see cref="StopsProductionOnStructureLost"/>.</summary>
  public bool StopsProductionWhenNotReady => StopsProductionOnStructureLost;

  /// <summary>Recomputes the structure's rotation/angle from the block orientation.</summary>
  protected abstract void UpdateStructureRotation();

  /// <summary>Reloads the structure layout for <paramref name="angle"/>, marks its <see cref="CellRoles.NoSnow"/> cells on the server and clears any stale build projection.</summary>
  protected void SetStructureAngle(int angle, int initAngleOffset = 0) {
    if (_structure != null && _currentAngle == angle)
      return;

    _structure = Block.Attributes?[
      "multiblockStructure"
    ]?.AsObject<MultiblockStructure>();
    _structure?.InitForUse(angle + initAngleOffset);
    // Derived from the previous angle; dropped here so a wrench turn cannot read a stale facing.
    _codeByNumber = null;
    _cellsAccepting = null;
    _cellsWithRole = null;
    _ownedOffsets = null;
    _currentAngle = angle;
    _structureInitAngle = angle + initAngleOffset;
    _facings = MultiblockFacings.FromAttributes(Block.Attributes);
    _roles = MultiblockCellRoles.FromAttributes(Block.Attributes);
    _connectors = MultiblockConnectors.FromAttributes(Block.Attributes);
    _freeTurns = MultiblockFreeTurns.FromAttributes(Block.Attributes);
    MarkNoSnowCells();

    if (Api is ICoreClientAPI capi && _highlightedStructure != null) {
      _highlightedStructure.ClearHighlights(Api.World, capi.World.Player);
      _highlightedStructure = null;
    }
  }

  private void MarkNoSnowCells() {
    if (Api?.Side == EnumAppSide.Server && Pos != null)
      NoSnowCells.Mark(
        Pos,
        _structure == null ? _noCells : CellsWithRole(CellRoles.NoSnow)
      );
  }

  /// <summary>Converts a structure-local offset into a world position for the current rotation.</summary>
  protected virtual BlockPos GetGlobalPos(int localX, int localY, int localZ) =>
    ExOrientation.GlobalPos(Pos, localX, localY, localZ, _currentAngle);

  /// <summary>Ensures <see cref="_structure"/> and <see cref="_currentAngle"/> are populated.</summary>
  protected void EnsureStructureLoaded() {
    if (_structure == null)
      UpdateStructureRotation();
  }

  private HashSet<(int X, int Y, int Z)>? _ownedOffsets;

  /// <summary>Whether <paramref name="worldCell"/> is one of the cells this structure occupies at its placed rotation.</summary>
  public bool OwnsCell(BlockPos worldCell) {
    EnsureStructureLoaded();
    if (_structure?.TransformedOffsets is not { } offsets)
      return false;
    HashSet<(int X, int Y, int Z)> owned = _ownedOffsets ??=
    [
      .. offsets.Select(o => (o.X, o.Y, o.Z)),
    ];
    return owned.Contains(
      (worldCell.X - Pos.X, worldCell.Y - Pos.Y, worldCell.Z - Pos.Z)
    );
  }

  private static readonly BlockPos[] _noCells = [];

  private Dictionary<AssetLocation, BlockPos[]>? _cellsAccepting;

  /// <summary>The world cells of this footprint whose layout slot would accept <paramref name="blockCode"/> at the placed facing.</summary>
  /// <param name="blockCode">Concrete code of the block that would be placed, never a wildcard.</param>
  public IReadOnlyList<BlockPos> CellsAccepting(AssetLocation blockCode) {
    EnsureStructureLoaded();
    if (_structure?.TransformedOffsets is not { } offsets)
      return _noCells;

    _cellsAccepting ??= [];
    if (_cellsAccepting.TryGetValue(blockCode, out BlockPos[]? cached))
      return cached;

    var cells = new List<BlockPos>();
    foreach (BlockOffsetAndNumber offset in offsets)
      if (
        WantedCodeAt(offset) is AssetLocation wanted
        && WildcardUtil.Match(wanted, blockCode)
      )
        cells.Add(Pos.AddCopy(offset.X, offset.Y, offset.Z));

    BlockPos[] result = [.. cells];
    _cellsAccepting[blockCode] = result;
    return result;
  }

  private Dictionary<CellRole, BlockPos[]>? _cellsWithRole;

  /// <summary>The world cells this structure's layout marks with <paramref name="role"/>, rotation-correct for the placed facing.</summary>
  public IReadOnlyList<BlockPos> CellsWithRole(CellRole role) {
    EnsureStructureLoaded();
    if (_structure?.TransformedOffsets is not { } transformed)
      return _noCells;
    List<BlockOffsetAndNumber> authored = _structure.Offsets;

    _cellsWithRole ??= [];
    if (_cellsWithRole.TryGetValue(role, out BlockPos[]? cached))
      return cached;

    IReadOnlySet<(int X, int Y, int Z)> wanted = _roles.CellsOf(role);
    var cells = new List<BlockPos>();
    // Bounded on both lists: a hand-edited structure may have them mismatched in length.
    for (int i = 0; i < authored.Count && i < transformed.Count; i++)
      if (wanted.Contains((authored[i].X, authored[i].Y, authored[i].Z)))
        cells.Add(
          Pos.AddCopy(transformed[i].X, transformed[i].Y, transformed[i].Z)
        );

    BlockPos[] result = [.. cells];
    _cellsWithRole[role] = result;
    return result;
  }

  /// <summary>The outward faces this layout demands a network connector on at <paramref name="worldCell"/>.</summary>
  public IReadOnlyList<BlockFacing> ConnectorFacesAt(BlockPos worldCell) {
    EnsureStructureLoaded();
    if (_connectors.IsEmpty || _structure?.TransformedOffsets is not { } turned)
      return _noFaces;

    List<BlockOffsetAndNumber> authored = _structure.Offsets;
    for (int i = 0; i < turned.Count && i < authored.Count; i++) {
      if (
        Pos.X + turned[i].X != worldCell.X
        || Pos.InternalY + turned[i].Y != worldCell.Y
        || Pos.Z + turned[i].Z != worldCell.Z
      )
        continue;

      return
      [
        .. _connectors
          .OutwardFacesAt((authored[i].X, authored[i].Y, authored[i].Z))
          .Select(ExOrientation.FacingFromSide)
          .Where(f => f != null)
          .Select(f => ExOrientation.RotateFacing(f!, _structureInitAngle)),
      ];
    }
    return _noFaces;
  }

  private static readonly BlockFacing[] _noFaces = [];

  /// <summary>The authored (north-frame) offsets this layout marks with <paramref name="role"/>.</summary>
  public IReadOnlySet<(int X, int Y, int Z)> LocalCellsWithRole(CellRole role) {
    EnsureStructureLoaded();
    return _roles.CellsOf(role);
  }

  /// <summary>Scans a box around <paramref name="componentPos"/> for a <typeparamref name="T"/> anchor whose structure <see cref="OwnsCell">owns</see> that cell.</summary>
  /// <param name="horizontal">Box reach out from the component on each horizontal axis, in cells.</param>
  /// <param name="below">Box reach below the component, in cells.</param>
  /// <param name="above">Box reach above the component, in cells.</param>
  public static T? FindAnchorOwning<T>(
    IWorldAccessor world,
    BlockPos componentPos,
    int horizontal,
    int below,
    int above
  )
    where T : BlockEntityMultiblockStructure {
    for (int dy = -below; dy <= above; dy++)
      for (int dx = -horizontal; dx <= horizontal; dx++)
        for (int dz = -horizontal; dz <= horizontal; dz++) {
          BlockPos at = new(
            componentPos.X + dx,
            componentPos.Y + dy,
            componentPos.Z + dz,
            componentPos.dimension
          );
          if (
            world.BlockAccessor.GetBlockEntity(at) is T anchor
            && anchor.OwnsCell(componentPos)
          )
            return anchor;
        }
    return null;
  }

  /// <summary>Re-checks completeness, fires the completed/lost callbacks, and shows or clears the build outline.</summary>
  public virtual void Interact(IPlayer byPlayer) {
    UpdateStructureRotation();
    if (_structure == null)
      return;

    MissingTally tally = TallyMissing(out int incomplete);
    // The reported count is the list the player reads; fillers and air-satisfied cells are in `incomplete` only.
    int missingCount = tally.Count;
    bool wasComplete = StructureComplete;
    StructureComplete = incomplete == 0;

    if (Api.Side == EnumAppSide.Server) {
      if (StructureComplete && !wasComplete) {
        OnStructureCompleted();
        StartStructureTick();
        MarkDirty(true);
      } else if (!StructureComplete && wasComplete) {
        OnStructureLost();
        if (ProductionReadiness.StopsProductionWhenNotReady(this))
          ProductionProcess.Stop(this);
        MarkDirty(true);
      }
    }

    if (Api is ICoreClientAPI clientApi) {
      if (incomplete > 0) {
        ShowMissingBlocksReport(clientApi, tally);
        _highlightedStructure = _structure;
        clientApi.TriggerIngameError(
          this,
          "incomplete",
          GetIncompleteMessage(missingCount)
        );
        HighlightIncompleteSafe(byPlayer);
      } else {
        ExNotice.Show(clientApi, "complete", GetCompleteMessage());
        _highlightedStructure?.ClearHighlights(Api.World, byPlayer);
        _highlightedStructure = null;
      }
    }
  }

  /// <summary>Sorts every unsatisfied cell: a connector turned out of its mark, a wanted block at another side, a
  /// block with stages left, else a block to gather.</summary>
  /// <param name="incomplete">The count <see cref="IncompleteBlockCount"/> returns, fillers and air-satisfied cells
  /// included.</param>
  internal MissingTally TallyMissing(out int incomplete) {
    var tally = new MissingTally();
    incomplete = IncompleteBlockCount(cell => {
      if (cell.Unfinished) {
        tally.Unfinished.Add(cell);
        return;
      }
      if (cell.OutwardFace != null) {
        tally.Misfacing.Add(cell);
        return;
      }
      if (cell.TurnedTo != null) {
        tally.Turned.Add(cell);
        return;
      }
      // Air-satisfied or filler slots are not player-gathered.
      if (IsAutoFilled(cell))
        return;
      tally.ByCode.TryGetValue(cell.Wanted, out int count);
      tally.ByCode[cell.Wanted] = count + 1;
    });
    return tally;
  }

  /// <summary>Number of structure cells not yet satisfied: a wrong or missing block, a misfaced connector, or a
  /// right block whose <see cref="ExRightClickConstructable"/> is not complete (reported once, with
  /// <see cref="MissingCell.Unfinished"/> set; the anchor's own cell included).</summary>
  /// <param name="onMissing">Called per unsatisfied cell, with the wanted code already rotated.</param>
  /// <returns>The count of unsatisfied cells, or 0 when the structure is not loaded.</returns>
  protected internal int IncompleteBlockCount(
    Action<MissingCell>? onMissing = null
  ) {
    if (_structure?.TransformedOffsets is not { } transformed)
      return 0;

    List<BlockOffsetAndNumber> authored = _structure.Offsets;
    int missing = 0;
    Dictionary<int, BlockPos> turnedAt = FreeTurnsHeld(
      authored,
      out HashSet<int> grouped
    );

    // Indexed: the connector demand is authored in the north frame at the same index InitForUse rotated it from.
    for (int i = 0; i < transformed.Count; i++) {
      BlockOffsetAndNumber offset = transformed[i];
      if (WantedCodeAt(offset) is not AssetLocation wanted)
        continue;

      if (grouped.Contains(i)) {
        if (
          turnedAt.TryGetValue(i, out BlockPos? held)
          && UnfinishedPart(held) != null
        ) {
          missing++;
          onMissing?.Invoke(
            new MissingCell(
              Api.World.BlockAccessor.GetBlockRaw(held.X, held.Y, held.Z),
              wanted,
              held,
              null
            ) {
              Unfinished = true,
            }
          );
        }
        continue;
      }

      var at = new BlockPos(
        Pos.X + offset.X,
        Pos.InternalY + offset.Y,
        Pos.Z + offset.Z,
        Pos.dimension
      );
      Block actual = Api.World.BlockAccessor.GetBlockRaw(at.X, at.Y, at.Z);

      if (!WildcardUtil.Match(wanted, actual.Code)) {
        missing++;
        onMissing?.Invoke(
          new MissingCell(actual, wanted, at, null) {
            TurnedTo = TurnedSide(authored, i, actual),
          }
        );
        continue;
      }

      if (
        i < authored.Count
        && UnopenedFace(authored[i], at, actual) is string face
      ) {
        missing++;
        onMissing?.Invoke(new MissingCell(actual, wanted, at, face));
        continue;
      }

      if (UnfinishedPart(at) != null || UnfinishedReason(at) != null) {
        missing++;
        onMissing?.Invoke(
          new MissingCell(actual, wanted, at, null) { Unfinished = true }
        );
      }
    }
    return missing;
  }

  /// <summary>The side letter the wanted block of authored cell <paramref name="i"/> must face when
  /// <paramref name="actual"/> is that block at another side, else null.</summary>
  private string? TurnedSide(
    List<BlockOffsetAndNumber> authored,
    int i,
    Block actual
  ) {
    if (
      i >= authored.Count
      || actual.Id == 0
      || _codeByNumber == null
      || !_codeByNumber.TryGetValue(authored[i].W, out AssetLocation? code)
      || !_facings.IsTurned(code, _structureInitAngle, actual.Code)
    )
      return null;
    return _facings.SideOf(code, _structureInitAngle);
  }

  /// <summary>Resolves each free-turn part: the world cell holding it at one of its four turns, keyed by the
  /// index of its authored cell, and every index of the four cells it may stand on.</summary>
  /// <param name="grouped">Indices the check skips: a part found at a turn clears all four of its cells, and
  /// one not found clears none, so its authored cell reads missing.</param>
  private Dictionary<int, BlockPos> FreeTurnsHeld(
    List<BlockOffsetAndNumber> authored,
    out HashSet<int> grouped
  ) {
    var held = new Dictionary<int, BlockPos>();
    grouped = [];
    if (_freeTurns.IsEmpty)
      return held;

    _codeByNumber ??= BuildCodeByNumber(_structure!);
    var indexOf = new Dictionary<(int, int, int), int>();
    for (int i = 0; i < authored.Count; i++)
      indexOf[(authored[i].X, authored[i].Y, authored[i].Z)] = i;

    foreach (MultiblockFreeTurns.Turn turn in _freeTurns.Turns) {
      (int x, int y, int z) = turn.Cell;
      if (
        !indexOf.TryGetValue(turn.Cell, out int principal)
        || !_codeByNumber.TryGetValue(authored[principal].W, out var code)
      )
        continue;

      var group = new List<int>(4);
      for (int quarter = 0; quarter < 4; quarter++) {
        Vec3i around = ExOrientation.RotateOffset(
          x - turn.About.X,
          0,
          z - turn.About.Z,
          quarter * 90
        );
        (int, int, int) cell = (
          turn.About.X + around.X,
          y,
          turn.About.Z + around.Z
        );
        if (indexOf.TryGetValue(cell, out int index))
          group.Add(index);

        Vec3i placed = ExOrientation.RotateOffset(
          cell.Item1,
          y,
          cell.Item3,
          _structureInitAngle
        );
        var at = new BlockPos(
          Pos.X + placed.X,
          Pos.InternalY + placed.Y,
          Pos.Z + placed.Z,
          Pos.dimension
        );
        AssetLocation turned = _facings.Rotate(
          code,
          _structureInitAngle + quarter * 90
        );
        if (
          !held.ContainsKey(principal)
          && WildcardUtil.Match(
            turned,
            Api.World.BlockAccessor.GetBlockRaw(at.X, at.Y, at.Z).Code
          )
        )
          held[principal] = at;
      }

      if (held.ContainsKey(principal))
        grouped.UnionWith(group);
    }
    return held;
  }

  /// <summary>The construction behaviour at <paramref name="at"/> when it has stages left to build, else null.</summary>
  private ExRightClickConstructable? UnfinishedPart(BlockPos at) =>
    Api
      .World.BlockAccessor.GetBlockEntity(at)
      ?.GetBehavior<ExRightClickConstructable>()
      is { IsComplete: false } part
      ? part
      : null;

  /// <summary>A line naming why the part standing at <paramref name="at"/> is unfinished although every one of its
  /// construction stages is built; the cell then counts as unsatisfied, with <see cref="MissingCell.Unfinished"/> set.
  /// Default: null, for a part with nothing left to do.</summary>
  /// <param name="at">A cell of the structure whose wanted block stands there.</param>
  /// <returns>The player-facing reason, or null when the part is finished.</returns>
  protected virtual string? UnfinishedReason(BlockPos at) => null;

  /// <summary>The first outward face a connector cell demands that its occupant does not answer, or null.</summary>
  private string? UnopenedFace(
    BlockOffsetAndNumber authored,
    BlockPos at,
    Block actual
  ) {
    if (_connectors.IsEmpty)
      return null;

    foreach (
      string letter in _connectors.OutwardFacesAt(
        (authored.X, authored.Y, authored.Z)
      )
    ) {
      if (ExOrientation.FacingFromSide(letter) is not BlockFacing authoredFace)
        continue;

      BlockFacing face = ExOrientation.RotateFacing(
        authoredFace,
        _structureInitAngle
      );
      if (
        actual is INetworkMember member
        && member.HasConnectorAt(Api.World.BlockAccessor, at, face)
      )
        continue;

      return ExOrientation.TokenOf(face, asLetter: true);
    }
    return null;
  }

  /// <summary>The rotation-resolved code a transformed offset requires, or null.</summary>
  private AssetLocation? WantedCodeAt(BlockOffsetAndNumber offset) {
    if (_structure == null)
      return null;

    _codeByNumber ??= BuildCodeByNumber(_structure);
    return _codeByNumber.TryGetValue(offset.W, out AssetLocation? wanted)
      ? _facings.Rotate(wanted, _structureInitAngle)
      : null;
  }

  private Dictionary<int, AssetLocation>? _codeByNumber;

  private static Dictionary<int, AssetLocation> BuildCodeByNumber(
    MultiblockStructure structure
  ) {
    var map = new Dictionary<int, AssetLocation>();
    foreach (var kv in structure.BlockNumbers)
      map[kv.Value] = kv.Key;
    return map;
  }

  /// <summary>Tints every cell <see cref="IncompleteOutline"/> names for <paramref name="player"/>.</summary>
  private void HighlightIncompleteSafe(IPlayer player) =>
    HighlightOutline(Api.World, player, IncompleteOutline());

  /// <summary>Draws <paramref name="outline"/> for <paramref name="player"/> into
  /// <see cref="MultiblockStructure.HighlightSlotId"/>, a part's principal cell at the stronger alpha; an empty
  /// outline clears the slot, and either resets <see cref="BlockBehaviorMultiblockStructure.ShownPart"/>.
  /// Client side only.</summary>
  /// <param name="outline">World positions, ARGB tints and whether the cell is a part's principal.</param>
  internal static void HighlightOutline(
    IWorldAccessor world,
    IPlayer player,
    List<(BlockPos At, int Color, bool Principal)> outline
  ) {
    BlockBehaviorMultiblockStructure.ShownPart = null;
    world.HighlightBlocks(
      player,
      MultiblockStructure.HighlightSlotId,
      [.. outline.Select(c => c.At)],
      [
        .. outline.Select(c =>
          c.Principal ? ProjectionColors.Marked(c.Color) : c.Color
        ),
      ]
    );
  }

  /// <summary>The build outline: every cell <see cref="IncompleteBlockCount"/> names with its tint, a missing
  /// megablock part drawn as its whole footprint with the principal cell flagged.</summary>
  /// <returns>World positions, ARGB tints and whether the cell is a part's principal; empty when the structure
  /// is complete or not loaded.</returns>
  internal List<(BlockPos At, int Color, bool Principal)> IncompleteOutline() {
    var missing = new List<MissingCell>();
    IncompleteBlockCount(missing.Add);

    var parts = new List<(BlockPos At, int Color, bool Principal)>();
    var singles = new List<(BlockPos At, int Color, bool Principal)>();
    foreach (MissingCell cell in missing) {
      int color = cell.Unfinished ? ProjectionColors.Open : OutlineColor(cell);
      if (PartHostOf(cell) is not { } host) {
        singles.Add((cell.At, color, false));
        continue;
      }
      int angle =
        cell.Unfinished && host is BlockFilledMegastructure standing
          ? standing.StructureAngle
          : _structureInitAngle;
      parts.AddRange(StructureFillers.PartOutline(host, cell.At, angle, color));
    }

    var outline = new List<(BlockPos At, int Color, bool Principal)>(parts);
    foreach (var single in singles)
      if (!parts.Any(p => p.At.Equals(single.At)))
        outline.Add(single);
    return outline;
  }

  /// <summary>The megablock part a missing cell stands for, or null when the cell is no part: the standing block
  /// of an unfinished cell, else the block the layout wants there, when it is a
  /// <see cref="BlockFilledMegastructure"/> with filler cells.</summary>
  private IFillerHost? PartHostOf(MissingCell cell) {
    if (cell.OutwardFace != null)
      return null;

    Block? block = cell.Unfinished ? cell.Actual : null;
    if (block == null) {
      Block[] matches = Api.World.SearchBlocks(cell.Wanted);
      if (matches.Length == 0)
        return null;
      block = matches[0];
    }
    return
      block is BlockFilledMegastructure host
      && StructureFillers.ReadOffsets(host.FillerOffsets).Count > 0
      ? host
      : null;
  }

  private int OutlineColor(MissingCell cell) {
    if (cell.Actual.Id != 0)
      return ProjectionColors.Refused;

    Block[] matches = Api.World.SearchBlocks(cell.Wanted);
    if (matches.Length == 0)
      return ProjectionColors.Unknown;

    return ProjectionColors.Of(matches[0].GetColor(Api as ICoreClientAPI, Pos));
  }

  private static readonly AssetLocation AirCode = new("game:air");

  /// <summary>True when a slot is satisfied without the player gathering a block: a filler cell, or an air cell
  /// that holds air. A solid block in an air cell is not.</summary>
  internal static bool IsAutoFilled(MissingCell cell) =>
    WildcardUtil.Match(cell.Wanted, StructureFillers.FillerCode)
    || (WildcardUtil.Match(cell.Wanted, AirCode) && cell.Actual.Id == 0);

  /// <summary>Shows the player a chat breakdown of every block still missing and how many of each.</summary>
  private void ShowMissingBlocksReport(
    ICoreClientAPI clientApi,
    MissingTally tally
  ) {
    Dictionary<AssetLocation, int> missingByCode = tally.ByCode;
    IReadOnlyList<MissingCell> misfacing = tally.Misfacing;
    IReadOnlyList<MissingCell> unfinished = tally.Unfinished;
    if (tally.Count == 0)
      return;

    // Strings come from exlib's own domain via the generated ExlibLang accessors.
    var sb = new StringBuilder();
    sb.Append(
      Lang.Get(
        missingByCode.Count > 0 || unfinished.Count > 0
          ? ExlibLang.StructureMissingHeader
        : tally.Turned.Count > 0 ? ExlibLang.StructureTurnedHeader
        : ExlibLang.StructureMisfacingHeader
      )
    );

    foreach (
      var entry in missingByCode
        .OrderByDescending(e => e.Value)
        .ThenBy(e => ResolveBlockName(e.Key))
    ) {
      sb.Append('\n');
      sb.Append(
        Lang.Get(
          ExlibLang.StructureMissingLine,
          entry.Value,
          ResolveBlockName(entry.Key)
        )
      );
    }

    // One line per unfinished part, naming its stage.
    foreach (MissingCell cell in unfinished) {
      if (UnfinishedPart(cell.At) is { } part) {
        sb.Append('\n');
        sb.Append(
          Lang.Get(
            ExlibLang.StructureMissingStage,
            new ItemStack(cell.Actual).GetName(),
            part.CurrentCompletedStage,
            part.StageCount
          )
        );
      } else if (UnfinishedReason(cell.At) is { } reason) {
        sb.Append('\n');
        sb.Append(reason);
      }
    }

    // One line per misfaced cell, naming the position.
    foreach (MissingCell cell in misfacing) {
      sb.Append('\n');
      sb.Append(
        Lang.Get(
          ExlibLang.StructureMisfacingLine,
          ResolveBlockName(cell.Wanted),
          $"{cell.At.X}, {cell.At.Y}, {cell.At.Z}",
          FaceName(cell.OutwardFace)
        )
      );
    }

    // One line per turned cell, naming the side it must face.
    foreach (MissingCell cell in tally.Turned) {
      sb.Append('\n');
      sb.Append(
        Lang.Get(
          ExlibLang.StructureTurnedLine,
          ResolveBlockName(cell.Wanted),
          $"{cell.At.X}, {cell.At.Y}, {cell.At.Z}",
          FaceName(cell.TurnedTo)
        )
      );
    }

    clientApi.ShowChatMessage(sb.ToString());
  }

  /// <summary>The player-facing name of an outward face letter.</summary>
  private static string FaceName(string? letter) =>
    Lang.Get(
      letter switch {
        "n" => ExlibLang.FacingN,
        "e" => ExlibLang.FacingE,
        "s" => ExlibLang.FacingS,
        "w" => ExlibLang.FacingW,
        "u" => ExlibLang.FacingU,
        _ => ExlibLang.FacingD,
      }
    );

  // A pattern code is named by its legend's lang key in this block's domain when one exists, else by
  // the first block it matches, else "unknown".
  private string ResolveBlockName(AssetLocation wantBlockCode) {
    if (Api.World.GetBlock(wantBlockCode) is { } exact)
      return new ItemStack(exact).GetName();
    string key = LegendLangKey(Block.Code.Domain, wantBlockCode);
    if (Lang.HasTranslation(key))
      return Lang.Get(key);
    return LegendBlock(Api.World, wantBlockCode) is { } block
      ? new ItemStack(block).GetName()
      : Lang.GetWithFallback(key, "unknown");
  }

  /// <summary>The block a legend code is named after: the block of that exact code, else the first
  /// registered block other than air that a regex code's earliest matching alternative, or a glob
  /// code, matches, under the code's domain (<c>*</c> is any); null when none does.</summary>
  internal static Block? LegendBlock(IWorldAccessor world, AssetLocation wanted) {
    if (world.GetBlock(wanted) is { } exact)
      return exact;

    IEnumerable<string> paths = wanted.Path.StartsWith('@')
      ? ExWildcards.Alternatives(wanted.Path[1..]).Select(p => "@" + p)
      : [wanted.Path];
    foreach (string path in paths) {
      var needle = new AssetLocation(wanted.Domain, path);
      foreach (Block block in world.Blocks)
        if (
          block is { Id: > 0, Code: not null, IsMissing: false }
          && WildcardUtil.Match(needle, block.Code)
        )
          return block;
    }
    return null;
  }

  /// <summary>The lang key naming a legend code that matches no block:
  /// <c>{domain}:structure-legend-{code path, each run outside a-z and 0-9 read as -}</c>.</summary>
  internal static string LegendLangKey(string domain, AssetLocation wanted) =>
    $"{domain}:structure-legend-"
    + Regex.Replace(wanted.Path, "[^a-z0-9]+", "-").Trim('-');

  /// <summary>Called when the structure transitions to complete. Default: no-op.</summary>
  protected virtual void OnStructureCompleted() { }

  /// <summary>Returns the ingame-error message shown when the structure is missing <paramref name="missingCount"/> blocks.</summary>
  protected abstract string GetIncompleteMessage(int missingCount);

  /// <summary>Returns the ingame-error message shown when the structure is complete.</summary>
  protected abstract string GetCompleteMessage();

  public override void OnBlockRemoved() {
    base.OnBlockRemoved();
    StopStructureTick();
    if (Api?.Side == EnumAppSide.Server)
      NoSnowCells.Unmark(Pos);
    if (Api is ICoreClientAPI capi)
      _highlightedStructure?.ClearHighlights(Api.World, capi.World.Player);
  }

  /// <summary>Chunk unload: stops this instance's listeners and clears its client-side build outline.
  /// Its <see cref="NoSnowCells"/> marks stay until the structure is removed.</summary>
  public override void OnBlockUnloaded() {
    base.OnBlockUnloaded();
    StopStructureTick();
    if (Api is ICoreClientAPI capi)
      _highlightedStructure?.ClearHighlights(Api.World, capi.World.Player);
  }

  public override void ToTreeAttributes(ITreeAttribute tree) {
    base.ToTreeAttributes(tree);
    tree.SetBool("structureComplete", StructureComplete);
    Persisted.ToTree(tree);
  }

  public override void FromTreeAttributes(
    ITreeAttribute tree,
    IWorldAccessor worldForResolving
  ) {
    base.FromTreeAttributes(tree, worldForResolving);
    bool wasComplete = StructureComplete;
    StructureComplete = tree.GetBool("structureComplete");
    Persisted.FromTree(tree, worldForResolving);

    // Auto-hides the build projection once the structure completes.
    if (
      !wasComplete
      && StructureComplete
      && Api is ICoreClientAPI capi
      && _highlightedStructure != null
    ) {
      _highlightedStructure.ClearHighlights(Api.World, capi.World.Player);
      _highlightedStructure = null;
    }
  }

  public override void OnStoreCollectibleMappings(
    Dictionary<int, AssetLocation> blockIdMapping,
    Dictionary<int, AssetLocation> itemIdMapping
  ) {
    base.OnStoreCollectibleMappings(blockIdMapping, itemIdMapping);
    Persisted.StoreCollectibleMappings(
      Api.World,
      blockIdMapping,
      itemIdMapping
    );
  }

  public override void OnLoadCollectibleMappings(
    IWorldAccessor worldForResolve,
    Dictionary<int, AssetLocation> oldBlockIdMapping,
    Dictionary<int, AssetLocation> oldItemIdMapping,
    int schematicSeed,
    bool resolveImports
  ) {
    base.OnLoadCollectibleMappings(
      worldForResolve,
      oldBlockIdMapping,
      oldItemIdMapping,
      schematicSeed,
      resolveImports
    );
    Persisted.LoadCollectibleMappings(
      worldForResolve,
      oldBlockIdMapping,
      oldItemIdMapping
    );
  }

  /// <summary>One layout cell at the placed facing.</summary>
  /// <param name="Local">The authored offset, north frame.</param>
  /// <param name="At">The world cell the completion check reads for it.</param>
  /// <param name="Wanted">The code the cell wants there, oriented parts turned.</param>
  internal readonly record struct LayoutCell(
    (int X, int Y, int Z) Local,
    BlockPos At,
    AssetLocation Wanted
  );

  /// <summary>Every layout cell whose block number the layout names, in authored order, loading
  /// the structure first; empty without a layout.</summary>
  internal IReadOnlyList<LayoutCell> LayoutCells {
    get {
      EnsureStructureLoaded();
      if (_structure?.TransformedOffsets is not { } turned)
        return [];
      List<BlockOffsetAndNumber> authored = _structure.Offsets;
      var cells = new List<LayoutCell>();
      for (int i = 0; i < turned.Count && i < authored.Count; i++)
        if (WantedCodeAt(turned[i]) is AssetLocation wanted)
          cells.Add(
            new LayoutCell(
              (authored[i].X, authored[i].Y, authored[i].Z),
              Pos.AddCopy(turned[i].X, turned[i].Y, turned[i].Z),
              wanted
            )
          );
      return cells;
    }
  }

  /// <summary>The world cell this structure reads a peripheral at the authored offset from
  /// (<see cref="GetGlobalPos"/>), loading the structure first.</summary>
  internal BlockPos PeripheralCell(int localX, int localY, int localZ) {
    EnsureStructureLoaded();
    return GetGlobalPos(localX, localY, localZ);
  }

  /// <summary>Runs one monitor tick, as the registered listener would.</summary>
  internal void DriveMonitorTick() => OnMonitorStructureTick(0f);

  /// <summary>Recomputes this structure's rotation, optionally after setting the orientation variant.</summary>
  internal void ApplyStructureRotation(string? orientationOrSide = null) {
    if (orientationOrSide != null && Block != null) {
      if (Block.Variant.ContainsKey("side"))
        Block.Variant["side"] = orientationOrSide;
      else if (Block.Variant.ContainsKey("orientation"))
        Block.Variant["orientation"] = orientationOrSide;
    }
    UpdateStructureRotation();
  }
}
