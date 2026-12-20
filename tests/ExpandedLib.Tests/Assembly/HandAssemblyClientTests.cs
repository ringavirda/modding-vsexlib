using System;
using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The client's pure parts: the line shown and which placement is shown.</summary>
public class HandAssemblyClientTests {
  private static string Echo(string key, object[] args) =>
    key + "[" + string.Join("|", args) + "]";

  #region The line

  // Fails when the joins, the open ends or the cost are left out of the line, or the joins lose their faces.
  [Fact]
  public void Hud_NamesJoinsOpenEndsAndCost() {
    string line = HandAssemblyHud.Line(
      Echo,
      3,
      4,
      "Tee",
      [("Pipe", BlockFacing.NORTH), ("Pipe", BlockFacing.SOUTH)],
      [BlockFacing.EAST],
      2,
      "Bolt bundle",
      37
    );

    Assert.Equal(
      "exlib:handassembly-hud-head[3|4|Tee] "
        + "exlib:handassembly-hud-joins[Pipe (N), Pipe (S)]; "
        + "exlib:handassembly-hud-open[E] | "
        + "exlib:handassembly-hud-cost[2|Bolt bundle|37]",
      line
    );
  }

  // Fails when a placement with no open end and no cost still carries an open or cost clause.
  [Fact]
  public void Hud_DropsOpenEndsAndCostWhenThereAreNone() {
    string line = HandAssemblyHud.Line(
      Echo,
      1,
      1,
      "Pipe",
      [],
      [],
      0,
      "Bolt bundle",
      0
    );

    Assert.Equal(
      "exlib:handassembly-hud-head[1|1|Pipe] exlib:handassembly-hud-nojoins[]",
      line
    );
  }

  #endregion

  // Fails when a packed code is looked up whole, so the line is keyed on the code with its arguments in it.
  [Fact]
  public void A_packed_failure_code_is_split_into_its_key_and_arguments() {
    (string key, object[] args) = HandAssemblyClient.Failure(
      "iiex-shaft-supports|1|2",
      ["x"]
    );

    Assert.Equal("iiex-shaft-supports", key);
    Assert.Equal(["1", "2", "x"], args);
  }

  #region Stepping

  // Fails when a step past the last placement does not return to the first.
  [Fact]
  public void Step_WrapsAfterLast() {
    var stepper = new HandAssemblyStepper();
    stepper.Retarget("a", ["ns", "we", "ne"]);

    Assert.Equal("we", stepper.Step());
    Assert.Equal("ne", stepper.Step());
    Assert.Equal("ns", stepper.Step());
    Assert.Equal(0, stepper.Index);
  }

  // Fails when a recompute of the same target resets the shown placement.
  [Fact]
  public void Step_KeepsShownCandidateWhileOffered() {
    var stepper = new HandAssemblyStepper();
    stepper.Retarget("a", ["ns", "we", "ne"]);
    stepper.Step();

    stepper.Retarget("a", ["ne", "we", "ns"]);

    Assert.Equal("we", stepper.Shown);
    Assert.Equal(1, stepper.Index);
  }

  // Fails when the shown placement is kept after it is no longer offered.
  [Fact]
  public void Step_ReturnsToFirstWhenShownIsNoLongerOffered() {
    var stepper = new HandAssemblyStepper();
    stepper.Retarget("a", ["ns", "we", "ne"]);
    stepper.Step();

    stepper.Retarget("a", ["ns", "ne"]);

    Assert.Equal("ns", stepper.Shown);
  }

  // Fails when a new target starts at the first placement although the shown one is still offered there.
  [Fact]
  public void Step_NewTargetKeepsShownWhileOffered() {
    var stepper = new HandAssemblyStepper();
    stepper.Retarget("a", ["ns", "we", "ne"]);
    stepper.Step();
    stepper.Step();

    stepper.Retarget("b", ["we", "ns", "ne"]);

    Assert.Equal("ne", stepper.Shown);
  }

