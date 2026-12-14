using System;
using ExpandedLib.Helpers;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>Draws a strung belt's <see cref="BeltMesh"/> in the driving pulley's cell, or a belt between two pulleys
/// inside a megablock's shape at the block's cell, its texture travelling along the belt as the angle given to
/// <see cref="Drive"/> turns; registered and disposed by its owner.</summary>
public class BeltRenderer : IRenderer {
  private readonly ICoreClientAPI _api;
  private readonly BlockPos _pos;
  private readonly AssetLocation _texture;
  private readonly Matrixf _modelMat = new();
  private MeshRef? _meshRef;
  private MeshData? _uvOnly;
  private float[] _baseUv = [];
  private Func<float>? _angle;
  private float _travelPerRad;
  private float? _lastAngle;
  private float _drawnPhase;

  /// <summary>The texture's travel along the belt, in texture lengths, 0 inclusive to 1 exclusive.</summary>
  public float Phase { get; private set; }

  /// <summary>The rotateX, rotateY and rotateZ in degrees of the block whose shape the mesh lies in, turning the mesh about the cell's centre as the shape turns; null for a mesh in world axes. Set it for a mesh from <see cref="BeltMesh.Build(EnumAxis, BeltAnchor, BeltAnchor, bool)"/>.</summary>
  public Vec3f? BlockRotationDeg { get; set; }

  /// <summary>Render order within the stage.</summary>
  public double RenderOrder => 0.5;

  /// <summary>Distance in blocks from the camera to the driving pulley's cell within which the texture travels; past
  /// it the belt is drawn standing.</summary>
  public int RenderRange => 24;

  /// <param name="api">The client API.</param>
  /// <param name="pos">The driving pulley's cell, the origin of the mesh.</param>
  /// <param name="texture">The strap's texture asset, as <see cref="IRenderAPI.GetOrLoadTexture(AssetLocation)"/> takes it; the caller picks it.</param>
  public BeltRenderer(ICoreClientAPI api, BlockPos pos, AssetLocation texture) {
    _api = api;
    _pos = pos;
    _texture = texture;
  }

  /// <summary>Uploads <paramref name="mesh"/> in place of the last one, at the present <see cref="Phase"/>; call once
  /// per belt change. A <c>null</c> mesh draws nothing. Runs on the client main thread, as it uploads to the GPU.</summary>
  /// <param name="mesh">A mesh from <see cref="BeltMesh.Build"/>; the renderer keeps its UV array and writes it.</param>
  public void SetMesh(MeshData? mesh) {
    _meshRef?.Dispose();
    _meshRef = null;
    _uvOnly = null;
    if (mesh == null)
      return;
    _baseUv = (float[])mesh.Uv.Clone();
    ScrollingMeshRenderer.Offset(
      _baseUv,
      mesh.Uv,
      mesh.VerticesCount,
      ScrollAxis.V,
      Phase
    );
    _drawnPhase = Phase;
    _uvOnly = ScrollingMeshRenderer.UvOnly(mesh);
    _meshRef = _api.Render.UploadMesh(mesh);
  }

  /// <summary>Makes the texture follow <paramref name="angleRad"/>: each frame the angle's turn since the last frame,
  /// taken the short way round, moves <see cref="Phase"/> by <paramref name="travelPerRad"/> a radian. A
  /// standing angle uploads nothing.</summary>
  /// <param name="angleRad">Read once a frame on the client main thread: the driving pulley's drawn angle in rad,
  /// either folded or running on; <c>null</c> stops the travel where it is.</param>
  /// <param name="travelPerRad">Texture lengths along V per radian, signed: <see cref="BeltMesh.TravelPerRad"/> for
  /// an angle that turns right-handed about the shafts' positive axis.</param>
  public void Drive(Func<float>? angleRad, float travelPerRad) {
    _angle = angleRad;
    _travelPerRad = travelPerRad;
    _lastAngle = null;
  }

