#if GAME_GE_1_22
using System;
using System.IO;
using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Blocks;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests.Setups;

/// <summary>How a <c>complete</c> pays a stage that opens a port a fixed shaft already stands against.</summary>
[Collection("Setups")]
public class SetupCompleteKeyTests
{
  private static readonly string[] Axis = ["ns", "we", "ud"];

  private sealed class LatchedPort : BEBehaviorNetworkMember
  {
    public LatchedPort(BlockEntity be)
      : base(be)
    {
      NetworkType = "test";
    }

    public override bool HasConnectorAt(
      IBlockAccessor world,
      BlockPos pos,
      BlockFacing face
    ) =>
      face == BlockFacing.WEST
      && Blockentity.GetBehavior<ExRightClickConstructable>()
        is { CurrentCompletedStage: >= 1 };

    public override bool DrawnConnectorAt(
      IBlockAccessor world,
      BlockPos pos,
      BlockFacing face
    ) => face == BlockFacing.WEST;
  }

  private static SetupScene Build(int keys) =>
    SetupScene.Build(
      SetupFile.Parse(
        "{\"setup\": \"t\", \"description\": \"d\", \"mods\": [\"setupbare\"], \"steps\": ["
          + "{\"place\": {\"id\": \"host\", \"code\": \"setupbare:barehost\", \"at\": [0, 0, 0]}}"
          + "], \"seconds\": 10, \"record\": {}, \"pack\": {\"scope\": \"all\", \"gathered\": "
          + "{\"setupbare:barehost\": 1, \"game:stick\": 2, \"game:key\": "
          + keys
          + "}}}",
        "t.json"
      ),
      [
        Path.Combine(
          RepoPaths.Root,
          "tests",
          "ExpandedLib.Tests",
          "Setups",
          "Fixtures",
          "SetupBare"
        ),
      ],
      w =>
      {
        w.RegisterItem("game:stick");
        w.RegisterItem("game:key");
      },
      w =>
        w.RegisterClass(
            "ExRightClickConstructable",
            typeof(ExRightClickConstructable)
          )
          .RegisterClass(
            "BlockEntityInteract",
            typeof(Vintagestory.GameContent.BlockBehaviorBlockEntityInteract)
          )
          .RegisterClass("SetupBareBlock", typeof(SetupBareBlock))
          .RegisterClass("SetupFitFrame", typeof(SetupFitFrame))
    );

  private static BEBehaviorAssembled Shaft(SetupScene scene, BlockPos at)
  {
    TestWorld world = scene.World;
    world.RegisterNetwork("test", sys => new StubNetwork(sys));
    TestNetworkBlock[] family = TestNetworkBlock.Family(
      "test",
      "test:shaft",
      "Axis",
      Axis
    );
    foreach (TestNetworkBlock block in family)
    {
      block.Attributes = new JsonObject(
        JToken.Parse(
          """{"handAssembly":{"tool":"test:wrench-*","fastener":"game:key","perJoint":2}}"""
        )
      );
      world.Register(block);
    }
    var entity = new OrientableNode
    {
      Orientation = "we",
      PossibleOrientations = Axis,
    };
    var record = new BEBehaviorAssembled(entity) { Fixed = true };
    entity.Behaviors.Add(record);
    world.Place(at, family.First(b => b.Orientation == "we"), entity);
    world.Initialize(entity);
    return record;
  }

  private static (BlockEntity Entity, BEBehaviorAssembled Shaft) Port(
    SetupScene scene
  )
  {
    BlockPos at = scene.PositionOf("host");
    BlockEntity entity = scene.World.GetBlockEntity(at)!;
    entity.Behaviors.Add(new LatchedPort(entity));
    entity
      .GetBehavior<ExRightClickConstructable>()!
      .Construction.Stages[1]
      .OpensPorts = true;
    return (entity, Shaft(scene, at.AddCopy(BlockFacing.WEST)));
  }

  // Fails when OwedKeys returns nothing: the click is then short of the key and builds no stage.
  [Fact]
  public void A_stage_that_opens_a_port_on_a_shaft_lays_the_shafts_key()
  {
    using SetupScene scene = Build(2);
    (BlockEntity entity, BEBehaviorAssembled shaft) = Port(scene);

    scene.CompleteConstruction(entity, entity.Pos, "steps[1]");

    Assert.True(entity.GetBehavior<ExRightClickConstructable>()!.IsComplete);
    Assert.Equal(2, shaft.FastenerAt(BlockFacing.EAST)?.StackSize);
  }

  // Fails when the keys are laid without being drawn from the pack.
  [Fact]
  public void A_pack_short_of_the_shafts_key_fails_the_step()
  {
    using SetupScene scene = Build(1);
    (BlockEntity entity, _) = Port(scene);

    var e = Assert.Throws<InvalidOperationException>(() =>
      scene.CompleteConstruction(entity, entity.Pos, "steps[1]")
    );

    Assert.Contains("game:key", e.Message);
  }
}
#endif