  // Fails when a new target keeps the index of the old one.
  [Fact]
  public void Step_NewTargetStartsAtFirstWhenShownIsNotOffered() {
    var stepper = new HandAssemblyStepper();
    stepper.Retarget("a", ["ns", "we", "ne"]);
    stepper.Step();

    stepper.Retarget("b", ["ns", "ne"]);

    Assert.Equal("ns", stepper.Shown);
  }

  // Fails when a new target ignores the carried placement once the shown one is gone.
  [Fact]
  public void Step_NewTargetShowsTheCarriedPlacementWhenShownIsNotOffered() {
    var stepper = new HandAssemblyStepper();
    stepper.Retarget("a", ["ns", "nw"]);
    stepper.Step();

    stepper.Retarget("b", ["ne", "se"], carried: "se");

    Assert.Equal("se", stepper.Shown);
  }

  // Fails when the carried placement replaces a gone one at the same target.
  [Fact]
  public void Step_SameTargetIgnoresTheCarriedPlacement() {
    var stepper = new HandAssemblyStepper();
    stepper.Retarget("a", ["ns", "nw"]);
    stepper.Step();

    stepper.Retarget("a", ["ne", "se"], carried: "se");

    Assert.Equal("ne", stepper.Shown);
  }

  // Fails when an empty offer forgets the shown placement, so the offer that follows starts at the first.
  [Fact]
  public void Step_RestoresTheShownPlacementAfterAnEmptyOffer() {
    var stepper = new HandAssemblyStepper();
    stepper.Retarget("a", ["ns", "we", "ne"]);
    stepper.Step();
    stepper.Step();

    stepper.Retarget("a", []);
    stepper.Retarget("a", []);
    stepper.Retarget("a", ["ns", "we", "ne"]);

    Assert.Equal("ne", stepper.Shown);
  }

  // Fails when Forget leaves the shown placement to be restored.
  [Fact]
  public void Step_ForgetStartsTheNextOfferAtTheFirst() {
    var stepper = new HandAssemblyStepper();
    stepper.Retarget("a", ["ns", "we", "ne"]);
    stepper.Step();
    stepper.Retarget("a", []);

    stepper.Forget();
    stepper.Retarget("a", ["ns", "we", "ne"]);

    Assert.Equal("ns", stepper.Shown);
  }

  // Fails when a step with nothing offered returns a placement or throws.
  [Fact]
  public void Step_WithNothingOfferedShowsNothing() {
    var stepper = new HandAssemblyStepper();
    stepper.Retarget("a", []);

    Assert.Null(stepper.Step());
    Assert.Null(stepper.Shown);
  }

  #endregion

  #region Carrying the placement to another anchor

  private static AssemblyCandidate Bend(
    string token,
    string? turn = null,
    string part = "pipe"
  ) {
    Block block = TestBlocks.Configure(
      new Block(),
      $"test:{part}-{token}",
      1,
      ("orientation", token)
    );
    return new AssemblyCandidate(
      block,
      token,
      turn,
      [.. token.Select(c => BlockFacing.FromFirstLetter(c)!)],
      [],
      1
    );
  }

  // Fails when the arms are not turned with the anchor, or a half turn about the vertical turns up and down too.
  [Fact]
  public void Carried_TurnsTheArmsHalfWayWhenTheAnchorFacesTheOtherWay() {
    string? carried = HandAssemblyStepper.Carried(
      Bend("uw"),
      BlockFacing.WEST,
      BlockFacing.EAST,
      [Bend("de"), Bend("ue")]
    );

    Assert.Equal("test:pipe-ue", carried);
  }

  // Fails when a quarter turn sends the arm on the new anchor's face to the old anchor instead of its opposite.
  [Fact]
  public void Carried_TurnsTheArmsAQuarterWhenTheAnchorTurnsAQuarter() {
    string? carried = HandAssemblyStepper.Carried(
      Bend("nw"),
      BlockFacing.WEST,
      BlockFacing.NORTH,
      [Bend("nw"), Bend("ne")]
    );

    Assert.Equal("test:pipe-ne", carried);
  }

