using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Assembling;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
#if GAME_GE_1_22
using ExpandedLib.Recording;
#endif

namespace ExpandedLib.Structures;

/// <summary>Draws what a click with the held collectible would place as it will stand, translucent at the placing cell, with a ring on each port of every footprint cell, at that cell's face. The held tick feeds it through <see cref="Update"/>; it draws only while its collectible is held.</summary>
/// <param name="capi">The client API to draw with.</param>
/// <param name="held">The collectible the preview is for.</param>
/// <param name="aims">What the player's aim would place; null draws nothing.</param>
/// <param name="projection">The name the recorder's entry carries.</param>
internal sealed class MegablockShapePreview(
  ICoreClientAPI capi,
  CollectibleObject held,
  System.Func<IPlayer, ShapeAim?> aims,
  string projection
) : IRenderer
#if GAME_GE_1_22
    , IPlacingProjection
#endif
{
  private ProjectionDrawing? _drawing;
  private HandAssemblyHudDialog? _hud;
  private ShapeAim? _aim;

  /// <summary>The preview of a held <see cref="IMegablockFootprint"/> block.</summary>
  public MegablockShapePreview(ICoreClientAPI capi, Block block)
    : this(
      capi,
      block,
      player =>
        CollectibleBehaviorMegablockPreview.Aim(
          capi.World,
          block,
          player,
          player.CurrentBlockSelection
        ),
      "megablock"
    ) { }

  public double RenderOrder => HandAssemblyClient.Order;

  public int RenderRange => 24;

  /// <summary>Stores what <paramref name="player"/> aims at, for the next frame.</summary>
  internal void Update(IPlayer player) => _aim = aims(player);

  /// <summary>Updates the aim while the collectible is held; does nothing with anything else in hand.</summary>
  internal void Tick() {
    if (capi.World.Player is { } player && Holds(player))
      Update(player);
  }

  private bool Holds(IPlayer? player) =>
    ReferenceEquals(
      player?.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Collectible,
      held
    );

#if GAME_GE_1_22
  public JObject? Drawn()
  {
    if (!Holds(capi.World.Player) || _aim is not { } aim)
      return null;
    var cells = new List<BlockPos> { aim.Cell };
    if (aim.Placed is BlockFilledMegastructure mega)
      cells.AddRange(
        mega.ReservedCellsAt(capi.World, aim.Cell)
          .Select(cell => cell.Pos)
          .Where(pos => !pos.Equals(aim.Cell))
      );
    var drawn = new JObject
    {
      ["projection"] = projection,
      ["code"] = aim.Placed.Code?.ToString(),
      ["abs"] = PlacingProjections.Cell(aim.Cell),
      ["state"] = PlacingProjections.State(aim.Refused),
      ["cells"] = PlacingProjections.Cells(cells),
      ["ports"] = new JArray(
        aim.Ports.Select(port => new JObject
        {
          ["abs"] = PlacingProjections.Cell(port.Cell),
          ["face"] = port.Face.Code,
          ["joined"] = port.Joined,
        })
      ),
    };
    if (aim.Reason != null)
      drawn["line"] = Lang.Get(aim.Reason);
    return drawn;
  }
#endif

  public void OnRenderFrame(float deltaTime, EnumRenderStage stage) {
    IClientPlayer? player = capi.World.Player;
    if (!Holds(player)) {
      _aim = null;
      _hud?.Hide();
      return;
    }
    if (_aim is not { } aim) {
      _hud?.Hide();
      return;
    }
    if (aim.Reason != null) {
      _hud ??= new HandAssemblyHudDialog(capi, "exlib-megablock-hud");
      _hud.Show(Lang.Get(aim.Reason));
    } else
      _hud?.Hide();

    _drawing ??= new ProjectionDrawing(capi);
    Vec3d camera = player!.Entity.CameraPos;
    double x = aim.Cell.X - camera.X;
    double y = aim.Cell.Y - camera.Y;
    double z = aim.Cell.Z - camera.Z;
    IShaderProgram? previous = capi.Render.CurrentActiveShader;
    previous?.Stop();
    IStandardShaderProgram shader = _drawing.Begin(aim.Cell);

    foreach (
      IGrouping<BlockPos, PreviewPort> cell in aim.Ports.GroupBy(port =>
        port.Cell
      )
    )
      _drawing.DrawRings(
        shader,
        cell.Select(port => (port.Face, !port.Joined)),
        cell.Key.X - camera.X,
        cell.Key.Y - camera.Y,
        cell.Key.Z - camera.Z
      );
    _drawing.DrawProjected(
      shader,
      aim.Mesh is { } mesh ? _drawing.Ghost(mesh) : _drawing.Ghost(aim.Placed),
      HandAssemblyClient.GhostColor(
        aim.Placed.GetColor(capi, aim.Cell),
        aim.Refused
      ),
      x,
      y,
      z
    );

    shader.Stop();
    previous?.Use();
  }

  public void Dispose() {
    _drawing?.Dispose();
    _hud?.Dispose();
  }
}
