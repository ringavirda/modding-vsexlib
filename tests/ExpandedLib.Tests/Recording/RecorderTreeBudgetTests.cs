#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.DevTools;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins what the tree sampler spends its budget on: a clock path is never written, a float path is
/// written only past a relative threshold or after the interval and compares against its last written value, and
/// one block entity that spends its share does not stop the others. Fails when a clock path appears, a small wiggle
/// of a float is written, a float's drift never writes, or a block entity's overflow takes the total of another.</summary>
public sealed class RecorderTreeBudgetTests : System.IDisposable
{
  private static readonly BlockPos A = new(101, 64, 200);
  private static readonly BlockPos B = new(102, 64, 200);

  private static int _ids = 900;

  private sealed class BudgetEntity : BlockEntity
  {
    public float Temp;
    public int Stage;
    public int Clock;
    public int Churn;
    public int Paths;

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
      tree.SetFloat("temp", Temp);
      tree.SetInt("currentStage", Stage);
      tree.SetInt("ff_cursor", Clock);
      ITreeAttribute inner = tree.GetOrAddTreeAttribute("machine");
      inner.SetInt("pm_lastHours", Clock);
      for (int i = 0; i < Paths; i++)
        tree.SetInt("churn" + i, Churn);
    }
  }

  private readonly RecorderRig _rig = new();

  public void Dispose() => _rig.Dispose();

  private BudgetEntity Tree(BlockPos pos)
  {
    var be = new BudgetEntity();
    Block block = _rig.Put(pos, "exlib:wheel", _ids++);
    block.EntityClass = "BudgetEntity";
    _rig.World.Place(pos, block, be);
    return be;
  }

  private JObject[] Trees() =>
    _rig.Entries().Where(e => (string?)e["kind"] == "tree").ToArray();

  private static string[] Paths(JObject entry) =>
    entry["trees"]!
      .SelectMany(row => row["changes"]!)
      .Select(change => (string)change["path"]!)
      .ToArray();

  [Fact]
  public void A_clock_path_is_never_written()
  {
    BudgetEntity be = Tree(A);
    _rig.Begin();
    be.Clock = 40;
    be.Stage = 2;

    _rig.Pass(10);

    Assert.Equal(["currentStage"], Paths(Assert.Single(Trees())));
  }

  [Fact]
  public void A_float_under_the_threshold_writes_nothing_and_past_it_writes_once()
  {
    BudgetEntity be = Tree(A);
    be.Temp = 100.5f;
    _rig.Begin();

    be.Temp = 102.5f;
    _rig.Pass(10);
    Assert.Empty(Trees());

    be.Temp = 103.5f;
    _rig.Pass(10);
    Assert.Empty(Trees());

    be.Temp = 108.5f;
    _rig.Pass(10);
    JObject change = (JObject)
      Assert.Single(Trees())["trees"]![0]!["changes"]![0]!;
    Assert.Equal(100.5, (double)change["old"]!, 3);
    Assert.Equal(108.5, (double)change["new"]!, 3);
  }

  [Fact]
  public void A_float_that_drifts_in_small_steps_writes_against_its_last_written_value()
  {
    BudgetEntity be = Tree(A);
    be.Temp = 100.5f;
    _rig.Begin();

    be.Temp = 103.5f;
    _rig.Pass(10);
    be.Temp = 106.5f;
    _rig.Pass(10);

    JObject change = (JObject)
      Assert.Single(Trees())["trees"]![0]!["changes"]![0]!;
    Assert.Equal(100.5, (double)change["old"]!, 3);
    Assert.Equal(106.5, (double)change["new"]!, 3);
  }

  [Fact]
  public void A_float_that_changed_a_little_is_written_after_the_interval()
  {
    BudgetEntity be = Tree(A);
    be.Temp = 100.5f;
    _rig.Begin();

    be.Temp = 101.5f;
    _rig.Pass(40);
    Assert.Empty(Trees());

    _rig.Pass(10);
    JObject change = (JObject)
      Assert.Single(Trees())["trees"]![0]!["changes"]![0]!;
    Assert.Equal(101.5, (double)change["new"]!, 3);
  }

  [Fact]
  public void An_integer_change_is_written_whatever_its_size()
  {
    BudgetEntity be = Tree(A);
    be.Stage = 1000;
    _rig.Begin();

    be.Stage = 1001;
    _rig.Pass(10);

    Assert.Equal(["currentStage"], Paths(Assert.Single(Trees())));
  }

  [Fact]
  public void A_block_entity_that_spent_its_share_does_not_stop_another()
  {
    BudgetEntity busy = Tree(A);
    BudgetEntity quiet = Tree(B);
    busy.Paths = 40;
    _rig.Begin();

    for (int i = 1; i <= 30; i++)
    {
      busy.Churn = i;
      _rig.Pass(10);
    }
    int written = Trees().Sum(e => Paths(e).Count(p => p.StartsWith("churn")));
    Assert.Equal(RecorderCaps.TreeShare, written);

    quiet.Stage = 4;
    _rig.Pass(10);
    Assert.Contains("currentStage", Paths(Trees()[^1]));
    Assert.Equal(
      new[] { 2, 0, 0 },
      Trees()[^1]["trees"]![0]!["at"]!.Select(t => (int)t)
    );
  }

  // Fails when RecorderCells.Below is 8: the entity 12 cells under the start is outside the box and writes no tree.
  [Fact]
  public void A_block_entity_twelve_cells_under_the_start_is_recorded()
  {
    BudgetEntity be = Tree(new BlockPos(101, 52, 200));
    _rig.Begin();

    be.Stage = 5;
    _rig.Pass(10);

    Assert.Equal(["currentStage"], Paths(Assert.Single(Trees())));
  }

  // Fails when the tree total is 10000 rows: eleven block entities that each spend their share write 11000.
  [Fact]
  public void Eleven_block_entities_that_spend_their_shares_all_write_them()
  {
    var all = new List<BudgetEntity>();
    for (int i = 0; i < 11; i++)
      all.Add(Tree(new BlockPos(101 + i, 64, 200)));
    foreach (BudgetEntity be in all)
      be.Paths = 40;
    _rig.Begin();

    foreach (BudgetEntity be in all)
      for (int i = 1; i <= 30; i++)
      {
        be.Churn = i;
        _rig.Pass(10);
      }

    int written = Trees().Sum(e => Paths(e).Count(p => p.StartsWith("churn")));
    Assert.Equal(11 * RecorderCaps.TreeShare, written);
  }
}
#endif
