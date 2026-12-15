using System.Linq;
using ExpandedLib.Industry.Helpers;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// The chimney fire sound: the server draws the run up the chimney and smokes without a sound, and the
/// client plays one fire loop while the synced flow says the chimney draws.
/// </summary>
public class ChimneyDrawLoopTests {
  #region Fixtures

  private const float Dt = 0.25f;
  private static readonly BlockPos RunPos = new(5, 0, 5);

  private static readonly Block Chimney = TestBlocks.Configure(
    new Block(),
    "game:chimney",
    50
  );

  private static readonly Block Air = TestBlocks.Configure(
    new Block(),
    "game:air",
    0
  );

  private static Block Passthrough() {
    var block = TestBlocks.Configure(
      new BlockPipePassthrough(),
      "test:pipe-passthrough-cast-ud",
      97,
      ("type", "passthrough"),
      ("tier", "cast"),
      ("orientation", "ud")
    );
    block.SetNetworkTypeForTest("passthrough");
    block.ApplyOrientationForTest("ud");
    return block;
  }

  private static Block Straight() {
    var block = TestBlocks.Configure(
      new BlockPipe(),
      "test:pipe-cast-straight-ud",
      98,
      ("type", "straight"),
      ("tier", "cast"),
      ("orientation", "ud")
    );
    block.SetNetworkTypeForTest("straight");
    block.ApplyOrientationForTest("ud");
    return block;
  }

  private static PipeNetworkState Draw(float volume, float flow) =>
    new() {
      Volume = volume,
      MaxVolume = 30f,
      MediumType = "Exhaust",
      OpeningsCount = 1,
      FlowRate = flow,
    };

  private static TestWorld ServerRun(out PipeNetwork run) {
    var w = new TestWorld();
    w.World.ElapsedMilliseconds.Returns(1_000_000L);
    w.RegisterNetwork(
      "pipe",
      sys => new PipeNetwork(sys, new ChimneyVent(() => 4f))
    );
    w.Place(RunPos.UpCopy(), Chimney);
    var be = new BlockEntityPipePassthrough();
    w.Place(RunPos, Passthrough(), be);
    w.Attach(be);
    w.AddNode(RunPos, "pipe");
    run = Assert.IsType<PipeNetwork>(w.NetworkAt(RunPos));
    run.RestoreState(
      new PipeNetworkState { Volume = 24f, MediumType = "Exhaust" }
    );
    return w;
  }

  private static (BlockEntityPipe be, ClientTwin twin) Stand(
    TestWorld w,
    Block node,
    Block above
  ) {
    w.Place(RunPos.UpCopy(), above);
    var be = new BlockEntityPipePassthrough();
    w.Place(RunPos, node, be);
    w.Attach(be);
    return (be, ClientTwin.Stand(w, be)[0]);
  }

  private static int Loads(TestWorld w) =>
    w
      .ClientApi.World.ReceivedCalls()
      .Count(c =>
        c.GetMethodInfo().Name == "LoadSound"
        && c.GetArguments()[0] is SoundParams p
        && p.Location.Equals(ExSounds.Fire)
        && p.ShouldLoop
      );

  private static ILoadedSound Playable(TestWorld w) {
    var sound = Substitute.For<ILoadedSound>();
    sound.When(s => s.Start()).Do(_ => sound.IsPlaying.Returns(true));
    sound.When(s => s.Stop()).Do(_ => sound.IsPlaying.Returns(false));
    w.ClientApi.World.LoadSound(Arg.Any<SoundParams>()).Returns(sound);
    return sound;
  }

  private static ILoadedSound Drawing(
    TestWorld w,
    BlockEntityPipe be,
    ClientTwin twin
  ) {
    ILoadedSound sound = Playable(w);
    be.OnNetworkUpdate(Draw(volume: 0f, flow: 5f));
    twin.Sync();
    twin.Frames(Dt, 3);
    return sound;
  }

  #endregion

  #region Server

  // Fails when Vent plays the fire sound on the server again (mutant: the PlayLoop call restored in Vent).
  [Fact]
  public void Vent_plays_no_sound_on_the_server() {
    using TestWorld w = ServerRun(out PipeNetwork run);

    w.Tick();

    Assert.True(run.State!.Volume < 24f);
    Assert.DoesNotContain(
      w.World.ReceivedCalls(),
      c =>
        c.GetMethodInfo().Name == "PlaySoundAt"
        && c.GetArguments()[0] is AssetLocation a
        && a.Equals(ExSounds.Fire)
    );
  }

