using System;
using System.Collections.Generic;
using ExpandedLib.Assembling;
using ExpandedLib.Helpers;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>The belt a click would string, as <see cref="BeltProjection"/> draws it.</summary>
/// <param name="From">The pulley the strap starts at; the strap is built in its cell.</param>
/// <param name="To">The pulley the strap ends at.</param>
/// <param name="FromRim">The drawn rim radius of <paramref name="From"/>, in blocks; over zero.</param>
/// <param name="ToRim">The drawn rim radius of <paramref name="To"/>, in blocks; over zero.</param>
/// <param name="Crossed">True when the strap runs on the inner tangents.</param>
/// <param name="Refused">True when the click would refuse the belt; the strap then draws in the refused colour.</param>
public readonly record struct BeltStrap(
  BeltPulley From,
  BeltPulley To,
  float FromRim,
  float ToRim,
  bool Crossed,
  bool Refused
);

/// <summary>What a belt in hand with one end held shows: the held end's cell, the strap a click would string and the HUD line.</summary>
/// <param name="Held">The cell of the pulley holding the first end.</param>
/// <param name="Strap">The strap to draw; null when no pulley is aimed or none can be built.</param>
/// <param name="Line">The text for hand assembly's HUD line.</param>
public readonly record struct BeltAim(
  BlockPos Held,
  BeltStrap? Strap,
  string Line
);

/// <summary>Client renderer: draws <see cref="BeltAim.Strap"/>, marks <see cref="BeltAim.Held"/> and puts <see cref="BeltAim.Line"/> on hand assembly's HUD line.
/// <c>BeltProjection</c> draws, on the client, the belt a click would string between a held end and an aimed pulley, given as a <see cref="BeltAim"/>: the strap (<see cref="BeltStrap"/>) in the projection's joined colour or its refused one, the held end's cell marked, and the aim's line on hand assembly's HUD line.
/// Created and disposed by the mod's belt item on the client.</summary>
public sealed class BeltProjection : IRenderer, IDisposable {
  private const string HighlightKey = "exlib:beltheld";

  private readonly ICoreClientAPI _capi;
  private readonly System.Func<IClientPlayer, BeltAim?> _aim;
  private readonly System.Func<string?> _line;
  private readonly HandAssemblyModSystem? _hand;
  private readonly ProjectionDrawing _drawing;
  private readonly int _slot;
  private BeltAim? _current;
  private BeltStrap? _drawn;
  private MeshRef? _mesh;
  private IPlayer? _markedFor;
  private BlockPos? _marked;

  /// <summary>Registers the renderer, reserves its highlight slot and adds its line to hand assembly's HUD.</summary>
  /// <param name="capi">The client API.</param>
  /// <param name="aim">Called each frame with the local player; returns what the belt in hand shows, or null when no belt with a held end is in the active slot.</param>
  public BeltProjection(
    ICoreClientAPI capi,
    System.Func<IClientPlayer, BeltAim?> aim
  ) {
    _capi = capi;
    _aim = aim;
    _drawing = new ProjectionDrawing(capi);
    _slot = ExHighlightSlots.Reserve(HighlightKey);
    _line = () => _current?.Line;
    _hand = capi.ModLoader.GetModSystem<HandAssemblyModSystem>();
    _hand?.AddLine(_line);
    capi.Event.RegisterRenderer(
      this,
      HandAssemblyClient.Stage,
      "exlib-beltprojection"
    );
  }

  /// <summary>Draws after vanilla's own users of the stage and with hand assembly's ghosts.</summary>
  public double RenderOrder => HandAssemblyClient.Order;

  /// <summary>The range in blocks the renderer is called within.</summary>
  public int RenderRange => 24;

