using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace ExpandedLib.Helpers;

/// <summary>Base for renderers that draw a falling stream of liquid (a pour from a spout) inside or beside a block: a
/// still, thin column that necks from the spout's opening at the lip and spreads where it lands.</summary>
public abstract class StreamRenderer : IRenderer {
  private const float Voxel = 16f;

  // Voxels: the column's width and depth between the neck and the foot, the foot's width and depth at the landing,
  // and the most height the neck and the spread to the foot each take of the fall, never over a third of it.
  private const float CoreVoxels = 1f;
  private const float FootVoxels = 2f;
  private const float NeckVoxels = 2f;
  private const float SpreadVoxels = 1f;

  protected readonly ICoreClientAPI Api;
  protected readonly BlockPos Pos;

  private readonly MeshRef _meshRef;

  /// <summary>The model matrix of the last frame drawn.</summary>
  public Matrixf ModelMat = new();

  /// <summary>Whether the column is drawn; pushed by the owning block entity.</summary>
  public bool Visible;

  /// <summary>Render order within the stage.</summary>
  public abstract double RenderOrder { get; }

  /// <summary>Distance in blocks within which the stream is drawn.</summary>
  public virtual int RenderRange => 24;

  /// <param name="lip">Centre of the spout's opening, where the column starts, in 0-16 voxel space of the block's north
  /// frame.</param>
  /// <param name="landingY">Voxel height of the column's bottom face.</param>
  /// <param name="width">Voxels of the spout's opening along x in the north frame.</param>
  /// <param name="depth">Voxels of the spout's opening along z in the north frame.</param>
  /// <param name="rotationY">The block's Y rotation in radians, as <see cref="SurfaceRenderer"/> takes it.</param>
  /// <param name="pos">The block position the renderer draws at and lights from.</param>
  /// <param name="api">The client API.</param>
  protected StreamRenderer(
    BlockPos pos,
    ICoreClientAPI api,
    Vec3f lip,
    float landingY,
    float width,
    float depth,
    float rotationY
  ) {
    Pos = pos;
    Api = api;
    _meshRef = api.Render.UploadMesh(
      StreamMesh(lip, landingY, width, depth, rotationY)
    );
  }

  /// <summary>The spout's opening carried from the lip down to the landing, in 0-16 voxel space of the block, turned
  /// about the block's centre: its centre line is the stream's axis and its floor the landing.</summary>
  /// <param name="lip">Centre of the opening in voxels of the north frame.</param>
  /// <param name="landingY">Voxel height of the landing.</param>
  /// <param name="width">Voxels of the opening along x in the north frame.</param>
  /// <param name="depth">Voxels of the opening along z in the north frame.</param>
  /// <param name="rotationY">The block's Y rotation in radians; quarter turns keep the result exact to float precision.</param>
  /// <returns>The axis-aligned box after the rotation.</returns>
  public static Cuboidf StreamBox(
    Vec3f lip,
    float landingY,
    float width,
    float depth,
    float rotationY
  ) =>
    new Cuboidf(
      lip.X - width / 2f,
      landingY,
      lip.Z - depth / 2f,
      lip.X + width / 2f,
      lip.Y,
      lip.Z + depth / 2f
#if GAME_GE_1_22
    ).RotatedCopyRad(0f, rotationY, 0f, new Vec3d(8, 8, 8));
#else
    ).RotatedCopy(0f, rotationY * GameMath.RAD2DEG, 0f, new Vec3d(8, 8, 8));
