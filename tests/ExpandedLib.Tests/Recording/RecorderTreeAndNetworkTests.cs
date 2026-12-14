#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Networks;
using ExpandedLib.Recording;
using ExpandedLib.DevTools;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the <c>tree</c> and <c>networks</c> entries: an Expanded block entity's tree is sampled once in ten
/// passes and written by path on change, and a network in the box is sampled on the tenth pass and written on its
/// first reading, past a threshold, and when it is gone. Fails when the sampler reads a block entity of another
/// domain, every pass or never, writes an unchanged tree, leaves an action's own change out of its entry, loses the old or new side of a path, or when a network row
/// is written on every sample, under the threshold or floor, or for a network outside the box.</summary>
public sealed class RecorderTreeAndNetworkTests : System.IDisposable
{
  private static readonly BlockPos A = new(101, 64, 200);
  private static readonly BlockPos B = new(102, 64, 200);
  private static readonly BlockPos Far = new(300, 64, 200);

  private static int _ids = 800;

  private sealed class TreeEntity : BlockEntity
  {
    public int Notch;
    public string? Extra;
    public string? Text;
    public int Saves;

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
      Saves++;
      tree.SetInt("notch", Notch);
      if (Extra != null)
        tree.SetString("extra", Extra);
      if (Text != null)
        tree.SetString("text", Text);
    }
  }

  private sealed class SpeedNetwork(BlockNetworkModSystem system)
    : BlockNetwork(system),
      IRecordedRun
  {
    public override string NetworkType => "speedy";

    public float SpeedRadS { get; set; }

    public float TorqueNm { get; set; }

    public override void OnTick(
      IBlockAccessor blockAccessor,
      float dt,
      BlockNetworkModSystem manager
    ) { }

    public override void OnMerge(BlockNetwork other, IBlockAccessor world) { }

    public override void OnSplitFragment(
      BlockNetwork original,
      IBlockAccessor world
    ) { }
  }

  private readonly RecorderRig _rig = new();

  public void Dispose() => _rig.Dispose();

  private IEnumerable<JObject> Of(string kind) =>
    _rig.Entries().Where(e => (string?)e["kind"] == kind);

  private TreeEntity Tree(BlockPos pos, string code)
  {
    var be = new TreeEntity();
    Block block = _rig.Put(pos, code, _ids++);
    block.EntityClass = "TreeEntity";
    _rig.World.Place(pos, block, be);
    return be;
  }

  private SpeedNetwork Speedy(BlockPos pos)
  {
    _rig.World.RegisterNetwork("speedy", sys => new SpeedNetwork(sys));
    _rig.World.PlaceNode(pos, "speedy", "ew", _ids++);
    return (SpeedNetwork)_rig.World.NetworkAt(pos)!;
  }

  private static JObject Change(JObject entry, int row, int i) =>
    (JObject)entry["trees"]![row]!["changes"]![i]!;

  [Fact]
  public void A_changed_Expanded_tree_is_written_by_path_within_ten_passes()
  {
    Tree(A, "exlib:wheel");
    TreeEntity second = Tree(B, "exlib:wheel-2");
    _rig.Begin();
    second.Notch = 2;

    _rig.Pass(10);

    JObject entry = Assert.Single(Of("tree"));
    JObject row = (JObject)entry["trees"]![0]!;
    Assert.Equal("exlib:wheel-2", (string?)row["code"]);
    Assert.Equal(new[] { 2, 0, 0 }, row["at"]!.Select(t => (int)t));
    JObject change = Change(entry, 0, 0);
    Assert.Equal("notch", (string?)change["path"]);
    Assert.Equal(0, (int)change["old"]!);
    Assert.Equal(2, (int)change["new"]!);
    Assert.NotNull(entry["costMs"]);
  }

  [Fact]
  public void An_unchanged_tree_writes_nothing_across_twenty_passes()
  {
    Tree(A, "exlib:wheel");
    _rig.Begin();

    _rig.Pass(20);

    Assert.Empty(Of("tree"));
  }

  [Fact]
  public void A_tree_of_another_domain_writes_nothing()
  {
    TreeEntity be = Tree(A, "game:chest");
    _rig.Begin();
    be.Notch = 5;

    _rig.Pass(10);

    Assert.Empty(Of("tree"));
  }

  [Fact]
  public void A_tree_of_a_mod_depending_on_exlib_is_sampled()
  {
    _rig.World.Mods.Add("depmod", "1.0.0", true, "exlib");
    TreeEntity be = Tree(A, "depmod:gear");
    _rig.Begin();
    be.Notch = 3;

    _rig.Pass(10);

    JObject entry = Assert.Single(Of("tree"));
    Assert.Equal("depmod:gear", (string?)entry["trees"]![0]!["code"]);
  }

  [Fact]
  public void An_added_path_has_no_old_and_a_removed_path_has_no_new()
  {
    TreeEntity be = Tree(A, "exlib:wheel");
    _rig.Begin();
    be.Extra = "x";
    _rig.Pass(10);
    be.Extra = null;
    _rig.Pass(10);

    JObject[] entries = Of("tree").ToArray();
    Assert.Equal(2, entries.Length);
    JObject added = Change(entries[0], 0, 0);
    Assert.Equal("extra", (string?)added["path"]);
    Assert.False(added.ContainsKey("old"));
    Assert.Equal("x", (string?)added["new"]);
    JObject removed = Change(entries[1], 0, 0);
    Assert.Equal("x", (string?)removed["old"]);
    Assert.False(removed.ContainsKey("new"));
  }

  [Fact]
  public void A_tree_is_read_once_in_ten_passes()
  {
    TreeEntity be = Tree(A, "exlib:wheel");
    _rig.Begin();
    int before = be.Saves;

    _rig.Pass(10);

    Assert.Equal(before + 1, be.Saves);
  }

  [Fact]
  public void An_action_at_the_block_entity_rebaselines_its_tree()
  {
    TreeEntity be = Tree(A, "exlib:wheel");
    _rig.Begin();
    be.Notch = 4;
    _rig.RaisePlaced(A);

    _rig.Pass(10);

    Assert.Empty(Of("tree"));
  }

  [Fact]
  public void An_action_at_the_block_entity_names_its_changes()
  {
    TreeEntity be = Tree(A, "exlib:wheel");
    _rig.Begin();
    be.Notch = 4;
    _rig.RaisePlaced(A);

    JToken change = Assert.Single(_rig.Last("action")["result"]!["changes"]!);
    Assert.Equal("notch", (string?)change["path"]);
    Assert.Equal(0, (int)change["old"]!);
    Assert.Equal(4, (int)change["new"]!);
    _rig.Pass(10);
    Assert.Empty(Of("tree"));
  }

  [Fact]
  public void A_leaf_of_three_hundred_characters_is_written_as_its_length()
  {
    TreeEntity be = Tree(A, "exlib:wheel");
    be.Text = "short";
    _rig.Begin();
    be.Text = new string('q', 300);

    _rig.Pass(10);

    JObject change = Change(Assert.Single(Of("tree")), 0, 0);
    Assert.Equal("short", (string?)change["old"]);
    Assert.Equal(300, (int)change["new"]!["omitted"]!);
  }

  [Fact]
  public void A_network_in_the_box_writes_its_first_sample_once()
  {
    SpeedNetwork net = Speedy(A);
    net.SpeedRadS = 1.5f;
    net.TorqueNm = 20f;
    _rig.Begin();

    _rig.Pass(10);
    JObject entry = Assert.Single(Of("networks"));
    JObject row = (JObject)entry["networks"]![0]!;
    Assert.Equal(net.Id.ToString("N"), (string?)row["id"]);
    Assert.Equal("speedy", (string?)row["type"]);
    Assert.Equal(1.5, (double)row["speed"]!, 3);
    Assert.Equal(20.0, (double)row["torque"]!, 3);

    _rig.Pass(10);
    Assert.Single(Of("networks"));
  }

  [Fact]
  public void A_speed_moves_a_row_past_two_percent_and_not_under_it()
  {
    SpeedNetwork net = Speedy(A);
    net.SpeedRadS = 1.0f;
    _rig.Begin();
    _rig.Pass(10);

    net.SpeedRadS = 1.015f;
    _rig.Pass(10);
    Assert.Single(Of("networks"));

    net.SpeedRadS = 1.03f;
    _rig.Pass(10);
    JObject[] entries = Of("networks").ToArray();
    Assert.Equal(2, entries.Length);
    Assert.Equal(1.03, (double)entries[1]["networks"]![0]!["speed"]!, 3);
  }

  [Fact]
  public void A_speed_under_the_floor_writes_nothing()
  {
    SpeedNetwork net = Speedy(A);
    net.SpeedRadS = 0f;
    _rig.Begin();
    _rig.Pass(10);

    net.SpeedRadS = 0.005f;
    _rig.Pass(10);

    Assert.Single(Of("networks"));
  }

  [Fact]
  public void A_removed_network_is_written_gone_once()
  {
    SpeedNetwork net = Speedy(A);
    _rig.Begin();
    _rig.Pass(10);

    _rig.World.RemoveNode(A);
    _rig.Pass(10);
    _rig.Pass(10);

    JObject[] entries = Of("networks").ToArray();
    Assert.Equal(2, entries.Length);
    JObject gone = (JObject)entries[1]["networks"]![0]!;
    Assert.Equal(net.Id.ToString("N"), (string?)gone["id"]);
    Assert.True((bool)gone["gone"]!);
    Assert.False(gone.ContainsKey("speed"));
  }

  [Fact]
  public void Networks_are_sampled_on_the_tenth_pass_only()
  {
    Speedy(A);
    _rig.Begin();

    _rig.Pass(9);
    Assert.Empty(Of("networks"));

    _rig.Pass();
    Assert.Single(Of("networks"));
  }

  [Fact]
  public void A_network_with_no_node_in_the_box_writes_nothing()
  {
    Speedy(Far);
    _rig.Begin();

    _rig.Pass(10);

    Assert.Empty(Of("networks"));
  }
}
#endif
