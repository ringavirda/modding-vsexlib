#if GAME_GE_1_22
using System.IO;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The facing law against a lipped slab drawn in four facings: by its own turned shape, by an entity
/// that turns its pooled mesh, and by entities that pool the north mesh unturned when placed, at a construction
/// stage, or in a state only the caller sets.</summary>
public class FacingLawTests
{
  private static readonly string DrawFixtures = Path.Combine(
    RepoPaths.Root,
    "tests",
    "ExpandedLib.Tests",
    "Harness",
    "Fixtures",
    "draw"
  );

  private static readonly System.Reflection.Assembly[] Exlib =
  [
    typeof(BlockStructureFiller).Assembly,
  ];

  private static void Prepare(TestWorld world)
  {
    world.ClientAssets("drawfix", DrawFixtures);
    world.RegisterClass("test-plain", typeof(PlainBe));
    world.RegisterClass("test-own", typeof(DrawsOwn));
    world.RegisterClass("test-nothing", typeof(PoolsNothing));
    world.RegisterClass("test-turns", typeof(PoolsTurned));
    world.RegisterClass("test-unturned", typeof(PoolsUnturned));
    world.RegisterClass("test-built", typeof(UnturnedWhenBuilt));
    world.RegisterClass("test-loaded", typeof(UnturnedWhenLoaded));
  }

  private static BlockLaws.Law Run(
    ExBlockDef def,
    System.Func<
      Block,
      System.Collections.Generic.IEnumerable<FacingLaw.State>
    >? states = null
  ) => FacingLaw.Run(BlockLaws.Stand([def], Exlib, Prepare), "test", states);

  private static ExBlockDef Lipped(string code, string entity) =>
    ExBlockDef
      .Create("test", code)
      .DrawType("json")
      .SideVariant()
      .ShapeByTypePerOrientation("drawfix:lip")
      .EntityClass(entity);

  #region Turned drawings pass

  // Fails when the law turns the north drawing the other way from the game's rotateY, or compares a facing's
  // drawing with the north one unturned.
  [Fact]
  [PlantedDefect(typeof(FacingLaw), nameof(FacingLaw.Run))]
  public void A_block_drawn_by_its_own_turned_shape_passes_in_every_facing()
  {
    BlockLaws.Law law = Run(Lipped("own", "test-own"));

    Assert.Empty(law.Findings);
    Assert.Equal(3, law.Cases);
    Assert.Equal(1, law.Blocks);
  }

  // Fails when the law's turn and MeshData.Rotate's disagree.
  [Fact]
  [PlantedDefect(typeof(FacingLaw), nameof(FacingLaw.Run))]
  public void An_entity_that_turns_its_pooled_mesh_by_its_side_passes()
  {
    BlockLaws.Law law = Run(Lipped("turns", "test-turns"));

    Assert.Empty(law.Findings);
    Assert.Equal(3, law.Cases);
  }

  #endregion

  #region Unturned drawings are findings

  // Fails when the law stops comparing the drawings, or names the north variant of a code whose base holds a
  // dash through CodeWithVariant, which drops the base's second part.
  [Fact]
  [PlantedDefect(typeof(FacingLaw), nameof(FacingLaw.Run))]
  public void An_entity_that_pools_the_north_mesh_unturned_is_a_finding_in_three_facings()
  {
    BlockLaws.Law law = Run(Lipped("unturned-slab", "test-unturned"));

    Assert.Equal(
      ["test:unturned-slab-e", "test:unturned-slab-s", "test:unturned-slab-w"],
      law.Findings.Select(BlockLaws.CodeOf)
    );
    Assert.All(
      law.Findings,
      f => Assert.Contains(" placed does not turn with its facing: ", f)
    );
    Assert.Contains(
      "where test:unturned-slab-n turned 270 degrees",
      law.Findings[0]
    );
  }

