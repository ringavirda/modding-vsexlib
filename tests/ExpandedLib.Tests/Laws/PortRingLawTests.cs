using ExpandedLib.Definitions;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The port ring law against a megablock whose preview rings every port it opens, one that tints
/// its footprint though it opens ports, and one that rings a port that shuts once it stands.</summary>
public class PortRingLawTests {
  private static readonly System.Reflection.Assembly[] Exlib =
  [
    typeof(BlockStructureFiller).Assembly,
  ];

  private static readonly FillerCellSpec[] Cells =
  [
    new FillerCellSpec(
      1,
      0,
      0,
      Behaviors:
      [
        FillerBehaviorSpec.Of<BEBehaviorNetworkMember>(
          "east",
          new { networkType = "ring" }
        ),
      ]
    ),
    new FillerCellSpec(0, 1, 0, PortFace: "up", PortNetworkType: "ring"),
    new FillerCellSpec(
      0,
      0,
      -1,
      Behaviors: [FillerBehaviorSpec.Of<BEBehaviorMPFillerPort>("north")]
    ),
  ];

  private static void Prepare(TestWorld world) {
    world.RegisterClass("test-ported", typeof(Ported));
    world.RegisterClass("test-tinted", typeof(Tinted));
    world.RegisterClass("test-shutting", typeof(Shutting));
    world.RegisterNetwork("ring", sys => new RingNetwork(sys));
    world.RegisterBlockEntityBehaviorFactory(
      "exlib.BEBehaviorNetworkMember",
      be => new BEBehaviorNetworkMember(be)
    );
    world.RegisterBlockEntityBehaviorFactory(
      "exlib.BEBehaviorMPFillerPort",
      be => new BEBehaviorMPFillerPort(be)
    );
  }

  private static BlockLaws.Law Run(string cls) =>
    PortRingLaw.Run(
      BlockLaws.Stand(
        [
          ExBlockDef
            .Create("test", "press")
            .Class(cls)
            .SideVariant()
            .FillerOffsets(Cells),
        ],
        Exlib,
        Prepare
      ),
      "test"
    );

  // Fails when the law stops comparing the rings with the faces the standing block opens, so a megablock whose
  // preview rings every cell it opens a port on is named, or stops looking at filler cells.
  [Fact]
  [PlantedDefect(typeof(PortRingLaw), nameof(PortRingLaw.Run))]
  public void A_megablock_that_rings_every_port_it_opens_is_clean() {
    BlockLaws.Law law = Run("test-ported");

    Assert.Equal(1, law.Blocks);
    Assert.True(law.Cases >= 4);
    Assert.Empty(law.Findings);
  }

  // Fails when the law stops reading a tint-only megablock as drawing no ring, so its opened ports go unnamed.
  [Fact]
  [PlantedDefect(typeof(PortRingLaw), nameof(PortRingLaw.Run))]
  public void A_tint_only_megablock_with_ports_is_named() {
    BlockLaws.Law law = Run("test-tinted");

    Assert.Contains(
      law.Findings,
      f => f.StartsWith("test:press-") && f.Contains("opens a port")
    );
    Assert.Contains(
      law.Findings,
      f => f.Contains("that its preview draws no ring on")
    );
  }

  // Fails when the law stops naming a ring on a face the standing block does not open.
  [Fact]
  [PlantedDefect(typeof(PortRingLaw), nameof(PortRingLaw.Run))]
  public void A_ring_where_no_port_opens_is_named() {
    BlockLaws.Law law = Run("test-shutting");

    Assert.Contains(
      law.Findings,
      f => f.StartsWith("test:press-") && f.Contains("where it opens no port")
    );
  }

  private class Ported : BlockFilledMegastructure, INetworkConnector {
    public string NetworkType => "ring";

    public bool HasConnectorAt(BlockFacing face) =>
      face == BlockFacing.NORTH || face == BlockFacing.SOUTH;
  }

  private sealed class Tinted : Ported {
    public override bool PreviewsPlacedShape => false;
  }

  private sealed class Shutting : Ported, INetworkMember {
    bool INetworkMember.HasConnectorAt(
      IBlockAccessor world,
      BlockPos pos,
      BlockFacing face
    ) => world.GetBlock(pos).BlockId == 0 && HasConnectorAt(face);
  }

  private sealed class RingNetwork(BlockNetworkModSystem system)
    : BlockNetwork(system) {
    public override string NetworkType => "ring";

    public override void OnMerge(BlockNetwork other, IBlockAccessor world) { }

    public override void OnSplitFragment(
      BlockNetwork original,
      IBlockAccessor world
    ) { }

    public override void OnTick(
      IBlockAccessor world,
      float dt,
      BlockNetworkModSystem manager
    ) { }
  }
}