  /// <summary>The phase after the drive turns from <paramref name="fromRad"/> to <paramref name="toRad"/>, the turn
  /// taken the short way round, so an angle folded to one turn crosses its fold without a jump.</summary>
  /// <param name="phase">The phase now, in texture lengths.</param>
  /// <param name="fromRad">The angle at the last frame, in rad.</param>
  /// <param name="toRad">The angle now, in rad; a turn of more than half a revolution in one frame reads backwards.</param>
  /// <param name="travelPerRad">Texture lengths per radian, either sign.</param>
  /// <returns>The new phase, 0 inclusive to 1 exclusive.</returns>
  public static float Travel(
    float phase,
    float fromRad,
    float toRad,
    float travelPerRad
  ) {
    float turn = toRad - fromRad;
    turn -= MathF.Tau * MathF.Round(turn / MathF.Tau);
    return ScrollingMeshRenderer.Advance(phase, turn * travelPerRad, 1f);
  }

  /// <summary>Draws the belt when a mesh is set.</summary>
  public void OnRenderFrame(float deltaTime, EnumRenderStage stage) {
    if (_meshRef == null)
      return;

    IRenderAPI render = _api.Render;
    int texId = render.GetOrLoadTexture(
      _texture
        .Clone()
        .WithPathPrefixOnce("textures/")
        .WithPathAppendixOnce(".png")
    );
    if (texId == 0)
      return;

    Vec3d camPos = _api.World.Player.Entity.CameraPos;
    Advance(render, camPos);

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
    // The shared shader keeps the last drawer's tint and glow.
    shader.RgbaTint = ColorUtil.WhiteArgbVec;
    shader.TempGlowMode = 0;
    shader.ExtraGlow = 0;
    shader.RgbaGlowIn = new Vec4f(0f, 0f, 0f, 0f);
    shader.RgbaLightIn = _api.World.BlockAccessor.GetLightRGBs(
      _pos.X,
      _pos.Y,
      _pos.Z
    );
    render.BindTexture2d(texId);

    _modelMat
      .Identity()
      .Translate(_pos.X - camPos.X, _pos.Y - camPos.Y, _pos.Z - camPos.Z);
    if (BlockRotationDeg is { } rot)
      _modelMat
        .Translate(0.5f, 0.5f, 0.5f)
        .RotateX(rot.X * GameMath.DEG2RAD)
        .RotateY(rot.Y * GameMath.DEG2RAD)
        .RotateZ(rot.Z * GameMath.DEG2RAD)
        .Translate(-0.5f, -0.5f, -0.5f);
    shader.ModelMatrix = _modelMat.Values;
    shader.ViewMatrix = render.CameraMatrixOriginf;
    shader.ProjectionMatrix = render.CurrentProjectionMatrix;

    render.RenderMesh(_meshRef);
    shader.Stop();
    render.GlEnableCullFace();
  }

  private void Advance(IRenderAPI render, Vec3d camPos) {
    if (_angle == null || _uvOnly == null)
      return;
    float angle = _angle();
    if (_lastAngle is { } last)
      Phase = Travel(Phase, last, angle, _travelPerRad);
    _lastAngle = angle;
    if (
      Phase == _drawnPhase
      || camPos.SquareDistanceTo(_pos.X + 0.5, _pos.Y + 0.5, _pos.Z + 0.5)
        > RenderRange * RenderRange
    )
      return;
    ScrollingMeshRenderer.Offset(
      _baseUv,
      _uvOnly.Uv,
      _uvOnly.VerticesCount,
      ScrollAxis.V,
      Phase
    );
    render.UpdateMesh(_meshRef, _uvOnly);
    _drawnPhase = Phase;
  }

  /// <summary>Unregisters from the Opaque stage, where the owner registers it, and frees the mesh.</summary>
  public void Dispose() {
    _api.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
    _meshRef?.Dispose();
    _meshRef = null;
  }
}
