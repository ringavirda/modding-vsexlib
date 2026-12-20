using System;
using ExpandedLib.Helpers;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Machining;

/// <summary>
/// Draws a machine tool's mounted piece turning about its kind's <see cref="MachineSpindle"/>, if any, and carried by
/// the element its anchor names as <see cref="MachineAnchor.Parent"/> as the clip poses it. Registered and disposed by
/// the machine tool, on the client main thread.
/// </summary>
internal sealed class MountedPieceRenderer : IRenderer {
  private const string RefGroup = "machinepiece";
  private const string CarrierGroup = "machinecarrier";

  private readonly ICoreClientAPI _capi;
  private readonly BlockEntityMachineTool _owner;
  private readonly Matrixf _modelMat = new();
  private float _angleRad;

  internal MountedPieceRenderer(
    ICoreClientAPI capi,
    BlockEntityMachineTool owner
  ) {
    _capi = capi;
    _owner = owner;
  }

  public double RenderOrder => 0.5;

  public int RenderRange => 24;

  /// <summary>The turn after <paramref name="deltaTime"/>: advanced at the spindle's rate while cutting, held otherwise.</summary>
  /// <param name="angleRad">The turn now, radians.</param>
  /// <param name="degreesPerSecond">The spindle's rate, degrees a second.</param>
  /// <param name="deltaTime">Seconds since <paramref name="angleRad"/>.</param>
  /// <param name="cutting">Whether the machine is cutting.</param>
  /// <returns>The new turn, radians, 0 inclusive to a full turn exclusive.</returns>
  internal static float Step(
    float angleRad,
    float degreesPerSecond,
    float deltaTime,
    bool cutting
  ) =>
    cutting
      ? (angleRad + degreesPerSecond * GameMath.DEG2RAD * deltaTime)
        % GameMath.TWOPI
      : angleRad;

  /// <summary>The turn to draw: <paramref name="driven"/> when the machine tool supplies one, else <see cref="Step"/>.</summary>
  /// <param name="driven">The machine tool's <see cref="BlockEntityMachineTool.SpindleAngleRad"/>, or null.</param>
  /// <param name="angleRad">The turn now, radians.</param>
  /// <param name="degreesPerSecond">The spindle's rate, degrees a second.</param>
  /// <param name="deltaTime">Seconds since <paramref name="angleRad"/>.</param>
  /// <param name="cutting">Whether the machine is cutting.</param>
  /// <returns>The new turn, radians.</returns>
  internal static float Next(
    float? driven,
    float angleRad,
    float degreesPerSecond,
    float deltaTime,
    bool cutting
  ) => driven ?? Step(angleRad, degreesPerSecond, deltaTime, cutting);

  /// <summary>The matrix that places the piece at its anchor now: carried by the anchor's parent element as
  /// <paramref name="owner"/>'s clip poses it, turned over as <see cref="BlockEntityMachineTool.PieceTurn"/> gives,
  /// turned about the spindle, rotated by its mount.</summary>
  /// <param name="owner">The machine tool whose <see cref="BlockEntityMachineTool.ParentPose"/> poses the parent.</param>
  /// <param name="anchor">Where the piece sits.</param>
  /// <param name="rotation">The block's shape rotation, degrees.</param>
  /// <param name="spindle">The line the piece turns about, or null.</param>
  /// <param name="angleRad">The turn about the spindle line, radians.</param>
  /// <param name="turn">The mount's rotation, degrees.</param>
  /// <returns>A column-major 4x4 matrix in blocks, as <see cref="MachineAnchors.Compose(MachineAnchor, Vec3f, MachineSpindle, float, float[], System.Numerics.Vector3)"/> gives.</returns>
  internal static float[] Placement(
    BlockEntityMachineTool owner,
    MachineAnchor anchor,
    Vec3f rotation,
    MachineSpindle? spindle,
    float angleRad,
    System.Numerics.Vector3 turn
  ) {
    float[]? pose = anchor.Parent is { } parent
      ? owner.ParentPose(parent)
      : null;
    if (owner.TurnedOver(anchor, turn) is { } over)
      pose = pose is null ? over : Mat4f.Mul(Mat4f.Create(), pose, over);
    return MachineAnchors.Compose(
      anchor,
      rotation,
      spindle,
      angleRad,
      pose,
      turn
    );
  }

  public void OnRenderFrame(float deltaTime, EnumRenderStage stage) {
    if (
      _owner.MountedDraw()
        is not var (piece, anchor, spindle, rotation, carrier, turn)
      || _capi.World.Player?.Entity?.CameraPos is not { } camera
    )
      return;
    _angleRad = Next(
      _owner.SpindleAngleRad,
      _angleRad,
      spindle?.DegreesPerSecond ?? 0f,
      ClientFrame.Dt(_capi, deltaTime),
      _owner.IsCutting
    );
    MultiTextureMeshRef meshRef = ExMeshCache.GetOrCreateRef(
      _capi,
      RefGroup,
      piece.Collectible.Code.ToString(),
      () =>
        MachineToolRenderer.PieceMesh(_capi, _capi.Tesselator, piece)
        ?? new MeshData()
    );
    BlockPos pos = _owner.Pos;
    IRenderAPI render = _capi.Render;
    render.GlDisableCullFace();
    IStandardShaderProgram shader = render.PreparedStandardShader(
      pos.X,
      pos.Y,
      pos.Z
    );
    shader.ModelMatrix = _modelMat
      .Identity()
      .Translate(pos.X - camera.X, pos.Y - camera.Y, pos.Z - camera.Z)
      .Mul(Placement(_owner, anchor, rotation, spindle, _angleRad, turn))
      .Values;
    shader.ViewMatrix = render.CameraMatrixOriginf;
    shader.ProjectionMatrix = render.CurrentProjectionMatrix;
    render.RenderMultiTextureMesh(meshRef, "tex");
    if (carrier is not null)
      render.RenderMultiTextureMesh(
        ExMeshCache.GetOrCreateRef(
          _capi,
          CarrierGroup,
          carrier,
          () =>
            MachineToolRenderer.CarrierMesh(_capi, _capi.Tesselator, carrier)
            ?? new MeshData()
        ),
        "tex"
      );
    shader.Stop();
    render.GlEnableCullFace();
  }

  public void Dispose() =>
    _capi.Event.UnregisterRenderer(this, EnumRenderStage.Opaque);
}
