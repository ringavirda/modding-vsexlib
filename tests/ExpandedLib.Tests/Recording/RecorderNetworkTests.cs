#if GAME_GE_1_22
using System.Linq;
using ExpandedLib.Recording;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the network state an action carries: a node of an exlib network gives its type, id and state,
/// and a cell on two networks lists both. Fails when <c>RecorderNetworks.At</c> takes only the first network
/// at a cell.</summary>
public sealed class RecorderNetworkTests : System.IDisposable
{
  private static readonly BlockPos A = new(101, 64, 200);
  private static readonly BlockPos F = new(102, 64, 200);
  private static readonly BlockPos D = new(102, 64, 201);

  private sealed class PlainEntity : BlockEntity { }

  private static int _ids = 600;

  private readonly RecorderRig _rig = new();

  public RecorderNetworkTests()
  {
    _rig.World.RegisterNetwork(
      "mpshaft",
      sys => new StubNetwork(sys, "mpshaft")
    );
  }

  public void Dispose() => _rig.Dispose();

  [Fact]
  public void An_action_on_a_node_carries_the_network_type_id_and_state()
  {
    _rig.World.RegisterNetwork("stubby", sys => new StubNetwork(sys, "stubby"));
    _rig.World.PlaceNode(A, "stubby", "ew");
    var network = (StubNetwork)_rig.World.NetworkAt(A)!;
    network.Tag = "marked";
    _rig.Begin();
    _rig.Put(new BlockPos(103, 64, 200), "game:rock-1", 701);
    _rig.RaisePlaced(A);

    JToken entry = Assert.Single(_rig.Last("action")["result"]!["networks"]!);

    Assert.Equal("stubby", (string?)entry["type"]);
    Assert.Equal(network.Id.ToString("N"), (string?)entry["id"]);
    Assert.Equal("marked", (string?)entry["state"]!["Tag"]);
  }

  [Fact]
  public void A_cell_on_two_networks_lists_both()
  {
    _rig.World.RegisterNetwork("stubby", sys => new StubNetwork(sys, "stubby"));
    _rig.World.RegisterNetwork("other", sys => new StubNetwork(sys, "other"));
    _rig.World.PlaceNode(A, "stubby", "ew");
    _rig.World.AddNode(A, "other");
    Assert.Equal(
      2,
      _rig.World.Networks.AllNetworks.Count(n => n.Nodes.Contains(A))
    );
    _rig.Begin();

    _rig.RaisePlaced(A);

    var networks = (JArray)_rig.Last("action")["result"]!["networks"]!;
    Assert.Equal(
      ["other", "stubby"],
      networks.Select(n => (string?)n["type"]).Order()
    );
  }
}
#endif