#endif

  /// <summary>The still mesh a stream draws, in block units (0-1), turned about the block's centre: four side faces
  /// through four rings and a top face closing the opening at the lip, the spout's opening at the lip, a 1 x 1 voxel neck 2 voxels below it, the same section 1 voxel
  /// over the landing, and a 2 x 2 voxel foot at the landing; neither the neck nor the spread to the foot takes more than
  /// a third of the fall. Texture u runs along each face and v down the fall, one texture height a block; no term moves
  /// them.</summary>
  /// <param name="lip">Centre of the spout's opening in voxels of the north frame.</param>
  /// <param name="landingY">Voxel height of the landing; at or above the lip the rings stand at one height.</param>
  /// <param name="width">Voxels of the opening along x in the north frame.</param>
  /// <param name="depth">Voxels of the opening along z in the north frame.</param>
  /// <param name="rotationY">The block's Y rotation in radians, a quarter turn.</param>
  /// <returns>52 vertices, white and opaque, and 78 indices: the side faces and the top face at the lip height; no bottom
  /// face, as the receiver's metal hides it.</returns>
  public static MeshData StreamMesh(
    Vec3f lip,
    float landingY,
    float width,
    float depth,
    float rotationY
  ) {
    float fall = Math.Max(0f, lip.Y - landingY);
    float neck = Math.Min(NeckVoxels, fall / 3f);
    float spread = Math.Min(SpreadVoxels, fall / 3f);
    (float Y, float Width, float Depth)[] rings =
    [
      (lip.Y, width, depth),
      (lip.Y - neck, CoreVoxels, CoreVoxels),
      (lip.Y - fall + spread, CoreVoxels, CoreVoxels),
      (lip.Y - fall, FootVoxels, FootVoxels),
    ];

    MeshData mesh = new(52, 78);
    for (int r = 0; r < rings.Length - 1; r++) {
      Cuboidf upper = Ring(lip, rings[r], rotationY),
        lower = Ring(lip, rings[r + 1], rotationY);
      float vUpper = (lip.Y - rings[r].Y) / Voxel,
        vLower = (lip.Y - rings[r + 1].Y) / Voxel;
      for (int side = 0; side < 4; side++) {
        var (ax, az, bx, bz) = Side(upper, side);
        var (cx, cz, dx, dz) = Side(lower, side);
        int start = mesh.VerticesCount;
        mesh.AddVertex(ax, upper.Y2 / Voxel, az, 0f, vUpper);
        mesh.AddVertex(bx, upper.Y2 / Voxel, bz, Span(ax, az, bx, bz), vUpper);
        mesh.AddVertex(dx, lower.Y2 / Voxel, dz, Span(cx, cz, dx, dz), vLower);
        mesh.AddVertex(cx, lower.Y2 / Voxel, cz, 0f, vLower);
        mesh.AddIndex(start);
        mesh.AddIndex(start + 1);
        mesh.AddIndex(start + 2);
        mesh.AddIndex(start);
        mesh.AddIndex(start + 2);
        mesh.AddIndex(start + 3);
      }
    }
    Cuboidf top = Ring(lip, rings[0], rotationY);
    float topY = top.Y2 / Voxel,
      x1 = top.X1 / Voxel,
      x2 = top.X2 / Voxel,
      z1 = top.Z1 / Voxel,
      z2 = top.Z2 / Voxel;
    int first = mesh.VerticesCount;
    mesh.AddVertex(x1, topY, z1, 0f, 0f);
    mesh.AddVertex(x1, topY, z2, 0f, Span(x1, z1, x1, z2));
    mesh.AddVertex(x2, topY, z2, Span(x1, z2, x2, z2), Span(x1, z1, x1, z2));
    mesh.AddVertex(x2, topY, z1, Span(x1, z2, x2, z2), 0f);
    mesh.AddIndex(first);
    mesh.AddIndex(first + 1);
    mesh.AddIndex(first + 2);
    mesh.AddIndex(first);
    mesh.AddIndex(first + 2);
    mesh.AddIndex(first + 3);
    mesh.Rgba.Fill(byte.MaxValue);
    return mesh;
  }

  // A ring's section as a flat box at its height, its X and Z in voxels and Y2 the height.
  private static Cuboidf Ring(
    Vec3f lip,
    (float Y, float Width, float Depth) ring,
    float rotationY
  ) =>
    StreamBox(
      new Vec3f(lip.X, ring.Y, lip.Z),
      ring.Y,
      ring.Width,
      ring.Depth,
      rotationY
    );

  // The side's edge in block units, wound the same way round on every ring.
  private static (float, float, float, float) Side(Cuboidf ring, int side) {
    float x1 = ring.X1 / Voxel,
      x2 = ring.X2 / Voxel,
      z1 = ring.Z1 / Voxel,
      z2 = ring.Z2 / Voxel;
    return side switch {
      0 => (x1, z1, x2, z1),
      1 => (x2, z1, x2, z2),
      2 => (x2, z2, x1, z2),
      _ => (x1, z2, x1, z1),
    };
  }

  private static float Span(float ax, float az, float bx, float bz) =>
    MathF.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));

  /// <summary>Draws the column while <see cref="Visible"/>.</summary>
  public void OnRenderFrame(float deltaTime, EnumRenderStage stage) {
    if (!Visible)
      return;

    IRenderAPI render = Api.Render;
    Vec3d camPos = Api.World.Player.Entity.CameraPos;

    render.GlDisableCullFace();

    IStandardShaderProgram shader = render.StandardShader;
    shader.Use();

    shader.RgbaAmbientIn = render.AmbientColor;
    shader.RgbaFogIn = render.FogColor;
    shader.FogMinIn = render.FogMin;
    shader.FogDensityIn = render.FogDensity;
    shader.DontWarpVertices = 0;
    shader.AddRenderFlags = 0;
    shader.ExtraGodray = 0f;
    shader.NormalShaded = 0;
    shader.RgbaLightIn = Api.World.BlockAccessor.GetLightRGBs(
      Pos.X,
      Pos.Y,
      Pos.Z
    );

    ConfigureShader(shader, render);

    // A texture bind failure aborts the frame; nothing is drawn untextured.
    if (!BindStreamTexture(render)) {
      shader.Stop();
      render.GlEnableCullFace();
      return;
    }

    shader.ModelMatrix = ModelMat
      .Identity()
      .Translate(Pos.X - camPos.X, Pos.Y - camPos.Y, Pos.Z - camPos.Z)
      .Values;
    shader.ViewMatrix = render.CameraMatrixOriginf;
    shader.ProjectionMatrix = render.CurrentProjectionMatrix;

    render.RenderMesh(_meshRef);
    shader.Stop();
    render.GlEnableCullFace();
  }

  /// <summary>Tint, glow and temp-glow setup for the liquid being poured.</summary>
  protected abstract void ConfigureShader(
    IStandardShaderProgram shader,
    IRenderAPI render
  );

  /// <summary>Binds the stream texture; returning false skips the draw for this frame.</summary>
  protected abstract bool BindStreamTexture(IRenderAPI render);

  /// <summary>Unregisters from the Opaque stage only, where the owner registers it, and frees the mesh.</summary>
  public virtual void Dispose() {
    Api.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
    _meshRef.Dispose();
  }
}
