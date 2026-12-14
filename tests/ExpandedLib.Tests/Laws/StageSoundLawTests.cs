#if GAME_GE_1_22
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent.Mechanics;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The stage sound law against constructions whose stages sound by their materials, by nothing, by the
/// block's own click, and only with a stack the block's help names or a material in hand.</summary>
public class StageSoundLawTests
{
  private static readonly System.Reflection.Assembly[] Exlib =
  [
    typeof(BlockStructureFiller).Assembly,
  ];

  private static void Prepare(TestWorld world)
  {
    world.RegisterItem("test:awl");
    world.RegisterItem("test:part");
    world.RegisterItem("test:fitting");
    world.RegisterClass(
      "BlockEntityInteract",
      typeof(Vintagestory.GameContent.BlockBehaviorBlockEntityInteract)
    );
    world.RegisterClass("test-plain", typeof(PlainBe));
    world.RegisterClass("test-ownsound", typeof(OwnSound));
    world.RegisterClass("test-fitted", typeof(Fitted));
    world.RegisterClass("test-refuses", typeof(Refuses));
    world.RegisterClass("test-knocks", typeof(Knocks));
    world.RegisterClass("test-handed", typeof(Handed));
    world.RegisterClass("test-powered", typeof(Powered));
    world.RegisterClass("test-throws", typeof(Throws));
  }

  private static TestWorld StandWithoutPower(ExBlockDef def)
  {
    var world = new TestWorld();
    world.RegisterVanillaClasses();
    world.RegisterClasses(Exlib);
    Prepare(world);
    world.DefineBlocks([
      ExDefinitions
        .DefinitionsOf(typeof(BlockStructureFiller), "exlib")
        .Single(),
      def,
    ]);
    return world;
  }

  private static BlockLaws.Law Run(ExBlockDef def) =>
    StageSoundLaw.Run(BlockLaws.Stand([def], Exlib, Prepare), "test");

  private static ExBlockDef Staged(
    string code,
    System.Action<ConstructionStages> stages,
    string? blockClass = null
  )
  {
    ExBlockDef def = ExBlockDef
      .Create("test", code)
      .EntityClass("test-plain")
      .Behavior("BlockEntityInteract")
      .Construction(stages);
    return blockClass == null ? def : def.Class(blockClass);
  }

  private static void Silent(ConstructionStages c) =>
    c.Stage(s => s.Require("game:stick", 1))
      .Stage(s => s.Tool("test:awl").Require("test:part", 1));

  #region Sounded stages pass

  // Fails when the law counts a stage it did not pay, or judges stage 0.
  [Fact]
  [PlantedDefect(typeof(StageSoundLaw), nameof(StageSoundLaw.Run))]
  public void Stages_that_play_their_build_sound_pass()
  {
    BlockLaws.Law law = Run(
      Staged(
        "built",
        c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Require("test:part", 1))
            .Stage(s => s.Require("test:part", 2))
      )
    );

