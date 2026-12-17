using System.Collections.Generic;
using System.Text;
using ExpandedLib.Registries;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>
/// Block entity for an invisible structure-filler block: carries the link to its principal block
/// and reroutes the HUD readout to it.
/// </summary>
[BlockEntityRegister]
public class BlockEntityStructureFiller : BlockEntity {
  /// <summary>The controller block this filler cell belongs to, or null if orphaned.</summary>
  public BlockPos? Principal { get; set; }

  /// <summary>Whether other blocks may attach to this cell. Defaults to false.</summary>
  public bool AllowAttach { get; set; }

  /// <summary>Face letters from "neswud", in the world frame, naming the faces other blocks may attach to,
  /// or null to let <see cref="AllowAttach"/> decide all six. Empty means no face attaches.</summary>
  public string? AttachFaces { get; set; }

  /// <summary>Whether a block may attach to this cell on <paramref name="face"/>: the <see cref="AttachFaces"/>
  /// letter when set, else <see cref="AllowAttach"/>.</summary>
  /// <param name="face">The cell's own face the block would attach to.</param>
  public bool AttachesAt(BlockFacing face) =>
    AttachFaces?.Contains(face.Code[0]) ?? AllowAttach;

  /// <summary>Per-cell collision boxes saved at placement, already rotated into the placed orientation, or
  /// null for a plain full cube. Read only when the principal's definition has no row for this cell or the
  /// principal is gone; otherwise the row answers.</summary>
  public Cuboidf[]? CollisionBoxes { get; set; }

  /// <summary>Single-char face code of the network port this cell exposes, or null for a plain filler.</summary>
  public string? PortFace { get; set; }

  /// <summary>Network type of the exposed port (e.g. "pipe"), or null when this cell has no port.</summary>
  public string? PortNetworkType { get; set; }

  /// <summary>Behaviours this cell hosts on the principal's behalf, or null for a plain filler.</summary>
  public FillerBehavior[]? HostedBehaviors { get; set; }

  /// <summary>The behaviour instances created from <see cref="HostedBehaviors"/>.</summary>
  private readonly List<BlockEntityBehavior> _hosted = [];

  // The declaration set _hosted was built from; guards against rebuilding on an unchanged declaration.
  private FillerBehavior[]? _appliedSpecs;

  // The most recent sync tree on the client, the load tree on the server until the hosted behaviours read it.
  private ITreeAttribute? _savedTree;

  // The principal's position less the cell's own, under this key and the axis.
  private const string OffsetKey = "o";

  private static JsonObject EmptyProps => new(new JObject());

  public override void Initialize(ICoreAPI api) {
    base.Initialize(api);
    ApplyHostedBehaviors();
    if (Principal != null)
      FreeCellReach.Track(api.World.BlockAccessor, Principal);
  }

  /// <summary>
  /// Finds a block entity of type <typeparamref name="T"/> at <paramref name="pos"/>, looking through a
  /// filler to its principal. Reads only.
  /// </summary>
  /// <typeparam name="T">The block entity type wanted.</typeparam>
  /// <param name="world">The world whose block accessor is read.</param>
  /// <param name="pos">The cell to look at.</param>
  /// <returns>
  /// The <typeparamref name="T"/> at <paramref name="pos"/>; else, when <paramref name="pos"/> holds a
  /// filler, its principal's entity as <typeparamref name="T"/>; else null (including a filler with no
  /// principal or whose principal is another type).
  /// </returns>
  public static T? PrincipalEntityAt<T>(IWorldAccessor world, BlockPos pos)
    where T : BlockEntity {
    BlockEntity? entity = world.BlockAccessor.GetBlockEntity(pos);
    if (entity is T direct)
      return direct;
    return entity is BlockEntityStructureFiller { Principal: { } principal }
      ? world.BlockAccessor.GetBlockEntity(principal) as T
      : null;
  }

  /// <summary>Stores the cell's hosted-behaviour declarations and recreates them. Null clears any existing ones.</summary>
  public void SetHostedBehaviors(FillerBehavior[]? behaviors) {
    HostedBehaviors = behaviors is { Length: > 0 } ? behaviors : null;
    ApplyHostedBehaviors();
    MarkDirty(true);
  }

