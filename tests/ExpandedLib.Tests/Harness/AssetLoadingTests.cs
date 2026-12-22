// TwinTubBlower and BurdenMaker build only for the current game version.
#if GAME_GE_1_22
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using ExpandedLib.Blocks;
using ExpandedLib.Config;
using ExpandedLib.Definitions;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Registries;
using ExpandedLib.Testing;
using HarmonyLib;
using NSubstitute;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="TestWorld.LoadAssets"/> against the two samples: a real block resolved by
/// the engine's own object loader, with its variants intact.</summary>
public class AssetLoadingTests
{
  [Fact]
  public void Blower_block_resolves_with_its_orientation_variants()
  {
    string samplePath = Path.Combine(
      RepoPaths.Root,
      "samples",
      "TwinTubBlower"
    );

    using var world = new TestWorld();

    world.LoadAssets(samplePath);

    foreach (string side in new[] { "n", "e", "s", "w" })
    {
      Block? block = world.World.GetBlock(
        new AssetLocation($"twintubblower:blower-twintubblower-{side}")
      );
      Assert.NotNull(block);
      Assert.Equal(
        "TwinTubBlower.Blocks.BlockTwinTubMPBlower",
        block!.GetType().FullName
      );
      Assert.Equal(side, block.Variant["orientation"]);
    }
  }

  [Fact]
  public void Burdenmaker_block_resolves_with_its_side_variants()
  {
    string samplePath = Path.Combine(RepoPaths.Root, "samples", "BurdenMaker");

    using var world = new TestWorld();

    world.LoadAssets(samplePath);

    foreach (string side in new[] { "n", "e", "s", "w" })
    {
      Block? block = world.World.GetBlock(
        new AssetLocation($"burdenmaker:burdenmaker-red-{side}")
      );
      Assert.NotNull(block);
      Assert.Equal(
        "BurdenMaker.Blocks.BlockBurdenmaker",
        block!.GetType().FullName
      );
      Assert.Equal(side, block.Variant["side"]);
    }
  }

  // Fails when the load leaves out the install's survival world properties: the post then registers
  // once, as orientedfixture:post, with no side.
  [Fact]
  public void A_variant_group_loaded_from_vanilla_world_properties_expands()
  {
    using var world = new TestWorld();

    world.LoadAssets(
      Path.Combine(
        RepoPaths.Root,
        "tests",
        "ExpandedLib.Tests",
        "Harness",
        "Fixtures",
        "OrientedFixture"
      )
    );

    foreach (string side in new[] { "north", "east", "south", "west" })
    {
      Block? block = world.World.GetBlock(
        new AssetLocation($"orientedfixture:post-{side}")
      );
      Assert.NotNull(block);
      Assert.Equal(side, block!.Variant["side"]);
    }
  }

  private static string BreakFixture =>
    Path.Combine(
      RepoPaths.Root,
      "tests",
      "ExpandedLib.Tests",
      "Harness",
      "Fixtures",
      "BreakFixture"
    );

  // Fails when the loader gives its blocks id 0 or one id to two of them (the later replaces the
  // earlier in the id table), or leaves an item at id 0.
  [Fact]
  public void Loaded_blocks_and_items_take_ids_of_their_own()
  {
    using var world = new TestWorld();

    world.LoadAssets(BreakFixture);

    Assert.Equal("game:air", world.World.GetBlock(0).Code.ToString());
    foreach (
      string code in new[]
      {
        "breakfixture:frame-n",
        "breakfixture:frame-e",
        "breakfixture:unstored-n",
        "breakfixture:unstored-e",
      }
    )
    {
      Block block = world.World.GetBlock(new AssetLocation(code));
      Assert.Same(block, world.World.GetBlock(block.BlockId));
    }
    Assert.NotEqual(
      0,
      world.GetItem(new AssetLocation("breakfixture:token"))!.ItemId
    );
  }

  // Fails when the loader registers classes into a registry of its own, so a block set in the world
  // spawns no entity.
  [Fact]
  public void A_loaded_block_set_in_the_world_spawns_its_entity_with_its_behaviours()
  {
    using var world = new TestWorld();
    world.LoadAssets(BreakFixture);
    var at = new Vintagestory.API.MathTools.BlockPos(0, 64, 0);

    world.Accessor.SetBlock(
      world.World.GetBlock(new AssetLocation("breakfixture:frame-n"))!.BlockId,
      at
    );

    Assert.NotNull(
      world.GetBlockEntity(at)?.GetBehavior<ExRightClickConstructable>()
    );
  }

  // Fails when the loader stops starting exlib's own mod systems, so no exlib class is registered.
  [Fact]
  public void A_mod_block_naming_an_exlib_class_resolves_to_it()
  {
    using var world = new TestWorld();

    world.LoadAssets(Path.Combine(RepoPaths.Root, "samples", "RivetedPipes"));

    Assert.IsType<BlockPipe>(
      world.World.GetBlock(
        new AssetLocation("rivetedpipes:pipe-riveted-straight-ns")
      )
    );
  }

  // Fails when the loader leaves the mod's shapes out of the server's assets.
  [Fact]
  public void A_server_load_answers_the_mods_shapes()
  {
    using var world = new TestWorld();

    world.LoadAssets(Path.Combine(RepoPaths.Root, "samples", "WasherPunch"));

    Shape? press = Shape.TryGet(
      world.Api,
      new AssetLocation("washerpunch:shapes/block/press.json")
    );
    Assert.NotEmpty(press!.Elements);
  }

