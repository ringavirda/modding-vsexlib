#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The outline of a hit control covers every box with its id across the principal and its linked
/// fillers, a body hit covers the one box hit, and a structure without a table is outlined as vanilla
/// does.</summary>
public class ControlOutlineTests
{
  private static readonly BlockPos PrincipalPos = new(10, 5, 10);

  private const string Controls = """
    [
      { "id": "valve", "kind": "valve" },
      { "id": "lever", "kind": "valve" },
      { "id": "hatch", "kind": "door" },
      { "id": "frame", "kind": "part" }
    ]
    """;

  private const string Frame =
    """{ "x1": 0.6, "y1": 0.5, "z1": 0.6, "x2": 0.9, "y2": 0.9, "z2": 0.9 }""";

  private static readonly string PartCell = $$"""
    "collisionBoxes": [{{Body}}],
    "selectionBoxes": [{{Body}}, {{Valve}}, {{Frame}}],
    "controls": [
      { "id": "valve", "box": {{Valve}} },
      { "id": "frame", "box": {{Frame}} }
    ]
    """;

  private const string Valve =
    """{ "x1": 0.1, "y1": 0.5, "z1": 0.1, "x2": 0.4, "y2": 0.9, "z2": 0.4 }""";
  private const string Body =
    """{ "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.5, "z2": 1 }""";

  private static readonly string Cell = $$"""
    "collisionBoxes": [{{Body}}],
    "selectionBoxes": [{{Body}}, {{Valve}}],
    "controls": [{ "id": "valve", "box": {{Valve}} }]
    """;

  private static readonly string Offsets = $$"""
    [
      { "x": 1, "y": 0, "z": 0, {{Cell}} },
      { "x": 2, "y": 0, "z": 0, {{Cell}} },
      { "x": 3, "y": 0, "z": 0, {{Cell}} },
      {
        "x": 0, "y": 1, "z": 0,
        "collisionBoxes": [{{Body}}],
        "doors": [{
          "control": "hatch",
          "shut": [{ "x1": 0.75, "y1": 0.5, "z1": 0, "x2": 1, "y2": 1, "z2": 1 }],
          "open": [{ "x1": 0, "y1": 0.5, "z1": 0.75, "x2": 1, "y2": 1, "z2": 1 }],
          "opening": [],
          "openCollides": false
        }]
      }
    ]
    """;

  private static readonly string StagedFrameCell = PartCell.Replace(
    Frame,
    Frame.Replace("\"z2\": 0.9", "\"z2\": 0.9, \"stage\": 2")
  );

  private static readonly string StagedPartOffsets = Offsets.Insert(
    Offsets.LastIndexOf(']'),
    $$""", { "x": 4, "y": 0, "z": 0, {{PartCell}} }, { "x": 5, "y": 0, "z": 0, {{StagedFrameCell}} }"""
  );

  private static readonly string PartOffsets = Offsets.Insert(
    Offsets.LastIndexOf(']'),
    $$""", { "x": 4, "y": 0, "z": 0, {{PartCell}} }, { "x": 5, "y": 0, "z": 0, {{PartCell}} }"""
  );

  private const string SplitCell = """
    {
      "x": 7, "y": 0, "z": 0,
      "collisionBoxes": [
        { "x1": 0, "y1": 0, "z1": 0, "x2": 0.5, "y2": 0.25, "z2": 1 },
        { "x1": 0.5, "y1": 0, "z1": 0, "x2": 1, "y2": 0.25, "z2": 1 }
      ],
      "controls": [{ "id": "valve", "box": { "x1": 0.1, "y1": 0.5, "z1": 0.1, "x2": 0.4, "y2": 0.9, "z2": 0.4 } }]
    }
    """;

  private static string LeverOffsets(string upperX2, string lowerY2) =>
    $$"""
      [
        {
          "x": 6, "y": 0, "z": 0,
          "selectionBoxes": [{ "x1": 0.1, "y1": 0.5, "z1": 0.1, "x2": 0.4, "y2": {{lowerY2}}, "z2": 0.4 }],
          "controls": [{ "id": "lever", "box": { "x1": 0.1, "y1": 0.5, "z1": 0.1, "x2": 0.4, "y2": {{lowerY2}}, "z2": 0.4 } }]
        },
        {
          "x": 6, "y": 1, "z": 0,
          "selectionBoxes": [{ "x1": 0.1, "y1": 0, "z1": 0.1, "x2": {{upperX2}}, "y2": 0.25, "z2": 0.4 }],
          "controls": [{ "id": "lever", "box": { "x1": 0.1, "y1": 0, "z1": 0.1, "x2": {{upperX2}}, "y2": 0.25, "z2": 0.4 } }]
        }
      ]
      """;

