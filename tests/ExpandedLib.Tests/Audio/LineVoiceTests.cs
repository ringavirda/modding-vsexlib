#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Industry.Helpers;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;
using static ExpandedLib.Tests.TurningFixtures;

namespace ExpandedLib.Tests;

/// <summary>The loop of a turning thing at its speed, the one voice of a line of shafts and the cap on
/// the ranked loops one player hears.</summary>
[Collection(ExSoundsCollection.Name)]
public class LineVoiceTests
{
  private static readonly AssetLocation Clip = new("turnfix:sounds/turn");
  private static readonly MpLineSound Sound = new(Clip, 0.2f, 16f, 2f);
  private static readonly BlockPos At = new(10, 5, 20);

  private static Vec3d Vec(double x, double y, double z) => new(x, y, z);

  /// <summary>A client whose player stands where <see cref="Listener"/> says and whose loads are kept in
  /// <see cref="Loaded"/>.</summary>
  private sealed class Ear
  {
    public Ear(TestWorld world, Vec3d listener)
    {
      World = world;
      Listener = listener;
      var entity = new EntityPlayer { CameraPos = listener };
      IClientPlayer player = Substitute.For<IClientPlayer>();
      player.Entity.Returns(entity);
      Capi.World.Player.Returns(player);
      Capi.World.LoadSound(Arg.Any<SoundParams>())
        .Returns(ci =>
        {
          ILoadedSound sound = Substitute.For<ILoadedSound>();
          bool playing = false;
          sound.IsPlaying.Returns(_ => playing);
          sound.When(s => s.Start()).Do(_ => playing = true);
          sound.When(s => s.Stop()).Do(_ => playing = false);
          Loaded.Add((ci.Arg<SoundParams>(), sound));
          return sound;
        });
    }

    public TestWorld World { get; }

    public Vec3d Listener { get; }

    public ICoreClientAPI Capi => World.ClientApi;

    public List<(SoundParams Made, ILoadedSound Sound)> Loaded { get; } = [];

    public void Follow(ExSoundLoop loop, float speed, int steps = 1)
    {
      for (int i = 0; i < steps; i++)
      {
        World.AdvanceBlockEntityTime(50);
        loop.Follow(Capi, At, speed, 2f);
      }
    }

    public void Tick(int steps)
    {
      for (int i = 0; i < steps; i++)
      {
        World.AdvanceBlockEntityTime(50);
        MpLineVoices.For(Capi).Tick();
      }
    }
  }

  private static float LastVolume(ILoadedSound sound) =>
    sound
      .ReceivedCalls()
      .Where(c => c.GetMethodInfo().Name == nameof(ILoadedSound.SetVolume))
      .Select(c => c.GetArguments())
      .Where(a => a.Length == 1)
      .Select(a => (float)a[0]!)
      .Last();

  private static List<ClientTwin> Line(
    TestWorld world,
    int cells,
    float speed,
    MpLineSound? sound = null
  )
  {
    Block block = Define(world, "shaft", ShaftPart);
    var twins = new List<ClientTwin>();
    for (int i = 0; i < cells; i++)
    {
      ClientTwin twin = Stand(world, block, At.AddCopy(0, 0, i));
      NameRun(twin, At);
      Behavior(twin).SoundAsLine(sound ?? Sound, EnumAxis.Z);
      twins.Add(twin);
    }
    Angles(world).Receive(Packet(At, 0, speed), 0);
    return twins;
  }

  #region Speed

  // Fails when the threshold is dropped (a creeping shaft then sounds) or the rise to a third of nominal is
  // another slope.
  [Theory]
  [InlineData(0f, 0f)]
  [InlineData(0.04f, 0f)]
  [InlineData(0.2f, 0.3f)]
  [InlineData(-0.2f, 0.3f)]
  [InlineData(0.7f, 1f)]
  [InlineData(9f, 1f)]
  public void The_volume_rises_to_full_at_a_third_of_nominal(
    float speed,
    float expected
  ) => Assert.Equal(expected, ExSoundLoop.VolumeForSpeed(speed, 2f), 3);