  /// <summary>Asks for the aim, updates the held mark and draws the strap when one can be built.</summary>
  /// <param name="deltaTime">Seconds since the last frame.</param>
  /// <param name="stage">The stage being rendered.</param>
  public void OnRenderFrame(float deltaTime, EnumRenderStage stage) {
    IClientPlayer? player = _capi.World.Player;
    if (player?.Entity == null)
      return;
    _current = _aim(player);
    UpdateMark(player);
    if (_current is not { Strap: { } strap } || !Drawable(strap))
      return;

    if (_mesh == null || _drawn != strap) {
      _mesh?.Dispose();
      _mesh = _capi.Render.UploadMesh(Mesh(strap));
      _drawn = strap;
    }
    Vec3d camera = player.Entity.CameraPos;
    IShaderProgram? previous = _capi.Render.CurrentActiveShader;
    previous?.Stop();
    IStandardShaderProgram shader = _drawing.Begin(strap.From.Cell);
    _drawing.DrawFlat(
      shader,
      _mesh,
      Color(strap),
      strap.From.Cell.X - camera.X,
      strap.From.Cell.Y - camera.Y,
      strap.From.Cell.Z - camera.Z
    );
    shader.Stop();
    previous?.Use();
  }

  /// <summary>Unregisters the renderer, removes its HUD line source, clears the mark and frees the mesh.</summary>
  public void Dispose() {
    _capi.Event.UnregisterRenderer(this, HandAssemblyClient.Stage);
    _hand?.RemoveLine(_line);
    _current = null;
    UpdateMark(null);
    _mesh?.Dispose();
    _mesh = null;
    _drawing.Dispose();
  }

  private void UpdateMark(IPlayer? player) {
    BlockPos? held = _current?.Held;
    if (Equals(held, _marked))
      return;
    if (held == null || player == null) {
      if (_markedFor != null)
        _capi.World.HighlightBlocks(_markedFor, _slot, [], []);
      _marked = null;
      _markedFor = null;
      return;
    }
    (List<BlockPos> cells, List<int> colors) = Mark(_current!.Value);
    _capi.World.HighlightBlocks(player, _slot, cells, colors);
    _marked = held.Copy();
    _markedFor = player;
  }

  /// <summary>Whether <see cref="BeltMesh.Build"/> can build the strap: the pulleys turn about one axis, stand in one plane across it and are apart by more than their drawn rims.</summary>
  internal static bool Drawable(BeltStrap strap) {
    if (strap.From.Axis != strap.To.Axis)
      return false;
    Vec3i offset = Offset(strap);
    int along = Along(offset, strap.From.Axis);
    if (along != 0)
      return false;
    double distance = Math.Sqrt(
      (double)offset.X * offset.X
        + (double)offset.Y * offset.Y
        + (double)offset.Z * offset.Z
    );
    return distance > strap.FromRim + strap.ToRim;
  }

  /// <summary>The strap as <see cref="BeltMesh.Build"/> lays it, the origin at the cell of <see cref="BeltStrap.From"/>.</summary>
  internal static MeshData Mesh(BeltStrap strap) =>
    BeltMesh.Build(
      strap.From.Axis,
      Offset(strap),
      strap.FromRim,
      strap.ToRim,
      strap.Crossed
    );

  /// <summary>The colour the strap draws in.</summary>
  internal static int Color(BeltStrap strap) =>
    strap.Refused ? ProjectionColors.Refused : ProjectionColors.Joined;

  /// <summary>The cells and colours handed to the highlight: the held cell, marked.</summary>
  internal static (List<BlockPos> Cells, List<int> Colors) Mark(BeltAim aim) =>
    ([aim.Held.Copy()], [ProjectionColors.Marked(ProjectionColors.Joined)]);

  private static Vec3i Offset(BeltStrap strap) =>
    new(
      strap.To.Cell.X - strap.From.Cell.X,
      strap.To.Cell.Y - strap.From.Cell.Y,
      strap.To.Cell.Z - strap.From.Cell.Z
    );

  private static int Along(Vec3i offset, EnumAxis axis) =>
    axis switch {
      EnumAxis.X => offset.X,
      EnumAxis.Y => offset.Y,
      _ => offset.Z,
    };
}
