using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// A mega-block's footprint is laid for one facing, so a <see cref="BlockNetworkNode"/> that is an
/// <see cref="IFillerHost"/> never offers the wrench rotate and never turns on a neighbour change.
/// </summary>
public class FillerHostWrenchTests {
  private static readonly string[] Axis = ["ns", "we", "ud"];
  private static readonly BlockPos Centre = new(0, 0, 0);

  // Fails when the filler host clause is deleted from CanWrenchRotate.
  [Fact]
  public void A_filler_host_offers_no_rotate_line() {
    var scene = Scene.Standing("ns", t => new HostNode(t));

    Assert.DoesNotContain(scene.HelpCodes(), c => c == RotateLine);
    scene.Wrench(1);

    Assert.Equal("test:facing-ns", scene.CodeAtCentre);
  }

  // Fails when the filler host clause is deleted from RecalculateAndSyncOrientations.
  [Fact]
  public void A_neighbour_change_keeps_a_filler_hosts_facing() {
    var scene = Scene.Standing("we", t => new HostNode(t));
    scene.World.PlaceNode(new BlockPos(1, 0, 0), "test", "ns", id: 50);
    scene.World.PlaceNode(new BlockPos(-1, 0, 0), "test", "ns", id: 51);

    scene.Recalculate();

    Assert.Equal("test:facing-we", scene.CodeAtCentre);
  }

  // Guards the test block: without IFillerHost the same node turns and offers the line.
  [Fact]
  public void A_plain_node_still_offers_the_rotate_line_and_turns() {
    var scene = Scene.Standing("ns", t => new PlainNode(t));

    Assert.Contains(scene.HelpCodes(), c => c == RotateLine);
    scene.Wrench(1);
    Assert.Equal("test:facing-we", scene.CodeAtCentre);

    var swapped = Scene.Standing("we", t => new PlainNode(t));
    swapped.World.PlaceNode(new BlockPos(1, 0, 0), "test", "ns", id: 50);
    swapped.World.PlaceNode(new BlockPos(-1, 0, 0), "test", "ns", id: 51);
    swapped.Recalculate();
    Assert.Equal("test:facing-ns", swapped.CodeAtCentre);
  }

  private const string RotateLine = "exlib:blockhelp-rotate";

  private class PlainNode(string orientation) : BlockNetworkNode {
    public override string NetworkType => "test";

    public override Dictionary<string, string[]> AllowedOrientations { get; } =
      new() { { "straight", Axis } };

    protected override string GetFallbackOrientation(string? type) => "ns";

    public PlainNode Prime(string orientation1) {
      Type = "straight";
      Orientation = orientation1;
      return this;
    }

    public string Token { get; } = orientation;
  }

  private sealed class HostNode(string orientation)
    : PlainNode(orientation),
      IFillerHost {
    public JsonObject? FillerOffsets => null;
  }

  private sealed class Scene {
    private readonly TestWorld _world;

    private Scene(TestWorld world) => _world = world;

    public TestWorld World => _world;

    public string? CodeAtCentre => World.GetBlock(Centre).Code?.ToString();

    public static Scene Standing(
      string token,
      System.Func<string, PlainNode> make
    ) {
      var world = new TestWorld();
      world.RegisterNetwork("test", sys => new StubNetwork(sys));

      PlainNode[] family =
      [
        .. Axis.Select(
          (t, i) =>
          {
            PlainNode block = TestBlocks.Configure(
              make(t),
              $"test:facing-{t}",
              300 + i,
              ("orientation", t)
            );
            block.Prime(t);
            var behaviour = new BlockBehaviorExOrientable(block);
            behaviour.Initialize(
              new JsonObject(
                JToken.Parse("""{"mode":"network","scheme":"Axis"}""")
              )
            );
            block.BlockBehaviors = [behaviour];
            block.CollectibleBehaviors = [behaviour];
            return block;
          }
        ),
      ];
      foreach (PlainNode block in family)
        world.Register(block);

      var entity = new OrientableNode {
        Orientation = token,
        PossibleOrientations = Axis,
      };
      world.Place(Centre, family.First(b => b.Orientation == token), entity);
      world.Initialize(entity);
      return new Scene(world);
    }

    public IEnumerable<string> HelpCodes() =>
      ((BlockNetworkNode)World.GetBlock(Centre))
        .GetPlacedBlockInteractionHelp(
          World.World,
          new BlockSelection {
            Position = Centre.Copy(),
            Face = BlockFacing.UP,
          },
          World.Player().Player
        )
        .Select(h => h.ActionLangCode);

    public void Wrench(int dir) {
      var holder = Substitute.For<EntityAgent>();
      holder.World = World.World;

      ((BlockNetworkNode)World.GetBlock(Centre)).Rotate(
        holder,
        new BlockSelection { Position = Centre.Copy(), Face = BlockFacing.UP },
        dir
      );
    }

    public void Recalculate() =>
      ((BlockNetworkNode)World.GetBlock(Centre)).RecalculateAndSyncOrientations(
        World.World,
        Centre
      );
  }
}
