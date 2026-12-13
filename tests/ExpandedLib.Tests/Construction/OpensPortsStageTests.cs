using System.Linq;
using System.Text;
using ExpandedLib.Assembling;
using ExpandedLib.Blocks;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A stage that opens a latched port bills one key per unkeyed fixed shaft end the port meets, records it, and shows it in the info and the help.</summary>
public class OpensPortsStageTests {
  private static readonly string[] Axis = ["ns", "we", "ud"];
  private static readonly BlockPos Machine = new(10, 1, 10, 0);

  private sealed class HostEntity : BlockEntity;

  private sealed class LatchedPort : BEBehaviorNetworkMember {
    public LatchedPort(BlockEntity be)
      : base(be) {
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

  private sealed class Site {
    public readonly TestWorld World = new();
    public readonly TestPlayer Player;
    public readonly Item Bolt;
    public readonly ExRightClickConstructable Host;
    public BEBehaviorAssembled? ShaftRecord;

    public Site(
      int bolts,
      bool creative = false,
      bool opens = true,
      bool machineRecord = false,
      bool shaft = true
    ) {
      World.RegisterNetwork("test", sys => new StubNetwork(sys));
      Bolt = World.RegisterItem("test:bolt");
      Player = World.Player();
      Player.GameMode = creative
        ? EnumGameMode.Creative
        : EnumGameMode.Survival;
      if (bolts > 0)
        Player.Hotbar[1].Itemstack = new ItemStack(Bolt, bolts);

      var entity = new HostEntity();
      World.Place(
        Machine,
        TestBlocks.Configure(new Block(), "test:keyhost", 740),
        entity
      );
      World.Initialize(entity);
      entity.Behaviors.Add(new LatchedPort(entity));
      Host = new ExRightClickConstructable(entity);
      entity.Behaviors.Add(Host);
      Host.Initialize(
        World.Api,
        new JsonObject(
          new Definitions.ConstructionStages()
            .Stage(_ => { })
            .Stage(s => {
              if (opens)
                s.OpensPorts();
            })
            .Build()
        )
      );
      if (machineRecord) {
        var record = new BEBehaviorAssembled(entity) { Fixed = true };
        entity.Behaviors.Add(record);
        record.SetFastener(BlockFacing.WEST, new ItemStack(Bolt, 2));
      }
      if (shaft)
        PlaceShaft();
    }

    public BEBehaviorAssembled Shaft => ShaftRecord!;

    public void PlaceShaft() {
      BlockPos at = Machine.AddCopy(BlockFacing.WEST);
      TestNetworkBlock[] family = TestNetworkBlock.Family(
        "test",
        "test:shaft",
        "Axis",
        Axis
      );
      foreach (TestNetworkBlock block in family) {
        block.Attributes = new JsonObject(
          JToken.Parse(
            """{"handAssembly":{"tool":"test:wrench-*","fastener":"test:bolt","perJoint":2}}"""
          )
        );
        World.Register(block);
      }
      var entity = new OrientableNode {
        Orientation = "we",
        PossibleOrientations = Axis,
      };
      var record = new BEBehaviorAssembled(entity) { Fixed = true };
      entity.Behaviors.Add(record);
      World.Place(at, family.First(b => b.Orientation == "we"), entity);
      World.Initialize(entity);
      ShaftRecord = record;
    }

    public int Carried =>
      Player.Hotbar.Sum(s => s.Itemstack?.Item == Bolt ? s.StackSize : 0);

    public bool Click() {
      EnumHandling handling = EnumHandling.PassThrough;
      return Host.OnBlockInteractStart(
        World.World,
        Player.Player,
        new BlockSelection { Position = Machine.Copy() },
        ref handling
      );
    }
  }

  // Fails when the record step after a built stage is dropped.
  [Fact]
  public void Paying_with_the_key_builds_the_stage_and_records_it_on_the_end() {
    var site = new Site(4);

    Assert.True(site.Click());

    Assert.Equal(1, site.Host.CurrentCompletedStage);
    Assert.Equal(2, site.Carried);
    ItemStack? key = site.Shaft.FastenerAt(BlockFacing.EAST);
    Assert.Equal(site.Bolt, key?.Item);
    Assert.Equal(2, key?.StackSize);
  }

  // Fails when ExtraStacks is not appended to the remaining ingredients of TryConsumeIngredients.
  [Fact]
  public void Paying_without_the_key_leaves_the_stage_unbuilt_and_the_shaft_unkeyed() {
    var site = new Site(0);

    site.Click();

    Assert.Equal(0, site.Host.CurrentCompletedStage);
    Assert.Null(site.Shaft.FastenerAt(BlockFacing.EAST));
    Assert.False(site.Shaft.FreeAt(BlockFacing.EAST));
  }

  // Fails when KeyStacks does not return nothing for a creative player.
  [Fact]
  public void A_creative_player_pays_no_key_and_the_end_records_free() {
    var site = new Site(4, creative: true);

    Assert.True(site.Click());

    Assert.Equal(1, site.Host.CurrentCompletedStage);
    Assert.Equal(4, site.Carried);
    Assert.True(site.Shaft.FreeAt(BlockFacing.EAST));
    Assert.Null(site.Shaft.FastenerAt(BlockFacing.EAST));
  }

  // Fails when KeyStacks does not test ExConstructionStage.OpensPorts.
  [Fact]
  public void A_stage_without_the_flag_owes_nothing() {
    var site = new Site(4, opens: false);

    Assert.True(site.Click());

    Assert.Equal(1, site.Host.CurrentCompletedStage);
    Assert.Equal(4, site.Carried);
    Assert.Null(site.Shaft.FastenerAt(BlockFacing.EAST));
  }

  // Fails when OpenEnd does not test HandAssemblyServer.JointFaces, so a joint the machine side records owes a second key.
  [Fact]
  public void An_end_the_machine_side_records_owes_nothing() {
    var site = new Site(4, machineRecord: true);

    Assert.Empty(HandAssemblyMachineKeys.OwedAt(site.World.World, Machine));
    Assert.True(site.Click());

    Assert.Equal(4, site.Carried);
    Assert.Null(site.Shaft.FastenerAt(BlockFacing.EAST));
  }

  // Fails when AppendStageInfo does not list the key stacks.
  [Fact]
  public void The_block_info_lists_the_key_line() {
    var site = new Site(4);
    TestLang.Init();
    Lang.AvailableLanguages["en"]!.ClearReceivedCalls();

    site.Host.GetBlockInfo(site.Player.Player, new StringBuilder());

    object[] line = Assert.Single(
      Lang.AvailableLanguages["en"]!
        .ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == "Get")
        .Select(c => c.GetArguments())
        .Where(a => (string?)a[0] == ExlibLang.ConstructionInfoKey)
        .Select(a => (object[])a[1]!)
    );
    Assert.Equal(2, line[0]);
  }

