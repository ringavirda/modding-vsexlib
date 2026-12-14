using System.Linq;
using ExpandedLib.Helpers;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ExpandedLib.Industry.Machining;

/// <summary>Client side of a machine tool's mounted piece: its item mesh, cached per item code, added to the chunk.</summary>
internal static class MachineToolRenderer {
  internal static void AddPiece(
    ICoreClientAPI capi,
    ITerrainMeshPool mesher,
    ITesselatorAPI tesselator,
    ItemStack piece,
    float[] transform
  ) {
    if (PieceMesh(capi, tesselator, piece) is { } mesh)
      mesher.AddMeshData(mesh, transform);
  }

  internal static void AddCarrier(
    ICoreClientAPI capi,
    ITerrainMeshPool mesher,
    ITesselatorAPI tesselator,
    string? carrier,
    float[] transform
  ) {
    if (
      carrier is not null
      && CarrierMesh(capi, tesselator, carrier) is { } mesh
    )
      mesher.AddMeshData(mesh, transform);
  }

  /// <summary>Whether a machine of <paramref name="kind"/> draws its mounted piece through a
  /// <see cref="MountedPieceRenderer"/>: its kind declares a spindle or an anchor on a parent element.</summary>
  internal static bool TakesRenderer(MachineKind? kind) =>
    kind is not null
    && (
      kind.Spindle is not null || kind.Anchors.Any(a => a.Parent is not null)
    );

  /// <summary>The matrix a clip gives <paramref name="element"/> over its rest pose: the joint matrix of the element's
  /// animator joint, identity for an element that has none.</summary>
  /// <param name="animator">The machine's animator.</param>
  /// <param name="element">Shape element name.</param>
  /// <returns>A column-major 4x4 matrix in blocks; null when the animator has no such element or no matrix for its joint.</returns>
  internal static float[]? ElementDelta(IAnimator animator, string element) {
    if (animator.GetPosebyName(element)?.ForElement is not { } shape)
      return null;
    if (shape.JointId <= 0)
      return Mat4f.Create();
    float[] all = animator.Matrices;
    int at = shape.JointId * 16;
    return at + 16 > all.Length ? null : all[at..(at + 16)];
  }

  /// <summary>Whether a machine of <paramref name="kind"/> adds its mounted piece to the chunk mesh.</summary>
  internal static bool DrawsInChunk(MachineKind? kind) => !TakesRenderer(kind);

  /// <summary>The piece's mesh in its own unit cell with its textures on the block atlas, cached per mesh key: the
  /// collectible's <see cref="IContainedMeshSource"/> key when it has one, else its item code; null when it cannot be
  /// tesselated.</summary>
  internal static MeshData? PieceMesh(
    ICoreClientAPI capi,
    ITesselatorAPI tesselator,
    ItemStack piece
  ) {
    IContainedMeshSource? source =
      piece.Collectible.GetCollectibleInterface<IContainedMeshSource>();
    if (source is null)
      return ExMeshCache.GetOrCreate(
        capi,
        "machinepiece|" + piece.Collectible.Code,
        () => Build(capi, tesselator, piece)
      );
#if GAME_GE_1_22
    var held = new DummySlot(piece);
#else
    var held = piece;
#endif
    return ExMeshCache.GetOrCreate(
      capi,
      "machinepiece|" + source.GetMeshCacheKey(held),
      () => source.GenMesh(held, capi.BlockTextureAtlas, null!)
    );
  }

  /// <summary>A carrier's shape mesh with the shape's own textures, cached per shape location; null, after one
  /// logged warning, when the shape does not resolve.</summary>
  /// <param name="carrier">Shape asset location, as in <see cref="MachineMount.Carrier"/>.</param>
  internal static MeshData? CarrierMesh(
    ICoreClientAPI capi,
    ITesselatorAPI tesselator,
    string carrier
  ) =>
    ExMeshCache.GetOrCreate(
      capi,
      "machinecarrier|" + carrier,
      () => BuildCarrier(capi, tesselator, carrier)
    );

  private static MeshData? BuildCarrier(
    ICoreClientAPI capi,
    ITesselatorAPI tesselator,
    string carrier
  ) {
    var location = new AssetLocation(carrier);
    Shape? shape = ExMeshCache.LoadShape(
      capi,
      location
        .Clone()
        .WithPathPrefixOnce("shapes/")
        .WithPathAppendixOnce(".json")
    );
    if (shape is null) {
      capi.Logger.Warning(
        "Machine mount carrier shape '{0}' did not resolve; it is not drawn.",
        carrier
      );
      return null;
    }
    tesselator.TesselateShape(
      "machinecarrier " + carrier,
      shape,
      out MeshData mesh,
      new ShapeTextureSource(capi, shape, carrier)
    );
    return mesh;
  }

  private static MeshData? Build(
    ICoreClientAPI capi,
    ITesselatorAPI tesselator,
    ItemStack piece
  ) {
    if (piece.Class == EnumItemClass.Item)
      return ExChunkMesh.OfItem(capi, tesselator, piece.Item);
    tesselator.TesselateBlock(piece.Block, out MeshData mesh);
    return mesh;
  }
}
