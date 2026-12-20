using System;
using System.Collections.Generic;
using ExpandedLib.Helpers;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Assembling;

/// <summary>The drawing a placement projection shares: the translucent ghost of a block, the flange rings, and the standard shader they draw through. Owns the GPU meshes and the white texture it uploads; client side, render thread only.</summary>
internal sealed class ProjectionDrawing(ICoreClientAPI capi) : IDisposable {
  private readonly Dictionary<int, MultiTextureMeshRef> _ghosts = [];
  private readonly Dictionary<MeshData, MultiTextureMeshRef> _meshGhosts = new(
    ReferenceEqualityComparer.Instance
  );
  private readonly Matrixf _model = new();
  private readonly MeshRef?[] _rings = new MeshRef?[6];
  private LoadedTexture? _white;

  internal LoadedTexture White() {
    if (_white == null) {
      _white = new LoadedTexture(capi) { Width = 1, Height = 1 };
      capi.Render.LoadOrUpdateTextureFromRgba(
        [ColorUtil.WhiteArgb],
        false,
        0,
        ref _white
      );
    }
    return _white;
  }

  internal IStandardShaderProgram Begin(BlockPos cell) {
    IRenderAPI render = capi.Render;
    IStandardShaderProgram shader = render.PreparedStandardShader(
      cell.X,
      cell.Y,
      cell.Z
    );
    shader.ViewMatrix = render.CameraMatrixOriginf;
    shader.ProjectionMatrix = render.CurrentProjectionMatrix;
    shader.RgbaLightIn = new Vec4f(1, 1, 1, 1);
    shader.RgbaAmbientIn = new Vec3f(1, 1, 1);
    shader.AlphaTest = 0.05f;
    return shader;
  }

  internal void DrawProjected(
    IStandardShaderProgram shader,
    MultiTextureMeshRef mesh,
    int color,
    double x,
    double y,
    double z
  ) => DrawProjected(shader, mesh.meshrefs, color, x, y, z);

  internal void DrawProjected(
    IStandardShaderProgram shader,
    IEnumerable<MeshRef> meshes,
    int color,
    double x,
    double y,
    double z,
    float[]? frame = null
  ) {
    IRenderAPI render = capi.Render;
    shader.NormalShaded = 1;
    shader.RgbaTint = ProjectionColors.Tint(color);
    shader.ModelMatrix = HandAssemblyClient.GhostModel(x, y, z, frame);
    render.GlToggleBlend(true);
    render.GLDepthMask(false);
    foreach (MeshRef part in meshes) {
      shader.BindTexture2D("tex", White().TextureId, 0);
      render.RenderMesh(part);
    }
    render.GLDepthMask(true);
    render.GlToggleBlend(false);
  }

  /// <summary>Draws <paramref name="mesh"/> unlit and unculled in the flat white texture tinted <paramref name="color"/>, with the origin at (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>) from the camera; restores blend, depth mask and culling.</summary>
  /// <param name="shader">The shader <see cref="Begin"/> returned.</param>
  /// <param name="color">A <see cref="ProjectionColors"/> colour.</param>
  internal void DrawFlat(
    IStandardShaderProgram shader,
    MeshRef mesh,
    int color,
    double x,
    double y,
    double z
  ) {
    IRenderAPI render = capi.Render;
    shader.NormalShaded = 0;
    shader.RgbaTint = ProjectionColors.Tint(color);
    shader.ModelMatrix = _model.Identity().Translate(x, y, z).Values;
    shader.BindTexture2D("tex", White().TextureId, 0);
    render.GlDisableCullFace();
    render.GlToggleBlend(true);
    render.GLDepthMask(false);
    render.RenderMesh(mesh);
    render.GLDepthMask(true);
    render.GlToggleBlend(false);
    render.GlEnableCullFace();
  }

  /// <summary>The uploaded mesh of <paramref name="block"/> as <see cref="HandAssemblyClient.GhostMesh"/> builds it, kept by block id until <see cref="Dispose"/>.</summary>
  internal MultiTextureMeshRef Ghost(Block block) {
    if (!_ghosts.TryGetValue(block.Id, out MultiTextureMeshRef? uploaded))
      _ghosts[block.Id] = uploaded = capi.Render.UploadMultiTextureMesh(
        HandAssemblyClient.GhostMesh(capi.Tesselator, block)
      );
    return uploaded;
  }

  /// <summary>The uploaded <paramref name="mesh"/>, kept by instance until <see cref="Dispose"/>.</summary>
  internal MultiTextureMeshRef Ghost(MeshData mesh) {
    if (!_meshGhosts.TryGetValue(mesh, out MultiTextureMeshRef? uploaded))
      _meshGhosts[mesh] = uploaded = capi.Render.UploadMultiTextureMesh(mesh);
    return uploaded;
  }

  /// <summary>Draws the see-through ring on each given face, with the cell at (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>) from the camera.</summary>
  /// <param name="shader">The shader <see cref="Begin"/> returned.</param>
  /// <param name="rings">The faces to ring; amber where <c>Open</c>, green where not.</param>
  internal void DrawRings(
    IStandardShaderProgram shader,
    IEnumerable<(BlockFacing Face, bool Open)> rings,
    double x,
    double y,
    double z
  ) {
    IRenderAPI render = capi.Render;
    shader.NormalShaded = 0;
    shader.BindTexture2D("tex", White().TextureId, 0);
    shader.ModelMatrix = _model.Identity().Translate(x, y, z).Values;
    render.GlDisableCullFace();
    render.GlToggleBlend(true);
    render.GLDepthMask(false);
    foreach ((BlockFacing face, bool open) in rings) {
      _rings[face.Index] ??= render.UploadMesh(HandAssemblyMarks.Ring(face));
      shader.RgbaTint = HandAssemblyMarks.Color(open);
      render.RenderMesh(_rings[face.Index]);
    }
    render.GLDepthMask(true);
    render.GlToggleBlend(false);
    render.GlEnableCullFace();
  }

  public void Dispose() {
    foreach (MeshRef? ring in _rings)
      ring?.Dispose();
    _white?.Dispose();
    foreach (MultiTextureMeshRef ghost in _ghosts.Values)
      ghost.Dispose();
    _ghosts.Clear();
    foreach (MultiTextureMeshRef ghost in _meshGhosts.Values)
      ghost.Dispose();
    _meshGhosts.Clear();
  }
}