  // Fails when the draw stops smoking (mutant: the ChimneySmoke call deleted from Vent).
  [Fact]
  public void A_drawing_chimney_still_smokes() {
    using TestWorld w = ServerRun(out _);

    w.Tick();

    Assert.Contains(
      w.World.ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == "SpawnParticles")
        .Select(c => c.GetArguments()[0])
        .OfType<SimpleParticleProperties>(),
      p => p.MinPos.Y > RunPos.Y + 1.5
    );
  }

  #endregion

  #region Rule

  // Fails when the named guard is dropped from DrawsUpChimney (mutant: that guard deleted, its row goes red).
  [Theory]
  [InlineData(true, true, true, false, 5f, true)]
  [InlineData(false, true, true, false, 5f, false)]
  [InlineData(true, false, true, false, 5f, false)]
  [InlineData(true, true, false, false, 5f, false)]
  [InlineData(true, true, true, true, 5f, false)]
  [InlineData(true, true, true, false, 0f, false)]
  public void A_piece_draws_up_a_chimney_only_when_every_guard_holds(
    bool ventable,
    bool topConnector,
    bool chimneyAbove,
    bool liquid,
    float flow,
    bool expected
  ) =>
    Assert.Equal(
      expected,
      BlockEntityPipe.DrawsUpChimney(
        ventable,
        topConnector,
        chimneyAbove ? Chimney : Air,
        liquid,
        flow
      )
    );

  #endregion

  #region Client loop

  // Fails when the loop keys on the synced volume, which is 0 here (mutant: the predicate reads Volume for flow).
  [Fact]
  public void The_loop_runs_while_the_chimney_draws() {
    using var w = new TestWorld();
    var (be, twin) = Stand(w, Passthrough(), Chimney);

    ILoadedSound sound = Drawing(w, be, twin);

    Assert.Equal(1, Loads(w));
    Assert.True(sound.IsPlaying);
  }

  // Fails when a cleared run leaves the loop playing (mutant: the not-drawing branch never calls Update(false)).
  [Fact]
  public void The_loop_stops_when_the_run_clears() {
    using var w = new TestWorld();
    var (be, twin) = Stand(w, Passthrough(), Chimney);
    ILoadedSound sound = Drawing(w, be, twin);
    Assert.True(sound.IsPlaying);

    be.OnNetworkUpdate(null);
    twin.Sync();
    twin.Frames(Dt, 3);

    Assert.False(sound.IsPlaying);
    Assert.Equal(1, Loads(w));
  }

  // Fails when the chimney is read once at Initialize (mutant: the tick uses a chimney read cached at Initialize).
  [Fact]
  public void The_loop_stops_when_the_chimney_is_broken() {
    using var w = new TestWorld();
    var (be, twin) = Stand(w, Passthrough(), Chimney);
    ILoadedSound sound = Drawing(w, be, twin);
    Assert.True(sound.IsPlaying);

    w.Place(RunPos.UpCopy(), Air);
    twin.Frames(Dt, 3);

    Assert.False(sound.IsPlaying);
  }

  // Fails when a removed piece keeps its loop (mutant: OnBlockRemoved skips the disposal).
  [Fact]
  public void A_removed_piece_releases_its_loop() {
    using var w = new TestWorld();
    var (be, twin) = Stand(w, Passthrough(), Chimney);
    ILoadedSound sound = Drawing(w, be, twin);

    twin.Twin.OnBlockRemoved();

    sound.Received().Stop();
    sound.Received().Dispose();
  }

  // Fails when an unloaded piece keeps its loop (mutant: OnBlockUnloaded skips the disposal).
  [Fact]
  public void An_unloaded_piece_releases_its_loop() {
    using var w = new TestWorld();
    var (be, twin) = Stand(w, Passthrough(), Chimney);
    ILoadedSound sound = Drawing(w, be, twin);

    twin.Twin.OnBlockUnloaded();

    sound.Received().Stop();
    sound.Received().Dispose();
  }

  // Fails when a piece that is not chimney-ventable loads the loop (mutant: the IChimneyVentable gate removed from Initialize).
  [Fact]
  public void A_plain_pipe_under_a_chimney_loads_no_sound() {
    using var w = new TestWorld();
    w.Place(RunPos.UpCopy(), Chimney);
    var be = new BlockEntityPipe();
    w.Place(RunPos, Straight(), be);
    w.Attach(be);
    ClientTwin twin = ClientTwin.Stand(w, be)[0];
    Playable(w);

    be.OnNetworkUpdate(Draw(volume: 0f, flow: 5f));
    twin.Sync();
    twin.Frames(Dt, 3);

    Assert.Equal(0, Loads(w));
  }

  #endregion
}