  #region Boxes

  // Fails when only the hit cell's boxes are collected.
  [Fact]
  public void A_control_hit_draws_its_boxes_in_every_cell()
  {
    var scene = new Scene();

    Cuboidf[] boxes = scene.Boxes(new BlockPos(11, 5, 10), "valve")!;

    Assert.Equal(
      [0.1f - 1f, 0.1f, 0.1f + 1f, 0.1f + 2f],
      boxes.Select(b => b.X1).OrderBy(x => x)
    );
    Assert.All(boxes, b => Assert.Equal(0.5f, b.Y1, 4));
  }

  // Fails when a body hit outlines every id-less box of the structure.
  [Fact]
  public void A_body_hit_draws_only_the_box_hit()
  {
    var scene = new Scene();

    Cuboidf box = Assert.Single(
      ControlOutline.Boxes(scene.Accessor, new BlockPos(11, 5, 10), null, 1)!
    );

    Assert.Equal(0f, box.X1, 4);
    Assert.Equal(1f, box.X2, 4);
    Assert.Equal(0.5f, box.Y2, 4);
  }

  // Fails when a body hit on a cell with no selection list outlines every collision box instead of the box hit.
  [Fact]
  public void A_body_hit_on_a_cell_with_no_selection_list_draws_that_collision_box()
  {
    var scene = new Scene(split: true);
    var cell = new BlockPos(17, 5, 10);
    Cuboidf[] selection = scene.Filler.GetSelectionBoxes(scene.Accessor, cell);
    Assert.Equal(3, selection.Length);

    Cuboidf box = Assert.Single(
      ControlOutline.Boxes(scene.Accessor, cell, null, 2)!
    );

    Assert.Equal(0.5f, box.X1, 4);
    Assert.Equal(1f, box.X2, 4);
    Assert.Equal(0.25f, box.Y2, 4);
  }

  // Fails when a part's whole outline holds a piece that does not stand yet at the built stage.
  [Fact]
  public void A_part_outline_holds_only_the_pieces_standing()
  {
    var scene = new Scene(stagedParts: true);
    var rcc = new ExRightClickConstructable(scene.Principal);
    scene.Principal.Behaviors.Add(rcc);
    void Build(int stage) =>
      ReflectionHelpers.SetField(
        rcc,
        "rcc",
        new ExRightClickConstruction
        {
          Stages =
          [
            .. Enumerable.Range(0, 4).Select(_ => new ExConstructionStage()),
          ],
          CurrentCompletedStage = stage,
        }
      );

    Build(1);
    Cuboidf[] early = ControlBoxes.BoxesOf(
      scene.Host,
      scene.Principal,
      "frame"
    );
    Build(2);
    Cuboidf[] late = ControlBoxes.BoxesOf(scene.Host, scene.Principal, "frame");

    Assert.Single(early);
    Assert.Equal(2, late.Length);
  }

  // Fails when the part check is removed: a part id then gathers its boxes in every cell.
  [Fact]
  public void A_part_hit_draws_exactly_the_box_hit()
  {
    var scene = new Scene(withParts: true);

    var cell = new BlockPos(14, 5, 10);
    Cuboidf[] own = scene.Filler.GetSelectionBoxes(scene.Accessor, cell);
    int index = System.Array.FindIndex(
      own,
      b => (b as CuboidfWithId)?.Id == "frame"
    );

    Cuboidf box = Assert.Single(
      ControlOutline.Boxes(scene.Accessor, cell, "frame", index)!
    );

    Assert.Equal(0.6f, box.X1, 4);
    Assert.Equal(0.9f, box.X2, 4);
    Assert.Equal(0.5f, box.Y1, 4);
  }

  // Fails when the part check is widened to every kind: a valve hit then draws only the box hit.
  [Fact]
  public void A_control_hit_with_an_index_still_draws_its_boxes_in_every_cell()
  {
    var scene = new Scene();

    Cuboidf[] boxes = ControlOutline.Boxes(
      scene.Accessor,
      new BlockPos(11, 5, 10),
      "valve",
      1
    )!;

    Assert.Equal(4, boxes.Length);
  }

