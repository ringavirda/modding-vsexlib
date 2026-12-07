#if GAME_GE_1_22
using System;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The empty cell law against small machines whose cells the plan leaves empty, and blocks
/// that answer a cell the plan leaves empty with a box.</summary>
public class EmptyCellLawTests
{
  private static readonly System.Reflection.Assembly[] Exlib =
  [
    typeof(BlockStructureFiller).Assembly,
  ];

  private static readonly Cuboidf Slab = new(0f, 0f, 0f, 1f, 0.5f, 1f);

  private static Cuboidf Full() => new(0f, 0f, 0f, 1f, 1f, 1f);

  private static void Prepare(TestWorld world)
  {
    world.RegisterClass("test-leakysel", typeof(LeakySelection));
    world.RegisterClass("test-leakycol", typeof(LeakyCollision));
    world.RegisterClass("test-leakypart", typeof(LeakyParticles));
    world.RegisterClass("test-declaredpart", typeof(DeclaredParticles));
  }

  private static BlockLaws.Law Run(params ExBlockDef[] defs) =>
    EmptyCellLaw.Run(BlockLaws.Stand(defs, Exlib, Prepare), "test");

  private static JObject Row(CellBoxes cell)
  {
    var row = new JObject();
    cell.WriteTo(row);
    return row;
  }

  /// <summary>A two-cell machine whose principal cell is <paramref name="principal"/>, beside a
  /// cell holding <paramref name="next"/>, or one with no row.</summary>
  private static ExBlockDef Frame(
    string code,
    CellBoxes principal,
    CellBoxes? next = null,
    string @class = "ExFilledMegastructure",
    bool attach = false
  ) =>
    ExBlockDef
      .Create("test", code)
      .Class(@class)
      .SideVariant()
      .FillerOffsets([
        next == null
          ? new FillerCellSpec(1, 0, 0, AllowAttach: attach)
          : new FillerCellSpec(
            1,
            0,
            0,
            AllowAttach: attach,
            CollisionBoxes: next.Collision,
            SelectionBoxes: next.Selection
          ),
      ])
      .Attribute("principalCell", Row(principal));

  // Fails when an empty row falls back to the full cube, or its faces answer solid.
  [Fact]
  [PlantedDefect(typeof(EmptyCellLaw), nameof(EmptyCellLaw.Run))]
  public void A_cell_whose_row_is_empty_is_left_alone()
  {
    BlockLaws.Law law = Run(
      Frame("hollow", new CellBoxes([Slab], [Slab]), new CellBoxes([], []))
    );

    Assert.Equal(1, law.Blocks);
    Assert.Equal(2, law.Cases);
    Assert.Empty(law.Findings);
  }

  // Fails when CanAttachBlockAt answers the base's true on the face a half-height cell does not
  // cover.
  [Fact]
  [PlantedDefect(typeof(EmptyCellLaw), nameof(EmptyCellLaw.Run))]
  public void A_half_height_cell_that_allows_attachment_is_no_surface_on_its_open_face()
  {
    BlockLaws.Law law = Run(
      Frame(
        "ledge",
        new CellBoxes([Full()], [Full()]),
        new CellBoxes([Slab], [Slab]),
        attach: true
      )
    );

    Assert.Empty(law.Findings);
  }

  // Fails when the law stops looking at a cell with no plan row, or the filler stops falling
  // back for one.
  [Fact]
  [PlantedDefect(typeof(EmptyCellLaw), nameof(EmptyCellLaw.Run))]
  public void A_cell_with_no_plan_row_keeps_its_fallback_box()
  {
    BlockLaws.Law law = Run(
      Frame("rowless", new CellBoxes([Full()], [Full()]))
    );

    Assert.Equal(2, law.Cases);
    Assert.Empty(law.Findings);
  }

  // Fails when the law stops comparing a row that declares no selection box with the selection.
  [Fact]
  [PlantedDefect(typeof(EmptyCellLaw), nameof(EmptyCellLaw.Run))]
  public void A_selection_box_where_the_row_declares_none_is_named()
  {
    BlockLaws.Law law = Run(
      Frame("leakysel", new CellBoxes([], []), null, "test-leakysel")
    );

    string finding = Assert.Single(law.Findings);
    Assert.StartsWith("test:leakysel", finding, StringComparison.Ordinal);
    Assert.Contains(
      "a selection box in its cell whose row declares none",
      finding
    );
  }

  // Fails when the law stops comparing a row that declares no collision box with the collision.
  [Fact]
  [PlantedDefect(typeof(EmptyCellLaw), nameof(EmptyCellLaw.Run))]
  public void A_collision_box_where_the_row_declares_none_is_named()
  {
    BlockLaws.Law law = Run(
      Frame("leakycol", new CellBoxes([], [Full()]), null, "test-leakycol")
    );

    Assert.Contains(
      law.Findings,
      f => f.Contains("a collision box in its cell whose row declares none")
    );
  }

  // Fails when particles are not compared with the collision, or a declared
  // particleCollisionBoxes does not excuse the difference.
  [Fact]
  [PlantedDefect(typeof(EmptyCellLaw), nameof(EmptyCellLaw.Run))]
  public void Particle_boxes_that_differ_from_the_collision_boxes_are_named_unless_declared()
  {
    BlockLaws.Law law = Run(
      Frame("plain", new CellBoxes([Full()], [Full()]), null, "test-leakypart"),
      Frame(
        "declared",
        new CellBoxes([Full()], [Full()]),
        null,
        "test-declaredpart"
      )
    );

    string finding = Assert.Single(
      law.Findings,
      f => f.Contains("particles", StringComparison.Ordinal)
    );
    Assert.StartsWith("test:plain", finding, StringComparison.Ordinal);
  }

  private sealed class LeakySelection : BlockFilledMegastructure
  {
    public override Cuboidf[] GetSelectionBoxes(
      IBlockAccessor blockAccessor,
      BlockPos pos
    ) => [Full()];
  }

  private sealed class LeakyCollision : BlockFilledMegastructure
  {
    public override Cuboidf[] GetCollisionBoxes(
      IBlockAccessor blockAccessor,
      BlockPos pos
    ) => [Full()];
  }

  private class LeakyParticles : BlockFilledMegastructure
  {
    public override Cuboidf[] GetParticleCollisionBoxes(
      IBlockAccessor blockAccessor,
      BlockPos pos
    ) => [new Cuboidf(0f, 0f, 0f, 1f, 0.5f, 1f)];
  }

  private sealed class DeclaredParticles : LeakyParticles
  {
    public override void OnLoaded(ICoreAPI api)
    {
      base.OnLoaded(api);
      ParticleCollisionBoxes = [new Cuboidf(0f, 0f, 0f, 1f, 0.5f, 1f)];
    }
  }
}
#endif