    Assert.Empty(law.Findings);
    Assert.Equal(1, law.Blocks);
    Assert.Equal(2, law.Cases);
  }

  // Fails when the law pays through the construction behaviour and not the block's click, which plays the
  // sound here.
  [Fact]
  [PlantedDefect(typeof(StageSoundLaw), nameof(StageSoundLaw.Run))]
  public void A_silent_stage_the_blocks_own_click_sounds_passes()
  {
    BlockLaws.Law law = Run(Staged("own", Silent, "test-ownsound"));

    Assert.Empty(law.Findings);
    Assert.Equal(1, law.Cases);
  }

  // Fails when the law stops clicking with the stacks the block's help names.
  [Fact]
  [PlantedDefect(typeof(StageSoundLaw), nameof(StageSoundLaw.Run))]
  public void A_stage_only_a_help_named_stack_pays_is_paid_with_it()
  {
    BlockLaws.Law law = Run(
      Staged(
        "fitted",
        c => c.Stage(s => s.Require("game:stick", 1)).Stage(_ => { }),
        "test-fitted"
      )
    );

    Assert.Empty(law.Findings);
    Assert.Equal(1, law.Cases);
  }

  // Fails when the law stops clicking with the stage's materials in hand.
  [Fact]
  [PlantedDefect(typeof(StageSoundLaw), nameof(StageSoundLaw.Run))]
  public void A_stage_fitted_from_the_hand_is_paid_with_its_material_held()
  {
    BlockLaws.Law law = Run(
      Staged(
        "handed",
        c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Require("test:part", 1)),
        "test-handed"
      )
    );

    Assert.Empty(law.Findings);
    Assert.Equal(1, law.Cases);
  }

  // Fails when the law stops starting mechanical power in a world that has none, which a block entity with a
  // vanilla power behaviour needs to be placed.
  [Fact]
  [PlantedDefect(typeof(StageSoundLaw), nameof(StageSoundLaw.Run))]
  public void A_block_needing_mechanical_power_is_paid_in_a_world_without_it()
  {
    BlockLaws.Law law = StageSoundLaw.Run(
      StandWithoutPower(
        Staged(
            "powered",
            c =>
              c.Stage(s => s.Require("game:stick", 1))
                .Stage(s => s.Require("test:part", 1))
          )
          .EntityClass("test-powered")
      ),
      "test"
    );

    Assert.Empty(law.Findings);
    Assert.Equal(1, law.Blocks);
    Assert.Equal(1, law.Cases);
  }

  #endregion

  #region Silent and unpaid stages are findings

  // Fails when a staged block whose placement throws is passed over unjudged.
  [Fact]
  [PlantedDefect(typeof(StageSoundLaw), nameof(StageSoundLaw.Run))]
  public void A_staged_block_whose_placement_throws_is_a_finding()
  {
    BlockLaws.Law law = Run(
      Staged(
          "throws",
          c =>
            c.Stage(s => s.Require("game:stick", 1))
              .Stage(s => s.Require("test:part", 1))
        )
        .EntityClass("test-throws")
    );

    string finding = Assert.Single(law.Findings);
    Assert.StartsWith(
      "test:throws placed threw InvalidOperationException: no stand",
      finding
    );
    Assert.Equal(0, law.Blocks);
  }

  // Fails when the law stops reading the sounds a click played, or reads them across stages.
  [Fact]
  [PlantedDefect(typeof(StageSoundLaw), nameof(StageSoundLaw.Run))]
  public void A_stage_paid_without_a_sound_is_a_finding()
  {
    BlockLaws.Law law = Run(
      Staged(
        "silent",
        c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Require("test:part", 1))
            .Stage(s => s.Tool("test:awl").Require("test:part", 1))
      )
    );

    Assert.Equal(["test:silent stage 2 is paid without a sound"], law.Findings);
    Assert.Equal(2, law.Cases);
  }

  // Fails when the law hears the sounds of every click it made for a stage and not only the paying one's.
  [Fact]
  [PlantedDefect(typeof(StageSoundLaw), nameof(StageSoundLaw.Run))]
  public void A_stage_paid_silently_after_a_refused_click_that_sounds_is_a_finding()
  {
    BlockLaws.Law law = Run(
      Staged(
        "knocks",
        c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Require("test:part", 1))
            .Stage(s => s.Tool("test:awl").Require("test:part", 1)),
        "test-knocks"
      )
    );

    Assert.Equal(["test:knocks stage 2 is paid without a sound"], law.Findings);
    Assert.Equal(2, law.Cases);
  }

  // Fails when a stage no click pays passes, or is named as a throw.
  [Fact]
  [PlantedDefect(typeof(StageSoundLaw), nameof(StageSoundLaw.Run))]
  public void A_stage_no_click_pays_is_a_finding()
  {
    BlockLaws.Law law = Run(
      Staged(
        "refused",
        c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Require("test:part", 1)),
        "test-refuses"
      )
    );

    Assert.Equal(
      [
        "test:refused stage 1 is not paid by a click on the block holding its tool, a stack its help names or "
          + "one of its materials",
      ],
      law.Findings
    );
    Assert.Equal(0, law.Cases);
  }

  #endregion

  #region No case

  // Fails when the law judges a block with no construction stages past stage 0.
  [Fact]
  [PlantedDefect(typeof(StageSoundLaw), nameof(StageSoundLaw.Run))]
  public void A_block_without_a_stage_to_pay_is_no_case()
  {
    BlockLaws.Law law = Run(
      Staged("bare", c => c.Stage(s => s.Require("game:stick", 1)))
    );

    Assert.Empty(law.Findings);
    Assert.Equal(0, law.Blocks);
  }

  // Fails when the law places a block that declares no construction, whose placement here throws.
  [Fact]
  [PlantedDefect(typeof(StageSoundLaw), nameof(StageSoundLaw.Run))]
  public void A_block_without_construction_is_not_placed()
  {
    BlockLaws.Law law = Run(
      ExBlockDef.Create("test", "unbuilt").EntityClass("test-throws")
    );

    Assert.Empty(law.Findings);
    Assert.Equal(0, law.Blocks);
  }

  #endregion

  private sealed class PlainBe : BlockEntity { }

  private sealed class Powered : BlockEntity
  {
    public override void Initialize(ICoreAPI api)
    {
      if (api.ModLoader.GetModSystem<MechanicalPowerMod>() == null)
        throw new System.NullReferenceException("no mechanical power");
      base.Initialize(api);
    }
  }

  private sealed class Throws : BlockEntity
  {
    public override void Initialize(ICoreAPI api) =>
      throw new System.InvalidOperationException("no stand");
  }

  private sealed class OwnSound : Block
  {
    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    )
    {
      world.PlaySoundAt(
        new AssetLocation("game:sounds/block/anvil"),
        blockSel.Position.X,
        blockSel.Position.Y,
        blockSel.Position.Z,
        byPlayer
      );
      return base.OnBlockInteractStart(world, byPlayer, blockSel);
    }
  }

  private sealed class Fitted : Block
  {
    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) =>
      byPlayer.InventoryManager.ActiveHotbarSlot.Itemstack?.Collectible.Code.ToString()
        == "test:fitting"
      && base.OnBlockInteractStart(world, byPlayer, blockSel);

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(
      IWorldAccessor world,
      BlockSelection selection,
      IPlayer forPlayer
    ) =>
      [
        new WorldInteraction
        {
          ActionLangCode = "test-fit",
          MouseButton = EnumMouseButton.Right,
          Itemstacks =
          [
            new ItemStack(world.GetItem(new AssetLocation("test:part"))),
            new ItemStack(world.GetItem(new AssetLocation("test:fitting"))),
          ],
        },
      ];
  }

  private sealed class Handed : Block
  {
    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) =>
      byPlayer.InventoryManager.ActiveHotbarSlot.Itemstack?.Collectible.Code.ToString()
        == "test:part"
      && base.OnBlockInteractStart(world, byPlayer, blockSel);

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(
      IWorldAccessor world,
      BlockSelection selection,
      IPlayer forPlayer
    ) => [];
  }

  /// <summary>Refuses the first click of each stage with a knock, and names only the awl in its help.</summary>
  private sealed class Knocks : Block
  {
    private int _knocked = -1;

    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    )
    {
      int stage =
        world
          .BlockAccessor.GetBlockEntity(blockSel.Position)
          ?.GetBehavior<ExRightClickConstructable>()
          ?.Construction.CurrentCompletedStage
        ?? -1;
      if (stage == _knocked)
        return base.OnBlockInteractStart(world, byPlayer, blockSel);
      _knocked = stage;
      world.PlaySoundAt(
        new AssetLocation("game:sounds/block/anvil"),
        blockSel.Position.X,
        blockSel.Position.Y,
        blockSel.Position.Z,
        byPlayer
      );
      return false;
    }

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(
      IWorldAccessor world,
      BlockSelection selection,
      IPlayer forPlayer
    ) =>
      [
        new WorldInteraction
        {
          ActionLangCode = "test-knock",
          MouseButton = EnumMouseButton.Right,
          Itemstacks =
          [
            new ItemStack(world.GetItem(new AssetLocation("test:awl"))),
          ],
        },
      ];
  }

  private sealed class Refuses : Block
  {
    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) => false;
  }
}
#endif