  /// <summary>Instantiates each declared behaviour by its registered class code and adds it to this BE.</summary>
  private void ApplyHostedBehaviors() {
    if (Api == null || ReferenceEquals(HostedBehaviors, _appliedSpecs))
      return;
    _appliedSpecs = HostedBehaviors;

    foreach (BlockEntityBehavior previous in _hosted) {
      // Told as a removal, not just dropped from the list, so a network membership deregisters its graph node.
      previous.OnBlockRemoved();
      Behaviors.Remove(previous);
    }
    _hosted.Clear();

    if (HostedBehaviors == null)
      return;

    foreach (FillerBehavior spec in HostedBehaviors) {
      BlockEntityBehavior? beh = Api.ClassRegistry.CreateBlockEntityBehavior(
        this,
        spec.Code
      );
      if (beh == null) {
        Api.Logger.Warning(
          "[exlib] StructureFiller at {0}: unknown hosted behaviour class '{1}'.",
          Pos,
          spec.Code
        );
        continue;
      }
      // Must run before Initialize.
      (beh as IFillerHostedBehavior)?.ConfigureFromFiller(
        Principal,
        spec.ConnectorFace,
        spec.Properties
      );
      Behaviors.Add(beh);
      _hosted.Add(beh);
      beh.Initialize(Api, spec.Properties ?? EmptyProps);
      // Replays the loaded tree since the behaviour was created too late for FromTreeAttributes.
      if (_savedTree != null)
        beh.FromTreeAttributes(_savedTree, Api.World);
    }
    // The server reads its tree once, at load; a declaration made later starts empty.
    if (Api.Side == EnumAppSide.Server)
      _savedTree = null;
  }

  public override void ToTreeAttributes(ITreeAttribute tree) {
    base.ToTreeAttributes(tree);
    // (-1, -1, -1) is the "no principal" sentinel.
    tree.SetInt("cx", Principal?.X ?? -1);
    tree.SetInt("cy", Principal?.Y ?? -1);
    tree.SetInt("cz", Principal?.Z ?? -1);
    if (Principal != null && LinkHolds()) {
      tree.SetInt(OffsetKey + "x", Principal.X - Pos.X);
      tree.SetInt(OffsetKey + "y", Principal.Y - Pos.Y);
      tree.SetInt(OffsetKey + "z", Principal.Z - Pos.Z);
    }
    tree.SetBool("allowAttach", AllowAttach);
    if (AttachFaces != null)
      tree.SetString("attachFaces", AttachFaces);
    if (CollisionBoxes is { Length: > 0 }) {
      var flat = new float[CollisionBoxes.Length * 6];
      for (int i = 0; i < CollisionBoxes.Length; i++) {
        Cuboidf b = CollisionBoxes[i];
        flat[i * 6 + 0] = b.X1;
        flat[i * 6 + 1] = b.Y1;
        flat[i * 6 + 2] = b.Z1;
        flat[i * 6 + 3] = b.X2;
        flat[i * 6 + 4] = b.Y2;
        flat[i * 6 + 5] = b.Z2;
      }
      tree["cboxes"] = new FloatArrayAttribute(flat);
    }
    if (PortFace != null && PortNetworkType != null) {
      tree.SetString("portFace", PortFace);
      tree.SetString("portNet", PortNetworkType);
    }
    if (HostedBehaviors is { Length: > 0 } hosted) {
      var bt = new TreeAttribute();
      bt.SetInt("n", hosted.Length);
      for (int i = 0; i < hosted.Length; i++) {
        bt.SetString($"c{i}", hosted[i].Code);
        bt.SetString($"f{i}", hosted[i].ConnectorFace?.Code ?? "");
        string props = hosted[i].Properties?.ToString() ?? "";
        bt[$"p{i}"] = new ByteArrayAttribute(Encoding.UTF8.GetBytes(props));
      }
      tree["hostedBehaviors"] = bt;
    }
  }