  // Fails when a turn about the vertical is taken for an anchor that went from up to down, which no one turn names.
  [Fact]
  public void Carried_GivesNothingWhenTheAnchorWentFromUpToDown() {
    Assert.Null(
      HandAssemblyStepper.Carried(
        Bend("nu"),
        BlockFacing.UP,
        BlockFacing.DOWN,
        [Bend("su"), Bend("nd")]
      )
    );
  }

  // Fails when a placement of another turn of the part is carried.
  [Fact]
  public void Carried_KeepsTheTurn() {
    Assert.Null(
      HandAssemblyStepper.Carried(
        Bend("nw", "u"),
        BlockFacing.WEST,
        BlockFacing.EAST,
        [Bend("se", "d")]
      )
    );
  }

  // Fails when a placement of another part with the turned arms is carried.
  [Fact]
  public void Carried_KeepsThePart() {
    Assert.Null(
      HandAssemblyStepper.Carried(
        Bend("nw"),
        BlockFacing.WEST,
        BlockFacing.EAST,
        [Bend("se", part: "valve")]
      )
    );
  }

  // Fails when a part with no arms carries any placement of the same part.
  [Fact]
  public void Carried_GivesNothingForAPartWithoutArms() {
    var plain = new AssemblyCandidate(
      TestBlocks.Configure(
        new Block(),
        "test:chair-n",
        1,
        ("orientation", "n")
      ),
      "n",
      null,
      [],
      [],
      0
    );
    var other = plain with {
      Block = TestBlocks.Configure(
        new Block(),
        "test:chair-s",
        2,
        ("orientation", "s")
      ),
      Token = "s",
    };

    Assert.Null(
      HandAssemblyStepper.Carried(
        plain,
        BlockFacing.WEST,
        BlockFacing.EAST,
        [other]
      )
    );
  }

  #endregion

  #region The ghost's mesh and stage

  // Fails when the ghost is drawn at an earlier stage or order than vanilla's after-OIT renderers.
  [Fact]
  public void Ghost_DrawsAfterOitAndAfterVanillasUsers() {
    Assert.Equal(EnumRenderStage.AfterOIT, HandAssemblyClient.Stage);
    Assert.True(HandAssemblyClient.Order > 0.7);
  }

#if GAME_GE_1_22
  private const string BarJson =
    "{\"textures\":{\"all\":\"t:block/x\"},\"elements\":[{\"name\":\"bar\",\"from\":[7,0,0],\"to\":[9,2,16],"
    + "\"faces\":{\"north\":{\"texture\":\"#all\",\"uv\":[0,0,2,2]},"
    + "\"south\":{\"texture\":\"#all\",\"uv\":[0,0,2,2]},"
    + "\"east\":{\"texture\":\"#all\",\"uv\":[0,0,16,2]},"
    + "\"west\":{\"texture\":\"#all\",\"uv\":[0,0,16,2]},"
    + "\"up\":{\"texture\":\"#all\",\"uv\":[0,0,2,16]},"
    + "\"down\":{\"texture\":\"#all\",\"uv\":[0,0,2,16]}}}]}";

  private static (ITesselatorAPI, Block) Bar(bool withInventoryShape)
  {
    ITesselatorAPI tesselator = DrawTesselator.OfShapeJson(BarJson);
    var block = new Block
    {
      Code = new AssetLocation("t:bar-east"),
      Shape = new CompositeShape
      {
        Base = new AssetLocation("t:block/bar"),
        rotateY = 90,
      },
    };
    if (withInventoryShape)
      block.ShapeInventory = new CompositeShape
      {
        Base = new AssetLocation("t:block/bar"),
      };
    return (tesselator, block);
  }

  private static (float X, float Z) Extent(MeshData mesh)
  {
    float[] xyz = mesh.xyz.Take(mesh.VerticesCount * 3).ToArray();
    float[] xs = xyz.Where((_, i) => i % 3 == 0).ToArray();
    float[] zs = xyz.Where((_, i) => i % 3 == 2).ToArray();
    return (xs.Max() - xs.Min(), zs.Max() - zs.Min());
  }