  // Fails when hintOwed is left out of the cache test of GetInteractionHelp.
  [Fact]
  public void The_help_gains_the_key_entry_once_a_shaft_stands() {
    var site = new Site(4, shaft: false);
    EnumHandling handling = EnumHandling.PassThrough;
    var sel = new BlockSelection { Position = Machine.Copy() };
    WorldInteraction[] before = site.Host.GetPlacedBlockInteractionHelp(
      site.World.World,
      sel,
      site.Player.Player,
      ref handling
    )!;

    site.PlaceShaft();
    WorldInteraction[] after = site.Host.GetPlacedBlockInteractionHelp(
      site.World.World,
      sel,
      site.Player.Player,
      ref handling
    )!;

    Assert.DoesNotContain(before, w => w.ActionLangCode == "exlib:rcc-key");
    WorldInteraction key = Assert.Single(
      after,
      w => w.ActionLangCode == "exlib:rcc-key"
    );
    Assert.Equal(2, key.Itemstacks.Single().StackSize);
  }

  // Fails when the builder writes a JSON key other than opensPorts.
  [Fact]
  public void The_builder_round_trips_into_the_stage_flag() {
    JObject built = new Definitions.ConstructionStages()
      .Stage(_ => { })
      .Stage(s => s.OpensPorts())
      .Build();

    ExConstructionStage[] stages = new JsonObject(built)["stages"]
      .AsObject<ExConstructionStage[]>()!;

    Assert.False(stages[0].OpensPorts);
    Assert.True(stages[1].OpensPorts);
  }
}