  // Fails when the law stops paying construction stages.
  [Fact]
  [PlantedDefect(typeof(FacingLaw), nameof(FacingLaw.Run))]
  public void An_entity_unturned_from_its_first_stage_is_a_finding_at_each_paid_stage()
  {
    BlockLaws.Law law = Run(
      Lipped("built", "test-built")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Require("game:plank-oak", 1))
            .Stage(s => s.Require("game:plank-oak", 2))
        )
    );

    Assert.Equal(
      [
        "test:built-e stage 1",
        "test:built-e stage 2",
        "test:built-s stage 1",
        "test:built-s stage 2",
        "test:built-w stage 1",
        "test:built-w stage 2",
      ],
      law.Findings.Select(f => f[..f.IndexOf(" does not turn")])
    );
    Assert.Equal(9, law.Cases);
  }

  // Fails when the law drops the caller's states, or sets one on an entity it does not draw.
  [Fact]
  [PlantedDefect(typeof(FacingLaw), nameof(FacingLaw.Run))]
  public void An_entity_unturned_only_in_a_state_the_caller_sets_is_a_finding_in_that_state()
  {
    BlockLaws.Law law = Run(
      Lipped("loaded", "test-loaded"),
      _ =>
        [
          new FacingLaw.State(
            "loaded",
            (_, entity) => ((UnturnedWhenLoaded)entity).Loaded = true
          ),
        ]
    );

    Assert.Equal(
      ["test:loaded-e loaded", "test:loaded-s loaded", "test:loaded-w loaded"],
      law.Findings.Select(f => f[..f.IndexOf(" does not turn")])
    );
    Assert.Equal(6, law.Cases);
  }

  #endregion

  #region No case

  // Fails when the law judges an entity that leaves the drawing to its block.
  [Fact]
  [PlantedDefect(typeof(FacingLaw), nameof(FacingLaw.Run))]
  public void An_entity_that_does_not_override_its_tesselation_is_no_case()
  {
    BlockLaws.Law law = Run(Lipped("plain", "test-plain"));

    Assert.Equal(0, law.Cases);
    Assert.Equal(0, law.Blocks);
  }

  // Fails when the law counts a state whose north variant draws nothing as compared.
  [Fact]
  [PlantedDefect(typeof(FacingLaw), nameof(FacingLaw.Run))]
  public void A_state_the_north_variant_draws_nothing_in_is_no_case()
  {
    BlockLaws.Law law = Run(Lipped("nothing", "test-nothing"));

    Assert.Empty(law.Findings);
    Assert.Equal(0, law.Cases);
  }

  #endregion

  private static MeshData North(BlockEntity entity, ITesselatorAPI tess)
  {
    tess.TesselateBlock(
      entity.Api.World.GetBlock(
        new AssetLocation(entity.Block.Code.ToString()[..^1] + "n")
      ),
      out MeshData mesh
    );
    return mesh;
  }

  private sealed class PlainBe : BlockEntity { }

  private sealed class PoolsNothing : BlockEntity
  {
    public override bool OnTesselation(
      ITerrainMeshPool mesher,
      ITesselatorAPI tessThreadTesselator
    ) => true;
  }

  private sealed class DrawsOwn : BlockEntity
  {
    public override bool OnTesselation(
      ITerrainMeshPool mesher,
      ITesselatorAPI tessThreadTesselator
    ) => false;
  }

  private sealed class PoolsTurned : BlockEntity
  {
    public override bool OnTesselation(
      ITerrainMeshPool mesher,
      ITesselatorAPI tessThreadTesselator
    )
    {
      mesher.AddMeshData(
        North(this, tessThreadTesselator)
          .Clone()
          .Rotate(
            new Vec3f(0.5f, 0.5f, 0.5f),
            0,
            ExOrientation.AngleFromSide(Block.Variant["side"])
              * GameMath.DEG2RAD,
            0
          )
      );
      return true;
    }
  }

  private sealed class PoolsUnturned : BlockEntity
  {
    public override bool OnTesselation(
      ITerrainMeshPool mesher,
      ITesselatorAPI tessThreadTesselator
    )
    {
      mesher.AddMeshData(North(this, tessThreadTesselator));
      return true;
    }
  }

  private sealed class UnturnedWhenBuilt : BlockEntity
  {
    public override bool OnTesselation(
      ITerrainMeshPool mesher,
      ITesselatorAPI tessThreadTesselator
    )
    {
      if (GetBehavior<ExRightClickConstructable>().CurrentCompletedStage < 1)
        return false;
      mesher.AddMeshData(North(this, tessThreadTesselator));
      return true;
    }
  }

  private sealed class UnturnedWhenLoaded : BlockEntity
  {
    public bool Loaded { get; set; }

    public override void ToTreeAttributes(
      Vintagestory.API.Datastructures.ITreeAttribute tree
    )
    {
      base.ToTreeAttributes(tree);
      tree.SetBool("loaded", Loaded);
    }

    public override void FromTreeAttributes(
      Vintagestory.API.Datastructures.ITreeAttribute tree,
      IWorldAccessor worldAccessForResolve
    )
    {
      base.FromTreeAttributes(tree, worldAccessForResolve);
      Loaded = tree.GetBool("loaded");
    }

    public override bool OnTesselation(
      ITerrainMeshPool mesher,
      ITesselatorAPI tessThreadTesselator
    )
    {
      if (!Loaded)
        return false;
      mesher.AddMeshData(North(this, tessThreadTesselator));
      return true;
    }
  }
}
#endif
