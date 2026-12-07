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

/// <summary>Draws the held <see cref="IMegablockFootprint"/> block as it will stand, translucent at the placing cell, with a ring on each port. The held tick feeds it through <see cref="Update"/>; it draws only while its block is held.</summary>
internal sealed class MegablockShapePreview(ICoreClientAPI capi, Block block)
  : IRenderer
#if GAME_GE_1_22
    ,
    IPlacingProjection
#endif
{
  private ProjectionDrawing? _drawing;
  private HandAssemblyHudDialog? _hud;
  private ShapeAim? _aim;

  public double RenderOrder => HandAssemblyClient.Order;

  public int RenderRange => 24;

  /// <summary>Stores what <paramref name="player"/> aims at, for the next frame.</summary>
  internal void Update(IPlayer player) =>
    _aim = CollectibleBehaviorMegablockPreview.Aim(
      capi.World,
      block,
      player,
      player.CurrentBlockSelection
    );

  private bool Holds(IPlayer? player) =>
    ReferenceEquals(
      player?.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Collectible,
      block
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
      ["projection"] = "megablock",
      ["code"] = aim.Placed.Code?.ToString(),
      ["abs"] = PlacingProjections.Cell(aim.Cell),
      ["state"] = PlacingProjections.State(aim.Refused),
      ["cells"] = PlacingProjections.Cells(cells),
      ["ports"] = new JArray(
        aim.Ports.Select(port => new JObject
        {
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

    _drawing.DrawRings(
      shader,
      aim.Ports.Select(port => (port.Face, !port.Joined)),
      x,
      y,
      z
    );
    _drawing.DrawProjected(
      shader,
      _drawing.Ghost(aim.Placed),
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