  // Fails when the Merge call is removed from ControlOutline.Boxes.
  [Theory]
  [InlineData(16, 5, 0.5f, 1.25f)]
  [InlineData(16, 6, -0.5f, 0.25f)]
  public void A_control_hit_across_a_cell_face_draws_one_box(
    int x,
    int y,
    float y1,
    float y2
  )
  {
    var scene = new Scene(lever: LeverOffsets("0.4", "1"));

    Cuboidf box = Assert.Single(scene.Boxes(new BlockPos(x, y, 10), "lever")!);

    Assert.Equal(y1, box.Y1, 4);
    Assert.Equal(y2, box.Y2, 4);
    Assert.Equal(0.1f, box.X1, 4);
    Assert.Equal(0.4f, box.X2, 4);
  }

  // Fails when the two-axes equality check is removed from the join.
  [Fact]
  public void Boxes_that_differ_beside_the_face_stay_apart()
  {
    var scene = new Scene(lever: LeverOffsets("0.3", "1"));

    Cuboidf[] boxes = scene.Boxes(new BlockPos(16, 5, 10), "lever")!;

    Assert.Equal(2, boxes.Length);
  }

  // Fails when the touching check is removed from the join.
  [Fact]
  public void Boxes_with_a_gap_at_the_face_stay_apart()
  {
    var scene = new Scene(lever: LeverOffsets("0.4", "0.9"));

    Cuboidf[] boxes = scene.Boxes(new BlockPos(16, 5, 10), "lever")!;

    Assert.Equal(2, boxes.Length);
  }

  // Fails when the filler's principal is not compared with the structure's.
  [Fact]
  public void A_cell_not_linked_is_skipped()
  {
    var scene = new Scene();
    scene.Relink(new BlockPos(13, 5, 10), new BlockPos(20, 5, 20));

    Cuboidf[] boxes = scene.Boxes(PrincipalPos, null)!;

    Assert.Equal(4, boxes.Length);
    Assert.DoesNotContain(boxes, b => b.X1 > 2.5f);
  }

  // Fails when the principal's states are not passed to the box composition.
  [Fact]
  public void An_open_door_draws_its_open_leaf()
  {
    var scene = new Scene();
    scene.Principal.States["hatch"] = ControlState.Open;

    Cuboidf box = Assert.Single(scene.Boxes(PrincipalPos, "hatch")!);

    Assert.Equal(0.75f, box.Z1, 4);
    Assert.Equal(1f, box.Z2, 4);
    Assert.Equal(0f, box.X1, 4);
    Assert.Equal(1f, box.X2, 4);
  }

#if GAME_GE_1_22
  // Fails when a tracked control's boxes are not merged across the cells the box is clipped to.
  [Fact]
  public void A_tracked_control_is_outlined_as_one_box_at_its_pose()
  {
    using var scene = new TrackScene();
    scene.Entity.Pose = ("feed", 10f);

    Cuboidf box = Assert.Single(
      ControlOutline.Boxes(scene.Accessor, scene.Cell(1), "turret")!
    );

    Assert.Equal(0.75f, box.X1, 4);
    Assert.Equal(1.25f, box.X2, 4);
    Assert.Equal(0.125f, box.Y1, 4);
    Assert.Equal(0.625f, box.Y2, 4);
  }
#endif

  // Fails when a block without a table gets the whole-structure boxes, or the outline's width or colour leaves vanilla's.
  [Fact]
  public void No_table_draws_like_vanilla()
  {
    var scene = new Scene(withTable: false);
    var drawn = new List<Cuboidf>();
    var looks = new List<(float, Vec4f)>();

    Assert.Null(scene.Boxes(new BlockPos(11, 5, 10), null));
    ControlOutline.Render(
      scene.Filler,
      scene.Api,
      new BlockSelection { Position = new BlockPos(11, 5, 10) },
      (box, width, color) =>
      {
        drawn.Add(box);
        looks.Add((width, color));
      }
    );

    AssertVanillaLook(scene, new BlockPos(11, 5, 10), looks);
    Cuboidf[] own = scene.Filler.GetSelectionBoxes(
      scene.Accessor,
      new BlockPos(11, 5, 10)
    );
    Assert.Equal(own.Length, drawn.Count);
    Assert.Equal(own[0].X2, drawn[0].X2, 4);
  }