  public override void FromTreeAttributes(
    ITreeAttribute tree,
    IWorldAccessor worldForResolving
  ) {
    base.FromTreeAttributes(tree, worldForResolving);
    int cx = tree.GetInt("cx", -1);
    int cy = tree.GetInt("cy", -1);
    int cz = tree.GetInt("cz", -1);
    Principal =
      cx == -1 && cy == -1 && cz == -1 ? null : new BlockPos(cx, cy, cz);
    // A schematic or a world edit writes the cell's new position into the tree and leaves the principal's old one, so
    // the offset decides. A tree saved before the offset was kept has the absolute position alone.
    if (Principal != null && tree.HasAttribute(OffsetKey + "x"))
      Principal = Pos.AddCopy(
        tree.GetInt(OffsetKey + "x"),
        tree.GetInt(OffsetKey + "y"),
        tree.GetInt(OffsetKey + "z")
      );
    AllowAttach = tree.GetBool("allowAttach", false);
    AttachFaces = tree.GetString("attachFaces", null);
    CollisionBoxes = tree["cboxes"]
      is FloatArrayAttribute { value.Length: >= 6 } fa
      ? ReadFlatBoxes(fa.value)
      : null;
    PortFace = tree.GetString("portFace", null);
    PortNetworkType = tree.GetString("portNet", null);
    HostedBehaviors = tree["hostedBehaviors"] is ITreeAttribute bt
      ? ReadHostedBehaviors(bt)
      : null;
    // Kept so a behaviour created below, or in Initialize, can still read its state from it.
    _savedTree = tree;
    // Covers a sync update that sets or changes HostedBehaviors after Initialize already ran; an
    // unchanged declaration keeps the existing instances.
    if (Api != null && !SameSpecs(HostedBehaviors, _appliedSpecs))
      ApplyHostedBehaviors();
    if (Api != null && Principal != null)
      FreeCellReach.Track(Api.World.BlockAccessor, Principal);
  }

  // A link saved before the offset was kept, and moved since, names a cell that is no principal; writing its offset
  // would fix the wrong cell in place, while the absolute position alone still holds when the structure goes back.
  private bool LinkHolds() =>
    Api?.World.BlockAccessor.GetBlock(Principal) is not { } block
    || block.Id != 0 && block is not BlockStructureFiller;

  /// <summary>Whether two declaration sets match on every field the save tree carries.</summary>
  private static bool SameSpecs(FillerBehavior[]? a, FillerBehavior[]? b) {
    if (a == null || b == null)
      return a == b;
    if (a.Length != b.Length)
      return false;
    for (int i = 0; i < a.Length; i++) {
      if (
        a[i].Code != b[i].Code
        || a[i].ConnectorFace?.Code != b[i].ConnectorFace?.Code
        || a[i].Properties?.ToString() != b[i].Properties?.ToString()
      )
        return false;
    }
    return true;
  }

  /// <summary>Rebuilds the hosted-behaviour specs from the save tree (faces stay rotated as stored).</summary>
  private static FillerBehavior[]? ReadHostedBehaviors(ITreeAttribute bt) {
    int n = bt.GetInt("n", 0);
    if (n <= 0)
      return null;
    var list = new List<FillerBehavior>(n);
    for (int i = 0; i < n; i++) {
      string code = bt.GetString($"c{i}", "");
      if (string.IsNullOrEmpty(code))
        continue;
      string faceCode = bt.GetString($"f{i}", "");
      string propsJson = bt[$"p{i}"] is ByteArrayAttribute { value: { } bytes }
        ? Encoding.UTF8.GetString(bytes)
        : bt.GetString($"p{i}", "");
      list.Add(
        new FillerBehavior(
          code,
          string.IsNullOrEmpty(faceCode)
            ? null
            : BlockFacing.FromCode(faceCode),
          string.IsNullOrEmpty(propsJson)
            ? null
            : new JsonObject(JToken.Parse(propsJson))
        )
      );
    }
    return list.Count > 0 ? [.. list] : null;
  }

  /// <summary>Rebuilds the cuboid array from the flattened 6-floats-per-box save form.</summary>
  private static Cuboidf[] ReadFlatBoxes(float[] flat) {
    int n = flat.Length / 6;
    var boxes = new Cuboidf[n];
    for (int i = 0; i < n; i++)
      boxes[i] = new Cuboidf(
        flat[i * 6 + 0],
        flat[i * 6 + 1],
        flat[i * 6 + 2],
        flat[i * 6 + 3],
        flat[i * 6 + 4],
        flat[i * 6 + 5]
      );
    return boxes;
  }

  /// <summary>Reroutes the HUD readout to the principal block entity. Adds nothing when the principal's position holds
  /// another filler.</summary>
  public override void GetBlockInfo(IPlayer forPlayer, StringBuilder sb) {
    if (
      Principal == null
      || Api.World.BlockAccessor.GetBlockEntity(Principal)
        is not { } principal
      || principal is BlockEntityStructureFiller
    )
      return;
    principal.GetBlockInfo(forPlayer, sb);
  }
}