  // Fails when the ghost tessellates the inventory shape, which no variant rotates, instead of the world's shape.
  [Fact]
  public void GhostMesh_FollowsTheVariantRotationDespiteAnInventoryShape()
  {
    (ITesselatorAPI tesselator, Block block) = Bar(true);

    (float x, float z) = Extent(
      HandAssemblyClient.GhostMesh(tesselator, block)
    );

    Assert.True(x > z, $"x extent {x}, z extent {z}");
  }

  // Fails when the ghost loses the variant rotation on a block with no inventory shape.
  [Fact]
  public void GhostMesh_FollowsTheVariantRotationWithNoInventoryShape()
  {
    (ITesselatorAPI tesselator, Block block) = Bar(false);

    (float x, float z) = Extent(
      HandAssemblyClient.GhostMesh(tesselator, block)
    );

    Assert.True(x > z, $"x extent {x}, z extent {z}");
  }

  private static string Cube(string name, int x) =>
    "{\"name\":\""
    + name
    + "\",\"from\":["
    + x
    + ",0,0],\"to\":["
    + (x + 2)
    + ",2,2],"
    + "\"faces\":{\"north\":{\"texture\":\"#all\",\"uv\":[0,0,2,2]},"
    + "\"up\":{\"texture\":\"#all\",\"uv\":[0,0,2,2]}}}";

  private static (ITesselatorAPI, Block) Staged()
  {
    ITesselatorAPI tesselator = DrawTesselator.OfShapeJson(
      "{\"textures\":{\"all\":\"t:block/x\"},\"elements\":["
        + Cube("frame", 0)
        + ","
        + Cube("hat", 8)
        + "]}"
    );
    var block = new Block
    {
      Code = new AssetLocation("t:staged-north"),
      Shape = new CompositeShape
      {
        Base = new AssetLocation("t:block/staged"),
        SelectiveElements = ["frame/*"],
      },
      BlockEntityBehaviors =
      [
        new BlockEntityBehaviorType
        {
          Name = nameof(ExRightClickConstructable),
          properties = new JsonObject(
            JToken.Parse(
              "{\"stages\":[{\"addElements\":[\"frame\"]},{\"addElements\":[\"hat\"]}]}"
            )
          ),
        },
      ],
    };
    return (tesselator, block);
  }

  // Fails when the ghost of a staged block tessellates the block's own shape, the first stage's elements.
  [Fact]
  public void GhostMesh_OfAStagedBlockDrawsEveryStage()
  {
    (ITesselatorAPI tesselator, Block block) = Staged();

    MeshData ghost = HandAssemblyClient.GhostMesh(tesselator, block);
    tesselator.TesselateBlock(block, out MeshData first);

    Assert.Equal(8, first.VerticesCount);
    Assert.Equal(16, ghost.VerticesCount);
  }
#endif

  #endregion

  #region The projection colour

  // Fails when the ghost is tinted a fixed colour instead of the block's, or keeps another alpha.
  [Fact]
  public void Projection_GhostTakesTheBlocksOwnColourAt0x60() {
    Assert.Equal(
      ColorUtil.ColorFromRgba(10, 20, 30, 0x60),
      HandAssemblyClient.GhostColor(
        ColorUtil.ColorFromRgba(10, 20, 30, 255),
        false
      )
    );
  }

  // Fails when the tint reads the colour bytes in another order than the highlight does.
  [Fact]
  public void Projection_TintReadsTheHighlightByteOrder() {
    Vec4f t = ProjectionColors.Tint(ColorUtil.ColorFromRgba(10, 20, 30, 0x60));

    Assert.Equal(10 / 255f, t.R, 4);
    Assert.Equal(20 / 255f, t.G, 4);
    Assert.Equal(30 / 255f, t.B, 4);
    Assert.Equal(0x60 / 255f, t.A, 4);
  }