  // Fails when Render draws the hit cell instead of the boxes it was given, or the outline's width or colour leaves vanilla's.
  [Fact]
  public void Render_draws_every_cell_of_the_control()
  {
    var scene = new Scene();
    var drawn = new List<Cuboidf>();
    var looks = new List<(float, Vec4f)>();

    ControlOutline.Render(
      scene.Filler,
      scene.Api,
      new BlockSelection
      {
        Position = new BlockPos(11, 5, 10),
        SelectionBoxId = "valve",
      },
      (box, width, color) =>
      {
        drawn.Add(box);
        looks.Add((width, color));
      }
    );

    Assert.Equal(4, drawn.Count);
    AssertVanillaLook(scene, new BlockPos(11, 5, 10), looks);
  }

  // Fails when a body hit outlines every id-less box of the structure again.
  [Fact]
  public void Render_draws_only_the_body_box_that_was_hit()
  {
    var scene = new Scene();
    var drawn = new List<Cuboidf>();

    ControlOutline.Render(
      scene.Filler,
      scene.Api,
      new BlockSelection
      {
        Position = new BlockPos(12, 5, 10),
        SelectionBoxIndex = 1,
      },
      (box, width, color) => drawn.Add(box)
    );

    Cuboidf one = Assert.Single(drawn);
    Assert.Equal(0f, one.X1, 4);
    Assert.Equal(1f, one.X2, 4);
    Assert.Equal(0.5f, one.Y2, 4);
  }

  // Fails when a body hit with no such box in the cell draws the whole body instead of falling back.
  [Fact]
  public void A_body_hit_past_the_cells_boxes_falls_back_to_vanilla()
  {
    var scene = new Scene();

    Assert.Null(
      ControlOutline.Boxes(scene.Accessor, new BlockPos(12, 5, 10), null, 9)
    );
  }

  // Fails when the offset a placement leaves on the selection is ignored.
  [Theory]
  [InlineData(true, 4)]
  [InlineData(false, 5)]
  public void The_outline_is_drawn_at_the_offset_cell(bool offset, int y)
  {
    var sel = new BlockSelection
    {
      Position = new BlockPos(11, 5, 10),
      Face = BlockFacing.UP,
      DidOffset = offset,
    };

    Assert.Equal(new BlockPos(11, y, 10), ControlOutline.SelectedPos(sel));
  }

  #endregion

  #region Interface

  // Fails when the filler drops ICustomSelectionBoxRender.
  [Fact]
  public void The_filler_always_answers_the_renderer()
  {
    foreach (bool withTable in new[] { true, false })
    {
      var scene = new Scene(withTable);

      Assert.NotNull(
        scene.Filler.GetInterface<ICustomSelectionBoxRender>(
          Substitute.For<IWorldAccessor>(),
          null!
        )
      );
    }
  }

  // Fails when a block without a table answers the renderer.
  [Fact]
  public void A_node_and_a_megastructure_answer_with_a_table_and_null_without()
  {
    var world = Substitute.For<IWorldAccessor>();
    foreach (bool withTable in new[] { true, false })
    {
      Block mega = TestBlocks.Configure(new MegaBlock(), "test:mega", 50);
      Block node = TestBlocks.Configure(new PlainNode(), "test:node", 61);
      foreach (Block block in new[] { mega, node })
      {
        block.Attributes = new JsonObject(
          withTable
            ? new JObject { ["controls"] = JArray.Parse(Controls) }
            : new JObject()
        );
        Assert.Equal(
          withTable,
          block.GetInterface<ICustomSelectionBoxRender>(world, PrincipalPos)
            != null
        );
      }
    }
  }

  #endregion

  #region Fixture

  private static void AssertVanillaLook(
    Scene scene,
    BlockPos pos,
    List<(float Width, Vec4f Color)> looks
  )
  {
    Vec4f expected = scene.Filler.GetSelectionColor(scene.Api, pos);
    float thickness = (float)
      System
        .Type.GetType(
          "Vintagestory.Client.NoObf.ClientSettings, VintagestoryLib",
          throwOnError: true
        )!
        .GetProperty("Wireframethickness")!
        .GetValue(null)!;
    Assert.NotEmpty(looks);
    foreach ((float width, Vec4f color) in looks)
    {
      Assert.Equal(1.6f * thickness, width, 4);
      Assert.Equal(expected.R, color.R, 4);
      Assert.Equal(expected.G, color.G, 4);
      Assert.Equal(expected.B, color.B, 4);
      Assert.Equal(expected.A, color.A, 4);
    }
  }

