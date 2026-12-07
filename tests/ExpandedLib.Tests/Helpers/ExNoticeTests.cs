using ExpandedLib.Helpers;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A notice sent from the server reaches the client's line, which a newer one replaces and
/// which runs out after <see cref="ExNoticeLine.ShownMs"/>.</summary>
public class ExNoticeTests {
  private static (TestWorld World, ExNoticeModSystem System) Started() {
    var world = new TestWorld();
    var system = new ExNoticeModSystem();
    world.Mods.Register(system);
    world.ClientApi.ModLoader.Returns(world.Mods);
    ((ICoreAPI)world.ClientApi).ModLoader.Returns(world.Mods);
    system.StartServerSide(world.Api);
    system.StartClientSide(world.ClientApi);
    return (world, system);
  }

  // Fails when Send does not deliver, or the client handler does not call Show.
  [Fact]
  public void A_sent_notice_reaches_the_client_line_with_its_code_and_text() {
    var (world, system) = Started();

    ExNotice.Send(
      world.Channels("exlibNotice").Sender,
      "iiex-workbench-work",
      "Made 2x Bolt"
    );

    Assert.Equal("Made 2x Bolt", system.Line.TextAt(0));
    Assert.Equal("iiex-workbench-work", system.Line.Code);
  }

  // Fails when Show does not set the line.
  [Fact]
  public void Show_sets_the_line_and_a_newer_one_replaces_it() {
    var (world, system) = Started();

    ExNotice.Show(world.ClientApi, "a", "first");
    ExNotice.Show(world.ClientApi, "b", "second");

    Assert.Equal("second", system.Line.TextAt(0));
    Assert.Equal("b", system.Line.Code);
  }

  // Fails when TextAt ignores the age of the line.
  [Fact]
  public void The_line_runs_out_after_its_time() {
    var line = new ExNoticeLine();
    line.Set("a", "text", 1000);

    Assert.Equal("text", line.TextAt(1000 + ExNoticeLine.ShownMs - 1));
    Assert.Null(line.TextAt(1000 + ExNoticeLine.ShownMs));
  }

  // Fails when StartClientSide does not subscribe to InGameError.
  [Fact]
  public void A_game_error_clears_the_notice_line() {
    var (world, system) = Started();
    ExNotice.Show(world.ClientApi, "a", "Next: saw");

    world.ClientApi.Event.InGameError += Raise.Event<IngameErrorDelegate>(
      new object(),
      "wrongtool",
      "Wrong tool"
    );

    Assert.Null(system.Line.TextAt(0));
  }

  // Fails when Show does not blank the game's error line.
  [Fact]
  public void Show_blanks_the_game_error_line_and_keeps_its_own() {
    var (world, system) = Started();

    ExNotice.Show(world.ClientApi, "a", "Next: saw");

    world.ClientApi.Received().TriggerIngameError(system, "", "");
    Assert.Equal("Next: saw", system.Line.TextAt(0));
  }
}