  // Fails when a short placement keeps the block's colour instead of the refused red.
  [Fact]
  public void Projection_ShortGhostIsRefused() {
    int block = ColorUtil.ColorFromRgba(71, 68, 69, 255);

    Assert.Equal(
      ProjectionColors.Refused,
      HandAssemblyClient.GhostColor(block, true)
    );
    Assert.NotEqual(
      ProjectionColors.Refused,
      HandAssemblyClient.GhostColor(block, false)
    );
  }

  // Fails when the CapRefusal check is removed from the cap ghost decision.
  [Theory]
  [InlineData(HandAssemblyServer.Occupied)]
  [InlineData(HandAssemblyServer.CapJoined)]
  [InlineData(HandAssemblyServer.CapClosed)]
  [InlineData(HandAssemblyServer.CapNoRoom)]
  public void CapGhost_IsNotDrawnForARefusedEnd(string refusal) =>
    Assert.False(HandAssemblyClient.ShowsCapGhost(refusal));

  // Fails when an end that takes a cap draws no ghost.
  [Fact]
  public void CapGhost_IsDrawnForAnEndWithNoRefusal() =>
    Assert.True(HandAssemblyClient.ShowsCapGhost(null));

  #endregion

  #region The marks

  // Fails when the ring leaves the flange rim, sits inside the cell or on the opposite face, or loses segments.
  [Theory]
  [InlineData("north")]
  [InlineData("east")]
  [InlineData("south")]
  [InlineData("west")]
  [InlineData("up")]
  [InlineData("down")]
  public void Marks_RingSpansTheFlangeRim(string face) {
    BlockFacing arm = BlockFacing.FromCode(face);
    MeshData m = HandAssemblyMarks.Ring(arm);
    Vec3i n = arm.Normali;
    float plane = n.X + n.Y + n.Z > 0 ? 1.005f : -0.005f;
    float min = float.MaxValue;
    float max = 0f;

    for (int i = 0; i < m.VerticesCount; i++) {
      float[] p = [m.xyz[3 * i], m.xyz[(3 * i) + 1], m.xyz[(3 * i) + 2]];
      int[] normal = [n.X, n.Y, n.Z];
      double radiusSquared = 0;
      for (int axis = 0; axis < 3; axis++) {
        if (normal[axis] != 0)
          Assert.Equal(plane, p[axis], 4);
        else
          radiusSquared += (p[axis] - 0.5) * (p[axis] - 0.5);
      }
      float radius = (float)Math.Sqrt(radiusSquared);
      min = Math.Min(min, radius);
      max = Math.Max(max, radius);
    }

    Assert.Equal(2.5f / 16f, min, 4);
    Assert.Equal(4f / 16f, max, 4);
    Assert.Equal(16 * 6, m.IndicesCount);
  }

  // Fails when the ring covers the bore.
  [Fact]
  public void Marks_BoreStaysClear() {
    foreach (BlockFacing arm in BlockFacing.ALLFACES) {
      MeshData m = HandAssemblyMarks.Ring(arm);
      Vec3i n = arm.Normali;
      float[] Radii(int i) {
        float[] p = [m.xyz[3 * i], m.xyz[(3 * i) + 1], m.xyz[(3 * i) + 2]];
        int[] normal = [n.X, n.Y, n.Z];
        double sum = 0;
        for (int axis = 0; axis < 3; axis++)
          if (normal[axis] == 0)
            sum += (p[axis] - 0.5) * (p[axis] - 0.5);
        return [p[0], p[1], p[2], (float)Math.Sqrt(sum)];
      }

      for (int i = 0; i < m.VerticesCount; i++)
        Assert.True(Radii(i)[3] >= (2.5f / 16f) - 1e-4f);

      for (int k = 0; k < HandAssemblyMarks.Segments; k++) {
        float[] a = Radii(2 * k);
        float[] b = Radii(2 * ((k + 1) % HandAssemblyMarks.Segments));
        float mx = (a[0] + b[0]) / 2f;
        float my = (a[1] + b[1]) / 2f;
        float mz = (a[2] + b[2]) / 2f;
        double sum = 0;
        float[] mid = [mx, my, mz];
        int[] normal = [n.X, n.Y, n.Z];
        for (int axis = 0; axis < 3; axis++)
          if (normal[axis] == 0)
            sum += (mid[axis] - 0.5) * (mid[axis] - 0.5);
        Assert.True(Math.Sqrt(sum) > 2f / 16f);
      }
    }
  }

