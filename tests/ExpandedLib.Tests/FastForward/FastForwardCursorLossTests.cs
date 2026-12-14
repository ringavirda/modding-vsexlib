using ExpandedLib.Helpers;
using ExpandedLib.Machines;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A production machine that adds up the seconds its production ticks cover.</summary>
internal sealed class CoverMachine : BlockEntityProductionMachine {
  public double Covered;

  protected override bool CanRunProduction => true;

  protected override void OnProductionTick(float dt) => Covered += dt;
}

/// <summary>The machine seconds a machine's live ticks and the replay cover together, against the calendar's, over a sleep.</summary>
public class FastForwardCursorLossTests {
  private const double OneMachineSecond = 1.0 / GameTime.MachineSecondsPerHour;

  private static (TestWorld, CoverMachine) Make() {
    var w = new TestWorld();
    var m = new CoverMachine();
    w.Place(
      new BlockPos(0, 5, 0),
      TestBlocks.Configure(new Block(), "test:covermachine", 97),
      m
    );
    w.Initialize(m);
    return (w, m);
  }

  // One real second in the game's order: the calendar moves through it at rate x the default, the listener fires every
  // 200 ms and the 1000 ms block-entity tick runs once, after the fourth fire and a calendar move.
  private static void GameSecond(TestWorld w, double rate) {
    for (int f = 0; f < 5; f++) {
      w.AdvanceHours(rate * 0.1 * OneMachineSecond);
      w.Networks.ListenerTick(w.Accessor, 0.2f);
      w.AdvanceHours(rate * 0.1 * OneMachineSecond);
      if (f == 4)
        w.FireBlockEntityTicks();
    }
  }

  private static double LostSeconds(TestWorld w, CoverMachine m, double start) {
    for (int i = 0; i < 3; i++)
      GameSecond(w, 1);
    return (w.Calendar.TotalHours - start) / OneMachineSecond - m.Covered;
  }

  // Fails when a call credits its share to a group whose live ticks stood aside: the share is covered by no tick and no
  // replay, and the sleep loses 6 of its 1423 machine seconds.
  [Fact]
  public void A_sleep_in_the_games_order_leaves_no_calendar_uncovered() {
    var (w, m) = Make();
    for (int i = 0; i < 5; i++)
      GameSecond(w, 1);
    double start = w.Calendar.TotalHours;
    m.Covered = 0;

    for (int i = 0; i < 1200 / 284 + 1; i++)
      GameSecond(w, 284);

    Assert.Equal(0.0, LostSeconds(w, m, start), 0.5);
  }
}