  private sealed class Scene
  {
    public readonly MegaBlock Host;
    public readonly BlockStructureFiller Filler;
    public readonly StatesEntity Principal = new() { Pos = PrincipalPos };
    public readonly IBlockAccessor Accessor = Substitute.For<IBlockAccessor>();
    public readonly ICoreClientAPI Api = Substitute.For<ICoreClientAPI>();

    public Scene(
      bool withTable = true,
      bool withParts = false,
      string? lever = null,
      bool split = false,
      bool stagedParts = false
    )
    {
      Host = TestBlocks.Configure(
        new MegaBlock(),
        "test:mega",
        50,
        ("side", "north")
      );
      var attributes = new JObject
      {
        ["fillerOffsets"] = JArray.Parse(
          lever != null
            ? Offsets.Insert(
              Offsets.LastIndexOf(']'),
              "," + lever.Trim().TrimStart('[').TrimEnd(']')
            )
          : stagedParts ? StagedPartOffsets
          : withParts ? PartOffsets
          : split ? Offsets.Insert(Offsets.LastIndexOf(']'), "," + SplitCell)
          : Offsets
        ),
        ["principalCell"] = JObject.Parse("{" + Cell + "}"),
      };
      if (withTable)
        attributes["controls"] = JArray.Parse(Controls);
      Host.Attributes = new JsonObject(attributes);
      Host.CollisionBoxes = [new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f)];
      Host.SelectionBoxes = [new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f)];
      Filler = TestBlocks.Configure(
        new BlockStructureFiller(),
        "exlib:structurefiller",
        70
      );
      Filler.CollisionBoxes = [new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f)];
      Filler.SelectionBoxes = [new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f)];
      Principal.Block = Host;
      Accessor.GetBlock(PrincipalPos).Returns(Host);
      Accessor.GetBlockEntity(PrincipalPos).Returns(Principal);
      for (int x = 1; x <= 3; x++)
        Relink(PrincipalPos.AddCopy(x, 0, 0), PrincipalPos);
      Relink(PrincipalPos.AddCopy(0, 1, 0), PrincipalPos);
      if (withParts || stagedParts)
        for (int x = 4; x <= 5; x++)
          Relink(PrincipalPos.AddCopy(x, 0, 0), PrincipalPos);
      if (split)
        Relink(PrincipalPos.AddCopy(7, 0, 0), PrincipalPos);
      if (lever != null)
        for (int y = 0; y <= 1; y++)
          Relink(PrincipalPos.AddCopy(6, y, 0), PrincipalPos);
      Api.Side.Returns(EnumAppSide.Client);
      var world = Substitute.For<IClientWorldAccessor>();
      world.BlockAccessor.Returns(Accessor);
      Api.World.Returns(world);
      ((ICoreAPI)Api).World.Returns(world);
    }

    public void Relink(BlockPos cell, BlockPos principal)
    {
      Accessor.GetBlock(cell).Returns(Filler);
      Accessor
        .GetBlockEntity(cell)
        .Returns(
          new BlockEntityStructureFiller
          {
            Pos = cell,
            Block = Filler,
            Principal = principal.Copy(),
            CollisionBoxes = [new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f)],
          }
        );
    }

    public Cuboidf[]? Boxes(BlockPos hit, string? id) =>
      ControlOutline.Boxes(Accessor, hit, id);
  }

  private sealed class MegaBlock : BlockFilledMegastructure { }

  private sealed class PlainNode : BlockNetworkNode
  {
    public override string NetworkType => "test";

    public override Dictionary<string, string[]> AllowedOrientations { get; } =
      new() { { "straight", ["ns"] } };

    protected override string GetFallbackOrientation(string? type) => "ns";
  }

  private sealed class StatesEntity : BlockEntity, IControlStates
  {
    public readonly Dictionary<string, ControlState> States = [];

    public ControlState? StateOf(string controlId) =>
      States.TryGetValue(controlId, out ControlState state) ? state : null;
  }

  #endregion
}
#endif