  // Fails when a mark draws opaque.
  [Fact]
  public void Marks_AreSeeThrough() {
    Assert.Equal(0x60 / 255f, HandAssemblyMarks.Color(true).A, 4);
    Assert.Equal(0x60 / 255f, HandAssemblyMarks.Color(false).A, 4);
  }

  // Fails when the open and the joined colours are swapped.
  [Fact]
  public void Mark_OpenIsAmberJoinedIsGreen() {
    Vec4f open = HandAssemblyMarks.Color(true);
    Vec4f joined = HandAssemblyMarks.Color(false);

    Assert.True(open.R > open.G && open.G > open.B, "open is amber");
    Assert.True(joined.G > joined.R && joined.G > joined.B, "joined is green");
  }

  #endregion

  #region The line's place

  // Fails when the line sits inside the held-item help, as at an offset of -140.
  [Theory]
  [InlineData(2)]
  [InlineData(3)]
  public void HudLine_ClearsTheHeldHelp(int helpLines) {
    double helpTop = 95 + 80 + ((helpLines - 1) * (25 + 8));

    Assert.True(
      -HandAssemblyHudDialog.BottomOffset(HandAssemblyHudDialog.HeldHelpLines)
        > helpTop
    );
    Assert.True(-HandAssemblyHudDialog.BottomOffset(helpLines) > helpTop);
  }

  #endregion

  // Fails when GhostModel ignores the frame.
  [Fact]
  public void The_ghost_stands_on_the_face_its_frame_names() {
    float[] m = HandAssemblyClient.GhostModel(
      3,
      -2,
      5,
      ExCellFrames.Turn(BlockFacing.SOUTH, BlockFacing.EAST)
    );

    Assert.Equal(1 + 3, m[0] * 0.5 + m[4] * 0.5 + m[8] * 1 + m[12], 4);
    Assert.Equal(0.5 - 2, m[1] * 0.5 + m[5] * 0.5 + m[9] * 1 + m[13], 4);
    Assert.Equal(0.5 + 5, m[2] * 0.5 + m[6] * 0.5 + m[10] * 1 + m[14], 4);
  }

  // Fails when a ghost given no frame is still turned by a default one.
  [Fact]
  public void A_ghost_with_no_frame_is_the_plain_translation() {
    float[] m = HandAssemblyClient.GhostModel(3, -2, 5, null);

    Assert.Equal(3.5, m[0] * 0.5 + m[4] * 0.5 + m[8] * 1 + m[12], 4);
    Assert.Equal(-1.5, m[1] * 0.5 + m[5] * 0.5 + m[9] * 1 + m[13], 4);
    Assert.Equal(6, m[2] * 0.5 + m[6] * 0.5 + m[10] * 1 + m[14], 4);
  }

  #region The other lines

  // Fails when OtherLine returns the first source's value unskipped, so a source without a line hides the next.
  [Fact]
  public void Hud_OtherLineIsTheFirstSourceWithALine() {
    var system = new HandAssemblyModSystem();
    Assert.Null(system.OtherLine());

    system.AddLine(() => null);
    system.AddLine(() => "a");
    system.AddLine(() => "b");

    Assert.Equal("a", system.OtherLine());
  }

  // Fails when RemoveLine does nothing, so a removed source still shows its line.
  [Fact]
  public void Hud_RemovedSourceShowsNoLine() {
    var system = new HandAssemblyModSystem();
    Func<string?> source = () => "a";
    system.AddLine(source);
    system.RemoveLine(source);

    Assert.Null(system.OtherLine());
  }

  #endregion
}
