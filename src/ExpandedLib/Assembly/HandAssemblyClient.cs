using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using ExpandedLib.Machines;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
#if GAME_GE_1_22
using ExpandedLib.Recording;
#endif

namespace ExpandedLib.Assembling;

/// <summary>The client's side of hand assembly: hands the right button and each frame to a <see cref="HandAssemblyControl"/>, and shows the ghost and the line of the placement or the cap it shows.</summary>
internal sealed class HandAssemblyClient : IRenderer
#if GAME_GE_1_22
    , IPlacingProjection
#endif
{
  private const int RecomputeMs = 100;

  /// <summary>The stage the ghosts and rings draw at, on the composed scene.</summary>
  internal const EnumRenderStage Stage = EnumRenderStage.AfterOIT;

  /// <summary>The order within <see cref="Stage"/>; vanilla's own users run up to 0.7.</summary>
  internal const double Order = 0.9;

  private readonly ICoreClientAPI _capi;
  private readonly HandAssemblyControl _control;
  private readonly HandAssemblyHudDialog _hud;
  private readonly HandAssemblyCapGhost _capGhost = new();
  private readonly Dictionary<MeshData, MeshRef> _fitMeshes = [];
  private readonly ProjectionDrawing _drawing;

  private readonly Func<string?> _otherLine;
  private bool _hudShown;
  private (BlockPos At, IReadOnlyList<HandFitMesh> Parts)? _drawnFit;

  public HandAssemblyClient(
    ICoreClientAPI capi,
    IClientNetworkChannel channel,
    Func<string?> otherLine
  ) {
    _capi = capi;
    _otherLine = otherLine;
    _drawing = new ProjectionDrawing(capi);
    _control = new HandAssemblyControl(channel, Show);
    _hud = new HandAssemblyHudDialog(capi);
    capi.Input.InWorldAction += OnAction;
    capi.Event.RegisterGameTickListener(_ => Refresh(), RecomputeMs);
    capi.Event.RegisterRenderer(this, Stage, "handassembly");
    capi.Event.LeaveWorld += Clear;
#if GAME_GE_1_22
    PlacingProjections.Register(capi, this);
#endif
  }

#if GAME_GE_1_22
  public JObject? Drawn()
  {
    BlockPos? capAt = _control.CapAt;
    bool noCapMesh =
      capAt != null
      && _control.CapFace is { } face
      && _capGhost.HasNone(_capi.World.BlockAccessor.GetBlock(capAt), face);
    return Drawn(
      _control,
      _capi.World,
      noCapMesh,
      _drawnFit is { } fit && fit.At.Equals(_control.FitCell?.Principal)
        ? fit.Parts
        : null,
      Player?.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Collectible?.Code
    );
  }

  /// <summary>The <c>projection</c> entry fields of what <paramref name="control"/> has the client show: the cap
  /// ghost, the fit ghost or the ghost of the placement offered, or the refusal line shown in its place.</summary>
  /// <param name="control">The control; read only.</param>
  /// <param name="world">The world read.</param>
  /// <param name="noCapMesh">Whether the aimed cap's end is known to draw no ghost.</param>
  /// <param name="fitParts">The meshes last drawn for the aimed fit onto a cell; null when the block's default
  /// mesh is drawn or none was drawn yet.</param>
  /// <param name="held">The code of what the main hand holds; null when empty.</param>
  /// <returns>Null when no placing projection shows.</returns>
  internal static JObject? Drawn(
    HandAssemblyControl control,
    IWorldAccessor world,
    bool noCapMesh,
    IReadOnlyList<HandFitMesh>? fitParts,
    AssetLocation? held
  )
  {
    IBlockAccessor accessor = world.BlockAccessor;
    if (control.CapAt is { } capAt && control.CapFace is { } capFace)
    {
      var cap = Fields(
        "cap",
        accessor.GetBlock(capAt),
        capAt,
        control.CapRefusal,
        control.Short
      );
      cap["facing"] = capFace.Code;
      if (!ShowsCapGhost(control.CapRefusal) || noCapMesh)
        cap["ghost"] = false;
      return cap;
    }
    if (control.FitAt is { } fitAt)
    {
      HandFitAim.Cell? onCell = control.FitCell;
      if ((onCell?.PrincipalBlock ?? control.FitBlock) is not { } made)
        return null;
      var fit = Fields(
        "fit",
        made,
        onCell?.Principal ?? fitAt,
        control.FitRefusal,
        control.Short
      );
      if (onCell != null)
        fit["part"] = held?.ToString();
      if (onCell != null && fitParts != null)
        fit["parts"] = new JArray(fitParts.Select(PartFields));
      return fit;
    }
    if (control.Part is not { } part || control.Aim is not { } aim)
      return null;
    BlockPos cell = HandAssemblyTarget.Resolve(accessor, aim, part).Cell;
    if (control.Shown is not { } shown)
    {
      var none = Fields("assembly", part, cell, control.Refusal, false);
      none["state"] = PlacingProjections.State(true);
      if (control.RefusalFilter != null)
        none["filter"] = control.RefusalFilter;
      if (control.Refusal == null)
        none["line"] = Lang.Get(ExlibLang.HandassemblyHudNone);
      none["ghost"] = false;
      return none;
    }
    var offered = Fields("assembly", shown.Block, cell, null, control.Short);
    offered["arms"] = new JArray(shown.Arms.Select(arm => arm.Code));
    offered["open"] = new JArray(shown.OpenArms.Select(arm => arm.Code));
    return offered;
  }

  private static JObject Fields(
    string projection,
    Block block,
    BlockPos cell,
    string? refusal,
    bool isShort
  )
  {
    var fields = new JObject
    {
      ["projection"] = projection,
      ["code"] = block.Code?.ToString(),
      ["abs"] = PlacingProjections.Cell(cell),
      ["state"] = PlacingProjections.State(refusal != null, isShort),
    };
    if (refusal != null)
      fields["line"] = HandAssemblyServer.Line(null, refusal);
    return fields;
  }

  private static JObject PartFields(HandFitMesh part)
  {
    var fields = new JObject
    {
      ["place"] = new JArray(
        Rounded(part.Place.X),
        Rounded(part.Place.Y),
        Rounded(part.Place.Z)
      ),
    };
    if (part.Frame != null)
      fields["frame"] = new JArray(part.Frame.Select(v => Rounded(v)));
    return fields;
  }

  private static double Rounded(double value) => Math.Round(value, 3);
#endif

  public double RenderOrder => Order;

  public int RenderRange => 24;

  private IClientPlayer? Player => _capi.World.Player;

  private void OnAction(
    EnumEntityAction action,
    bool on,
    ref EnumHandling handled
  ) {
    if (action != EnumEntityAction.InWorldRightMouseDown || Player == null)
      return;
    if (!on) {
      _control.Release();
      return;
    }

    if (
      _control.Press(
        _capi.World,
        Player,
        Player.CurrentBlockSelection,
        Player.Entity.Controls.Sneak
      )
    )
      handled = EnumHandling.PreventDefault;
    Display();
  }

  private void Show(string code, params string[] args) {
    (string key, object[] formatArgs) = Failure(code, args);
    _capi.TriggerIngameError(
      this,
      key,
      Lang.Get("game:placefailure-" + key, formatArgs)
    );
  }

  /// <summary>The lang key and the arguments of a failure code that may carry its own arguments after <c>|</c>.</summary>
  /// <param name="code">The code, packed or not.</param>
  /// <param name="args">The arguments the refusal carried; they follow the packed ones.</param>
  internal static (string Key, object[] Args) Failure(
    string code,
    string[] args
  ) {
    (string key, string[] packed) = HandAssemblyServer.SplitFailure(code);
    return (key, [.. packed, .. args]);
  }

  /// <summary>Shows the refusal the server answered.</summary>
  public void ShowResult(AssemblyResult result) =>
    Show(result.Code, result.Args);

  private void Refresh() {
    IClientPlayer? player = Player;
    _control.Refresh(_capi.World, player, player?.CurrentBlockSelection);
    Display();
  }

  private void Display() {
    if (_control.CapFace != null)
      RebuildCap();
    else if (_control.KeyFace != null)
      RebuildKey();
    else if (_control.FitAt != null)
      RebuildFit();
    else if (
      _control.TakeOffLine(
        _capi.World,
        Player,
        (key, args) => Lang.Get(key, args)
      ) is { } takeOff
    )
      ShowHud(takeOff);
    else if (_control.Part == null || _control.Aim == null) {
      if (_otherLine() is { } other)
        ShowHud(other);
      else
        HideDisplay();
    } else
      Rebuild();
  }

  private void RebuildCap() {
    HandAssemblySpec spec = _control.CapSpec!;
    ItemStack? cap = Player?.InventoryManager.ActiveHotbarSlot.Itemstack;
    ShowHud(
      HandAssemblyHud.CapLine(
        (key, args) => Lang.Get(key, args),
        cap?.GetName() ?? "",
        _control.CapRefusal is { } refusal
          ? HandAssemblyServer.Line(null, refusal)
          : null,
        spec.PerJoint,
        HandAssemblyServer.FastenerName(_capi.World, spec.Fastener),
        ExCarried.Count(Player!, spec.Fastener)
      )
    );
  }

  private void RebuildKey() {
    HandAssemblySpec spec = _control.KeySpec!;
    ItemStack? key = Player?.InventoryManager.ActiveHotbarSlot.Itemstack;
    ShowHud(
      HandAssemblyHud.KeyLine(
        (text, args) => Lang.Get(text, args),
        key?.GetName() ?? "",
        spec.PerJoint,
        HandAssemblyServer.FastenerName(_capi.World, spec.Fastener),
        ExCarried.Count(Player!, spec.Fastener)
      )
    );
  }

  private void RebuildFit() {
    HandAssemblySpec spec = _control.FitSpec!;
    ItemStack? held = Player?.InventoryManager.ActiveHotbarSlot.Itemstack;
    HandFitPlan? plan = _control.FitCell?.Plan;
    ShowHud(
      HandAssemblyHud.FitLine(
        (key, args) => Lang.Get(key, args),
        plan != null
          ? held?.GetName() ?? ""
          : new ItemStack(_control.FitBlock!).GetName(),
        plan?.Fasteners ?? spec.PerFit,
        HandAssemblyServer.FastenerName(_capi.World, spec.Fastener),
        ExCarried.Count(Player!, spec.Fastener),
        plan?.Companions.Select(c =>
            (HandAssemblyServer.ItemName(_capi.World, c.Code, null), c.Count)
          )
          .ToList(),
        _control.FitRefusal is { } refusal
          ? HandAssemblyServer.Line(null, refusal)
          : null
      )
    );
  }

  private void Rebuild() {
    AssemblyCandidate? shown = _control.Shown;
    BlockSelection? aim = _control.Aim;
    HandAssemblySpec? spec = _control.Spec;
    if (shown == null || aim == null || spec == null) {
      ShowHud(
        _control.Refusal is { } refusal
          ? HandAssemblyServer.Line(null, refusal)
          : Lang.Get(ExlibLang.HandassemblyHudNone)
      );
      return;
    }

    IBlockAccessor world = _capi.World.BlockAccessor;
    HandAssemblyTarget target = HandAssemblyTarget.Resolve(
      world,
      aim,
      _control.Part!
    );
    var joins = new List<(string, BlockFacing)>();
    foreach (BlockFacing arm in shown.Arms) {
      if (shown.OpenArms.Contains(arm))
        continue;
      BlockPos across = target.Cell.AddCopy(arm);
      joins.Add(
        (world.GetBlock(across).GetPlacedBlockName(_capi.World, across), arm)
      );
    }

    int cost = shown.Joints * spec.PerJoint;
    ShowHud(
      HandAssemblyHud.Line(
        (key, args) => Lang.Get(key, args),
        _control.Index + 1,
        _control.Count,
        new ItemStack(shown.Block).GetName(),
        joins,
        shown.OpenArms,
        cost,
        cost > 0
          ? HandAssemblyServer.FastenerName(_capi.World, spec.Fastener)
          : "",
        cost > 0 ? ExCarried.Count(Player!, spec.Fastener) : 0
      )
    );
  }

  private void ShowHud(string line) {
    _hud.Show(line);
    _hudShown = true;
  }

  private void Clear() {
    _control.Release();
    HideDisplay();
  }

  private void HideDisplay() {
    if (_hudShown)
      _hud.Hide();
    _hudShown = false;
  }

  public void OnRenderFrame(float deltaTime, EnumRenderStage stage) {
    if (Player?.Entity is not { } entity)
      return;
    _control.Frame(_capi.Input.InWorldMouseButton.Right);
    if (_control.CapFace != null)
      DrawCapGhost(entity);
    else if (_control.FitAt != null)
      DrawFitGhost(entity);
    else
      DrawGhost(entity);
  }

  /// <summary>The colour of the ghost: red when <paramref name="isShort"/>, else <paramref name="blockColor"/> at the projection's alpha.</summary>
  /// <param name="blockColor">The shown block's colour as <c>Block.GetColor</c> returns it.</param>
  /// <param name="isShort">True when the tool or the fasteners fall short, <see cref="HandAssemblyControl.Short"/>.</param>
  internal static int GhostColor(int blockColor, bool isShort) =>
    isShort ? ProjectionColors.Refused : ProjectionColors.Of(blockColor);

  /// <summary>Whether a cap ghost is drawn: only for an end that takes a cap, so one whose refusal is not the cost shows none.</summary>
  /// <param name="capRefusal">The aimed end's refusal, <see cref="HandAssemblyControl.CapRefusal"/>; null when it takes a cap.</param>
  internal static bool ShowsCapGhost(string? capRefusal) => capRefusal == null;

  private void DrawCapGhost(EntityPlayer entity) {
    if (
      !ShowsCapGhost(_control.CapRefusal)
      || _control.CapAt is not { } cell
      || _control.CapFace is not { } face
      || _capGhost.Of(_capi, _capi.World.BlockAccessor.GetBlock(cell), face)
        is not { } ghost
    )
      return;
    Block piece = _capi.World.BlockAccessor.GetBlock(cell);
    Vec3d camera = entity.CameraPos;
    IShaderProgram? previous = _capi.Render.CurrentActiveShader;
    previous?.Stop();
    IStandardShaderProgram shader = _drawing.Begin(cell);
    _drawing.DrawProjected(
      shader,
      ghost,
      GhostColor(piece.GetColor(_capi, cell), _control.Short),
      cell.X - camera.X,
      cell.Y - camera.Y,
      cell.Z - camera.Z
    );
    shader.Stop();
    previous?.Use();
  }

  private void DrawFitGhost(EntityPlayer entity) {
    if (_control.FitAt is not { } cell)
      return;
    Vec3d camera = entity.CameraPos;
    if (_control.FitCell is { } aim) {
      ItemStack? held = Player?.InventoryManager.ActiveHotbarSlot.Itemstack;
      IReadOnlyList<HandFitMesh>? meshes =
        held == null ? null : HandAssemblyFitGhost.Of(_capi, aim, held);
      DrawCellFit(camera, aim, meshes);
      return;
    }
    if (_control.FitBlock is not { } made)
      return;
    IShaderProgram? previous = _capi.Render.CurrentActiveShader;
    previous?.Stop();
    IStandardShaderProgram shader = _drawing.Begin(cell);
    _drawing.DrawProjected(
      shader,
      _capi.TesselatorManager.GetDefaultBlockMeshRef(made),
      GhostColor(made.GetColor(_capi, cell), _control.Short),
      cell.X - camera.X,
      cell.Y - camera.Y,
      cell.Z - camera.Z
    );
    shader.Stop();
    previous?.Use();
  }

  private void DrawCellFit(
    Vec3d camera,
    HandFitAim.Cell aim,
    IReadOnlyList<HandFitMesh>? meshes
  ) {
    BlockPos at = aim.Principal;
    _drawnFit = meshes == null ? null : (at, meshes);
    int color = GhostColor(
      aim.PrincipalBlock.GetColor(_capi, at),
      _control.Short
    );
    IShaderProgram? previous = _capi.Render.CurrentActiveShader;
    previous?.Stop();
    IStandardShaderProgram shader = _drawing.Begin(at);
    if (meshes == null)
      _drawing.DrawProjected(
        shader,
        _capi.TesselatorManager.GetDefaultBlockMeshRef(aim.PrincipalBlock),
        color,
        at.X - camera.X,
        at.Y - camera.Y,
        at.Z - camera.Z
      );
    else {
      var used = new HashSet<MeshData>();
      foreach (HandFitMesh part in meshes) {
        used.Add(part.Mesh);
        if (!_fitMeshes.TryGetValue(part.Mesh, out MeshRef? uploaded))
          _fitMeshes[part.Mesh] = uploaded = _capi.Render.UploadMesh(part.Mesh);
        _drawing.DrawProjected(
          shader,
          [uploaded],
          color,
          at.X - camera.X + part.Place.X,
          at.Y - camera.Y + part.Place.Y,
          at.Z - camera.Z + part.Place.Z,
          part.Frame
        );
      }
      foreach (
        MeshData stale in _fitMeshes.Keys.Where(k => !used.Contains(k)).ToList()
      ) {
        _fitMeshes[stale].Dispose();
        _fitMeshes.Remove(stale);
      }
    }
    shader.Stop();
    previous?.Use();
  }

  /// <summary>The model matrix of a fit ghost.</summary>
  /// <param name="x">Cell corner plus place, minus camera, in blocks.</param>
  /// <param name="y">As <paramref name="x"/>.</param>
  /// <param name="z">As <paramref name="x"/>.</param>
  /// <param name="frame">A frame as <see cref="HandFitMesh.Frame"/> reads it; null for the translation alone.</param>
  /// <returns>T(x, y, z) * T(0.5) * frame * T(-0.5), or T(x, y, z) for no frame.</returns>
  internal static float[] GhostModel(
    double x,
    double y,
    double z,
    float[]? frame
  ) {
    float[] model = new Matrixf().Identity().Translate(x, y, z).Values;
    if (frame != null) {
      Mat4f.Translate(model, model, 0.5f, 0.5f, 0.5f);
      Mat4f.Multiply(model, model, frame);
      Mat4f.Translate(model, model, -0.5f, -0.5f, -0.5f);
    }
    return model;
  }

  /// <summary>The mesh of <paramref name="block"/> as the world draws it: <c>block.Shape</c> with the variant's rotation, never <c>ShapeInventory</c>. A block with construction stages draws the elements of every stage, the finished look.</summary>
  internal static MeshData GhostMesh(ITesselatorAPI tesselator, Block block) {
    if (
      BlockLayouts.FillStages(
        block,
        block
          .BlockEntityBehaviors?.FirstOrDefault(b =>
            b.Name == nameof(ExRightClickConstructable)
          )
          ?.properties?["stages"].AsObject<ExConstructionStage[]>(null)
      )
        is { Length: > 0 } stages
      && block.Shape?.Base != null
    ) {
      tesselator.TesselateShape(
        "block",
        block.Code,
        block.Shape,
        out MeshData finished,
        tesselator.GetTextureSource(block),
        block.VertexFlags?.GlowLevel ?? 0,
        quantityElements: block.Shape.QuantityElements,
        selectiveElements: ExRightClickConstruction.ShapeElementsThrough(
          stages,
          stages.Length - 1
        )
      );
      return finished;
    }
    tesselator.TesselateBlock(block, out MeshData mesh);
    return mesh;
  }

  private void DrawGhost(EntityPlayer entity) {
    if (
      _control.Shown is not { } shown
      || _control.Aim is not { } aim
      || _control.Part is not { } part
    )
      return;

    BlockPos cell = HandAssemblyTarget
      .Resolve(_capi.World.BlockAccessor, aim, part)
      .Cell;
    Vec3d camera = entity.CameraPos;
    double x = cell.X - camera.X;
    double y = cell.Y - camera.Y;
    double z = cell.Z - camera.Z;
    IShaderProgram? previous = _capi.Render.CurrentActiveShader;
    previous?.Stop();
    IStandardShaderProgram shader = _drawing.Begin(cell);

    _drawing.DrawRings(
      shader,
      shown.Arms.Select(arm => (arm, shown.OpenArms.Contains(arm))),
      x,
      y,
      z
    );
    _drawing.DrawProjected(
      shader,
      _drawing.Ghost(shown.Block),
      GhostColor(shown.Block.GetColor(_capi, cell), _control.Short),
      x,
      y,
      z
    );

    shader.Stop();
    previous?.Use();
  }

  public void Dispose() {
    _capi.Event.UnregisterRenderer(this, Stage);
    _drawing.Dispose();
    _capGhost.Dispose();
    foreach (MeshRef uploaded in _fitMeshes.Values)
      uploaded.Dispose();
    _fitMeshes.Clear();
    _hud.Dispose();
  }
}