  // Fails when a standing thing loads its clip, when the loop jumps to its volume, or when Follow ignores the
  // speed's volume or pitch.
  [Fact]
  public void A_followed_loop_rises_to_its_speed_and_falls_silent_standing()
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(10, 5, 20));
    using var loop = new ExSoundLoop(Clip, 0.5f);

    ear.Follow(loop, 0f, 5);
    Assert.Empty(ear.Loaded);

    ear.Follow(loop, 2f);
    (SoundParams made, ILoadedSound sound) = Assert.Single(ear.Loaded);
    Assert.Equal(0.05f, made.Volume, 3);
    Assert.Equal(1f, made.Pitch, 3);

    ear.Follow(loop, 2f, 20);
    Assert.Equal(0.5f, LastVolume(sound), 3);
    ear.Follow(loop, 2.4f, 20);
    Assert.Equal(1.2f, loop.Pitch, 3);

    ear.Follow(loop, 0f, 20);
    Assert.False(loop.IsPlaying);
  }

  // Fails when Follow drops the base pitch (the pitch at nominal would be 1) or the low-pass never reaches the loaded
  // sound.
  [Fact]
  public void A_followed_loop_pitches_round_its_base_and_loads_with_its_low_pass()
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(10, 5, 20));
    using var loop = new ExSoundLoop(Clip, 0.5f)
    {
      BasePitch = 0.5f,
      LowPass = 0.3f,
    };

    ear.Follow(loop, 2f, 4);
    (SoundParams made, _) = Assert.Single(ear.Loaded);
    Assert.Equal(0.5f, made.Pitch, 3);
    Assert.Equal(0.3f, made.LowPassFilter, 3);

    ear.Follow(loop, 2.4f, 20);
    Assert.Equal(0.6f, loop.Pitch, 3);
  }

  #endregion

  #region Line

  // Fails when a line's voice is made without its sound's base pitch, low-pass or rank (mutant: MpLineVoices.New ranks
  // every voice Line).
  [Fact]
  public void A_line_voice_takes_its_sounds_base_pitch_and_low_pass()
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(10, 5, 20));
    Line(
      world,
      3,
      2f,
      new MpLineSound(Clip, 0.2f, 16f, 2f, 0.75f, 0.4f, SoundRank.Gears)
    );

    ear.Tick(20);

    (SoundParams made, _) = Assert.Single(ear.Loaded);
    Assert.Equal(0.4f, made.LowPassFilter, 3);
    Assert.Equal(0.75f, made.Pitch, 3);
    Assert.Equal(
      SoundRank.Gears,
      Assert.Single(MpLineVoices.For(ear.Capi).Voices).Rank
    );
  }

  // Fails when every cell sounds for itself, or the voice takes the line's first cell instead of the nearest point.
  [Fact]
  public void A_line_has_one_voice_at_its_nearest_point()
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(12.5, 5.5, 25.25));
    Line(world, 12, 2f);

    ear.Tick(20);

    (SoundParams made, ILoadedSound sound) = Assert.Single(ear.Loaded);
    Assert.Equal(new Vec3f(10.5f, 5.5f, 25.25f), made.Position);
    Assert.Equal(0.2f, LastVolume(sound), 3);
  }

  // Fails when a longer line adds to the volume.
  [Fact]
  public void A_long_line_is_no_louder_than_a_short_one()
  {
    float Heard(int cells)
    {
      using TestWorld world = NewWorld();
      var ear = new Ear(world, Vec(12.5, 5.5, 20.5));
      Line(world, cells, 2f);
      ear.Tick(20);
      return LastVolume(Assert.Single(ear.Loaded).Sound);
    }

    Assert.Equal(Heard(2), Heard(20));
  }

  // Fails when the voice jumps to the new nearest point, or stays where it was loaded.
  [Fact]
  public void The_voice_glides_along_the_line_after_the_player()
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(12.5, 5.5, 21.5));
    Line(world, 12, 2f);
    ear.Tick(5);
    ExSoundLoop voice = Assert.Single(MpLineVoices.For(ear.Capi).Voices);

    ear.Listener.Z = 26.5;
    ear.Tick(1);
    Assert.Equal(22.5, voice.Point!.Z, 2);
    ear.Tick(40);

    Assert.Equal(26.5, voice.Point!.Z, 2);
    Assert.Single(ear.Loaded);
    ear.Loaded[0].Sound.ReceivedWithAnyArgs().SetPosition(0f, 0f, 0f);
  }

  // Fails when the voice of a line named anew is released and loaded again.
  [Fact]
  public void A_line_named_anew_keeps_its_voice()
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(12.5, 5.5, 21.5));
    List<ClientTwin> twins = Line(world, 4, 2f);
    ear.Tick(20);

    BlockPos anchor = At.AddCopy(-1, 0, 0);
    Angles(world).Receive(Packet(anchor, 0, 2f), 0);
    foreach (ClientTwin twin in twins)
      NameRun(twin, anchor);
    ear.Tick(5);

    Assert.True(Assert.Single(ear.Loaded).Sound.IsPlaying);
    Assert.Single(MpLineVoices.For(ear.Capi).Voices);
  }

  // Fails when a cell unloaded stays in its line, so the loop plays on with no shaft in the world.
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void The_voice_is_released_with_the_last_cell(bool unloaded)
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(12.5, 5.5, 21.5));
    List<ClientTwin> twins = Line(world, 2, 2f);
    ear.Tick(5);

    foreach (ClientTwin twin in twins)
      if (unloaded)
        twin.Twin.OnBlockUnloaded();
      else
        twin.Twin.OnBlockRemoved();

    Assert.Single(ear.Loaded).Sound.Received(1).Dispose();
    Assert.Empty(MpLineVoices.For(ear.Capi).Voices);
  }

  // Fails when the voice of a run whose cells all left is kept while another line stands.
  [Fact]
  public void A_line_taken_down_is_released_beside_another()
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(12.5, 5.5, 21.5));
    List<ClientTwin> twins = Line(world, 2, 2f);
    BlockPos far = At.AddCopy(8, 0, 0);
    ClientTwin other = Stand(
      world,
      world.World.GetBlock(new AssetLocation("turnfix:shaft")),
      far
    );
    NameRun(other, far);
    Behavior(other).SoundAsLine(Sound, EnumAxis.Z);
    ear.Tick(5);

    foreach (ClientTwin twin in twins)
      twin.Twin.OnBlockRemoved();
    ear.Tick(1);

    Assert.Single(ear.Loaded).Sound.Received(1).Dispose();
  }

  // Fails when SpeedRadS drops the node's ratio.
  [Fact]
  public void A_cell_reads_its_own_speed()
  {
    using TestWorld world = NewWorld();
    ClientTwin twin = Stand(world, Define(world, "shaft", ShaftPart), At);
    NameRun(twin, At, -0.5f);
    Angles(world).Receive(Packet(At, 0, 2f), 0);

    Assert.Equal(-1f, Behavior(twin).SpeedRadS(0), 4);
    Assert.Equal(0f, Behavior(twin).SpeedRadS(1));
  }

  #endregion

  #region Cap

  private static ExSoundLoop Asked(Ear ear, SoundRank? rank, int blocks)
  {
    var loop = new ExSoundLoop(Clip) { Rank = rank };
    loop.Update(ear.Capi, At.AddCopy(blocks, 0, 0), true);
    return loop;
  }

  // Fails when the cap is not applied, or the farthest of a rank does not give way first.
  [Fact]
  public void The_ninth_machine_away_stays_silent()
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(10.5, 5.5, 20.5));
    var loops = Enumerable
      .Range(1, 9)
      .Select(i => Asked(ear, SoundRank.Machine, i))
      .ToList();

    Assert.All(loops.Take(8), l => Assert.True(l.IsPlaying));
    Assert.False(loops[8].IsPlaying);
  }

  // Fails when ranks are ignored, so a near shaft line keeps its voice against a machine farther off.
  [Fact]
  public void A_line_gives_way_to_machines()
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(10.5, 5.5, 20.5));
    ExSoundLoop line = Asked(ear, SoundRank.Line, 1);
    Assert.True(line.IsPlaying);
    for (int i = 2; i < 10; i++)
      Asked(ear, SoundRank.Machine, i);

    line.Update(ear.Capi, At.AddCopy(1, 0, 0), true);

    Assert.False(line.IsPlaying);
  }

  // Fails when a loop out of earshot takes a place, or plays itself.
  [Fact]
  public void Loops_out_of_earshot_take_no_place()
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(10.5, 5.5, 20.5));
    for (int i = 0; i < 8; i++)
      Assert.False(Asked(ear, SoundRank.Machine, 20 + i).IsPlaying);

    Assert.True(Asked(ear, SoundRank.Line, 1).IsPlaying);
  }

  // Fails when a stopped or disposed loop keeps its place.
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void A_loop_that_ends_frees_its_place(bool disposed)
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(10.5, 5.5, 20.5));
    var loops = Enumerable
      .Range(1, 8)
      .Select(i => Asked(ear, SoundRank.Machine, i))
      .ToList();
    ExSoundLoop line = Asked(ear, SoundRank.Line, 1);
    Assert.False(line.IsPlaying);

    if (disposed)
      loops[0].Dispose();
    else
      loops[0].Update(ear.Capi, At, false);
    line.Update(ear.Capi, At.AddCopy(1, 0, 0), true);

    Assert.True(line.IsPlaying);
  }

  // Fails when a playing loop is not favoured, so a step of the player swaps two loops at like distances.
  [Fact]
  public void A_playing_loop_keeps_its_place_against_one_a_block_nearer()
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(10.5, 5.5, 20.5));
    for (int i = 0; i < 8; i++)
      Asked(ear, SoundRank.Belt, 5);

    Assert.False(Asked(ear, SoundRank.Belt, 4).IsPlaying);
    Assert.True(Asked(ear, SoundRank.Belt, 2).IsPlaying);
  }

  // Fails when an unranked loop, a fire or a pipe, is counted or capped.
  [Fact]
  public void An_unranked_loop_is_outside_the_cap()
  {
    using TestWorld world = NewWorld();
    var ear = new Ear(world, Vec(10.5, 5.5, 20.5));
    for (int i = 0; i < 9; i++)
      Assert.True(Asked(ear, null, 1).IsPlaying);

    Assert.True(Asked(ear, SoundRank.Line, 1).IsPlaying);
  }

  #endregion
}
#endif
