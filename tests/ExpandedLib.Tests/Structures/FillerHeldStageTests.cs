#if GAME_GE_1_22
using System;
using ExpandedLib.Blocks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A click with a block in hand on a filler cell goes to the principal's construction when the next stage
/// takes that block and names no tool, and is left to the engine otherwise.</summary>
public class FillerHeldStageTests
{
  private static readonly BlockPos PrincipalPos = new(10, 5, 10);
  private static readonly BlockPos CellPos = new(11, 5, 10);

  private sealed class StubBlockEntity : BlockEntity;

  private sealed class RecordingBlock : Block
  {
    public int Starts;

    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    )
    {
      Starts++;
      return true;
    }
  }

  private sealed class Scene : IDisposable
  {
    public readonly TestWorld World = new();
    public readonly TestPlayer Player;
    public readonly RecordingBlock Principal = new();
    public readonly ExRightClickConstructable Construction;
    public readonly Block Sand = Variant(
      "game:sand-andesite",
      7001,
      "andesite"
    );
    public readonly Block Gravel = Variant(
      "game:gravel-andesite",
      7002,
      "andesite"
    );

    public Scene(
      System.Func<
        Definitions.ConstructionStages,
        Definitions.ConstructionStages
      > stages,
      int paid = 1
    )
    {
      TestBlocks.Configure(Principal, "test:station", 7000);
      World.Register(Sand).Register(Gravel);
      var entity = new StubBlockEntity { Block = Principal };
      Construction = new ExRightClickConstructable(entity);
      entity.Behaviors.Add(Construction);
      World.Place(PrincipalPos, Principal, entity);
      Construction.Initialize(
        World.Api,
        new JsonObject(stages(new Definitions.ConstructionStages()).Build())
      );
      Construction.Construction.CurrentCompletedStage = paid - 1;
      World.PlaceFiller(CellPos, null, PrincipalPos);
      Player = World.Player();
      Player.GameMode = EnumGameMode.Survival;
    }

    public bool Click(Block held)
    {
      Player.Hold(new ItemStack(held, 4));
      return World.Filler.OnBlockInteractStart(
        World.World,
        Player.Player,
        new BlockSelection { Position = CellPos.Copy(), Face = BlockFacing.UP }
      );
    }

    public void Dispose() => World.Dispose();
  }

  private static Block Variant(string code, int id, string rock) =>
    TestBlocks.Configure(new Block(), code, id, ("rock", rock));

  private static Definitions.ConstructionStages Literal(
    Definitions.ConstructionStages s
  ) =>
    s.Stage(_ => { })
      .Stage(t => t.Require("game:sand-andesite", 3, type: "block"));

  private static Definitions.ConstructionStages Wild(
    Definitions.ConstructionStages s
  ) =>
    s.Stage(_ => { })
      .Stage(t =>
        t.Require("game:sand-*", 3, type: "block", storeWildCard: "rock")
      );

  private static Definitions.ConstructionStages Placeholder(
    Definitions.ConstructionStages s
  ) =>
    s.Stage(_ => { })
      .Stage(t =>
        t.Require("game:sand-*", 3, type: "block", storeWildCard: "rock")
      )
      .Stage(t => t.Require("game:gravel-{rock}", 2, type: "block"));

  // Fails when the filler leaves a held block to the engine without asking the stage: the click then does nothing.
  [Fact]
  public void A_block_the_next_stage_names_goes_to_the_construction()
  {
    using var scene = new Scene(Literal);

    Assert.True(scene.Click(scene.Sand));

    Assert.Equal(1, scene.Principal.Starts);
  }

  // Fails when the check reads only a literal code: a wildcard stage that stores a variant then refuses its own block.
  [Fact]
  public void A_block_a_wildcard_stage_stores_goes_to_the_construction()
  {
    using var scene = new Scene(Wild);

    Assert.True(scene.Click(scene.Sand));

    Assert.Equal(1, scene.Principal.Starts);
  }

  // Fails when the stored wildcards are not filled into the stage's ingredient: {rock} then resolves to no block.
  [Fact]
  public void A_block_a_stage_names_by_a_stored_variant_goes_to_the_construction()
  {
    using var scene = new Scene(Placeholder, paid: 2);
    scene.Construction.Construction.StoredWildCards["rock"] = "andesite";

    Assert.True(scene.Click(scene.Gravel));

    Assert.Equal(1, scene.Principal.Starts);
  }

  // Fails when any held block is passed on: a block the stage does not take is then forwarded as well.
  [Theory]
  [InlineData("literal")]
  [InlineData("wild")]
  public void A_block_the_next_stage_does_not_take_stays_with_the_engine(
    string stages
  )
  {
    using var scene = new Scene(stages == "literal" ? Literal : Wild);

    scene.Click(scene.Gravel);

    Assert.Equal(0, scene.Principal.Starts);
  }

  // Fails when the tool the stage names is not read: a block then pays a stage that wants a tool in hand.
  [Fact]
  public void A_stage_that_names_a_tool_is_not_paid_by_a_held_block()
  {
    using var scene = new Scene(s =>
      s.Stage(_ => { })
        .Stage(t =>
          t.Tool("game:hammer-*")
            .Require("game:sand-andesite", 3, type: "block")
        )
    );

    scene.Click(scene.Sand);

    Assert.Equal(0, scene.Principal.Starts);
  }

  // Fails when a finished construction still takes the click: the held block is then forwarded after the last stage.
  [Fact]
  public void A_finished_construction_takes_no_held_block()
  {
    using var scene = new Scene(Literal);
    scene.Construction.Construction.CurrentCompletedStage = 1;

    scene.Click(scene.Sand);

    Assert.Equal(0, scene.Principal.Starts);
  }

  // Fails when the client's hand-assembly check ignores the stage: it then claims the click for a placement.
  [Fact]
  public void The_cell_reports_a_taken_block_to_hand_assembly()
  {
    using var scene = new Scene(Literal);
    scene.Player.Hold(new ItemStack(scene.Sand, 4));

    Assert.True(
      BlockStructureFiller.TakesHeld(
        scene.World.World,
        scene.Player.Player,
        CellPos
      )
    );
    scene.Player.Hold(new ItemStack(scene.Gravel, 4));
    Assert.False(
      BlockStructureFiller.TakesHeld(
        scene.World.World,
        scene.Player.Player,
        CellPos
      )
    );
  }
}
#endif