  // Fails when the loader disposes exlib's systems and leaves the mod's own started.
  [Fact]
  public void A_load_disposes_the_mods_own_systems()
  {
    using var world = new TestWorld();

    world.LoadAssets(Path.Combine(RepoPaths.Root, "samples", "RivetedPipes"));

    ModSystem riveted = world.LoadedSystems.Single(s =>
      s.GetType().Name == "RivetedPipesModSystem"
    );
    Assert.Null(
      typeof(ExModSystem)
        .GetField("_modules", BindingFlags.Instance | BindingFlags.NonPublic)!
        .GetValue(riveted)
    );
  }

  // Fails when the loader leaves exlib's systems undisposed, so their Harmony patches outlive the load.
  [Fact]
  public void A_load_leaves_no_exlib_harmony_patch()
  {
    using var world = new TestWorld();

    world.LoadAssets(Path.Combine(RepoPaths.Root, "samples", "RivetedPipes"));

    Assert.DoesNotContain(
      Harmony.GetAllPatchedMethods(),
      m => Harmony.GetPatchInfo(m)?.Owners.Contains("exlib") ?? false
    );
  }

  // Fails when LoadAssets keeps the code-first definitions an earlier load registered.
  [Fact]
  public void A_second_load_meets_no_block_of_the_first()
  {
    using (var first = new TestWorld())
      first.LoadAssets(
        Path.Combine(RepoPaths.Root, "samples", "TwinTubBlower")
      );
    using var second = new TestWorld();

    second.LoadAssets(Path.Combine(RepoPaths.Root, "samples", "BurdenMaker"));

    Assert.Null(
      second.World.GetBlock(
        new AssetLocation("twintubblower:blower-twintubblower-n")
      )
    );
    Assert.DoesNotContain(second.Log.Errors, e => e.Contains("twintubblower"));
  }

  // World A registers the metal and the preference as a mod's Start would; the sample ships none.
  [Fact]
  public void A_world_loaded_after_another_holds_nothing_of_a_mod_it_lacks()
  {
    var rivetedPipe = new BlockPipe();
    rivetedPipe.VariantStrict["tier"] = BlockPipe.RivetedTier;
    rivetedPipe.Variant = new(rivetedPipe.VariantStrict);
    using (var first = new TestWorld())
    {
      first.LoadAssets(Path.Combine(RepoPaths.Root, "samples", "RivetedPipes"));
      MetalRegistry.Register(
        new MetalDef
        {
          Code = "rivetedsteel",
          MoltenItem = "rivetedpipes:molten",
        }
      );
      var preference = Substitute.For<IExPreference>();
      preference.Key.Returns("rivetedpipes-units");
      ExPreferences.Register(preference);

      Assert.Equal(2.5f, rivetedPipe.BurstPressure);
      Assert.Contains(
        ExDefinitions.Blocks,
        d => d.Location.Domain == "rivetedpipes"
      );
      Assert.Contains(
        ExDefinitions.Recipes,
        d => d.Location.Domain == "rivetedpipes"
      );
      Assert.True(ExConfigProfiles.TryGet("rivetedpipes", out _));
      Assert.True(MetalRegistry.TryGet("rivetedpipes:molten", out _));
      Assert.NotNull(ExPreferences.Find("rivetedpipes-units"));
    }
    using var second = new TestWorld();

    second.LoadAssets(Path.Combine(RepoPaths.Root, "samples", "BurdenMaker"));

    Assert.DoesNotContain(
      ExDefinitions.Blocks,
      d => d.Location.Domain == "rivetedpipes"
    );
    Assert.DoesNotContain(
      ExDefinitions.Items,
      d => d.Location.Domain == "rivetedpipes"
    );
    Assert.DoesNotContain(
      ExDefinitions.Recipes,
      d => d.Location.Domain == "rivetedpipes"
    );
    Assert.DoesNotContain(
      second.World.Blocks,
      b => b.Code?.Domain == "rivetedpipes"
    );
    Assert.False(MetalRegistry.TryGet("rivetedpipes:molten", out _));
    Assert.False(ExConfigProfiles.TryGet("rivetedpipes", out _));
    Assert.Null(ExPreferences.Find("rivetedpipes-units"));
    Assert.NotEqual(2.5f, rivetedPipe.BurstPressure);
    Assert.Empty(second.Log.Warnings);
    Assert.Empty(second.Log.Errors);
  }

  private sealed class DisposalSystem(Exception? thrown) : ModSystem
  {
    public bool Disposed { get; private set; }

    public override void Dispose()
    {
      Disposed = true;
      if (thrown != null)
        throw thrown;
    }
  }

  // Fails when a system whose Dispose throws keeps the ones started before it from being disposed (mutant: the
  // catch in TestWorld.DisposeStarted rethrows): exlib's Harmony hold then outlives the load.
  [Fact]
  public void A_system_that_throws_on_dispose_leaves_none_undisposed()
  {
    var boom = new InvalidOperationException("dispose");
    var first = new DisposalSystem(null);
    var last = new DisposalSystem(boom);

    AggregateException thrown = Assert.Throws<AggregateException>(() =>
      TestWorld.DisposeStarted([first, last])
    );

    Assert.Same(boom, Assert.Single(thrown.InnerExceptions));
    Assert.True(first.Disposed);
    Assert.True(last.Disposed);
  }

  // Fails when a vanilla load leaves the thread pool without a logger. The logger is process-wide
  // and parallel loads need it, so the test never clears it.
  [Fact]
  public void A_vanilla_load_gives_the_thread_pool_a_logger()
  {
    using var world = new TestWorld();

    world.LoadAssets(Path.Combine(RepoPaths.Root, "samples", "BurdenMaker"));

    Assert.NotNull(TyronThreadPool.Inst.Logger);
  }
}
#endif
