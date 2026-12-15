using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Helpers;

/// <summary>One machine's looping sound, loaded once on the client and released for good by
/// <see cref="Dispose"/>. Inert on the server.</summary>
/// <remarks><see cref="Update"/> plays it at its own volume and pitch while the machine runs;
/// <see cref="Follow(ICoreAPI, BlockPos, float, float)"/> plays it by the speed of a turning thing.
/// Either loads it the first time it is heard and re-applies <see cref="Volume"/> times
/// <see cref="ExSounds.MachineVolume"/> and the pitch when they change. A loaded loop also takes a new
/// <see cref="ExSounds.MachineVolume"/> the moment it is set; <see cref="ExSounds"/> holds it only
/// weakly from load to <see cref="Dispose"/>. A disposed loop never loads again. The owner calls
/// <see cref="Dispose"/> from both <c>OnBlockRemoved</c> and <c>OnBlockUnloaded</c>. Client main
/// thread only, as are the block entity calls that drive it.</remarks>
public sealed class ExSoundLoop : IDisposable {
  /// <summary>Share of the nominal speed at and below which a turning thing is silent.</summary>
  public const float StandingShare = 0.02f;

  // Seconds in which a followed loop rises from silence to full and its pitch moves by 1.
  private const float RiseSeconds = 0.5f;

  // Seconds in which a followed loop closes most of the gap to a point that moves.
  private const float GlideSeconds = 0.25f;

  private readonly AssetLocation _sound;
  private ILoadedSound? _loaded;
  private ExSoundVoices? _voices;
  private float _share = 1f;
  private float _appliedVolume;
  private float _appliedPitch;
  private Vec3d? _appliedPoint;
  private long _followedMs = -1;

  /// <param name="sound">The clip, looped gaplessly.</param>
  /// <param name="volume">Volume before <see cref="ExSounds.MachineVolume"/>, 0-1.</param>
  /// <param name="range">Audible distance, blocks.</param>
  /// <param name="pitch">Playback pitch, 1 = as recorded.</param>
  public ExSoundLoop(
    AssetLocation sound,
    float volume = 1f,
    float range = 16f,
    float pitch = 1f
  ) {
    _sound = sound;
    Volume = volume;
    Range = range;
    Pitch = pitch;
  }

  /// <summary>Volume before <see cref="ExSounds.MachineVolume"/>, 0-1; applied on the next
  /// <see cref="Update"/> or Follow.</summary>
  public float Volume { get; set; }

  /// <summary>Playback pitch, 1 = as recorded; applied on the next <see cref="Update"/>. Follow sets
  /// it from the speed.</summary>
  public float Pitch { get; set; }

  /// <summary>The loop's place among those one player hears at once (<see cref="ExSoundVoices"/>);
  /// null, the default, for a loop outside the cap, which always plays and is not counted.</summary>
  public SoundRank? Rank { get; init; }

  /// <summary>Pitch of a followed loop at the nominal speed, 1 = as recorded; <see cref="Follow(ICoreAPI, Vec3d, float, float)"/>
  /// moves the pitch round it with the speed, within 0.6 to 1.4 times it.</summary>
  public float BasePitch { get; init; } = 1f;

  /// <summary>Low-pass of the loop as the game's <c>SoundParams.LowPassFilter</c> takes it, 0 to 1: the share of its
  /// gain left at 5 kHz, 1 for none. Set when the loop is first loaded; <see cref="LowPassForHz"/> gives it for a
  /// cutoff.</summary>
  public float LowPass { get; init; } = 1f;

  /// <summary>True once <see cref="Dispose"/> has run.</summary>
  public bool IsDisposed { get; private set; }

  /// <summary>True while the loaded sound is playing.</summary>
  public bool IsPlaying => _loaded?.IsPlaying == true;

  /// <summary>Audible distance, blocks.</summary>
  internal float Range { get; }

  /// <summary>The world point the loop sounds from; null before it was first asked to play.</summary>
  internal Vec3d? Point { get; private set; }

  /// <summary>The <see cref="LowPass"/> that cuts the highs like a first-order low-pass at
  /// <paramref name="cutoffHz"/>: the game hands the value to OpenAL as the filter's gain at its 5 kHz reference, so
  /// this is that filter's gain at 5 kHz.</summary>
  /// <param name="cutoffHz">The cutoff in Hz, above 0.</param>
  public static float LowPassForHz(float cutoffHz) {
    float ratio = 5000f / cutoffHz;
    return 1f / MathF.Sqrt(1f + ratio * ratio);
  }

  /// <summary>The pitch a machine's hum takes at <paramref name="speed"/>: <paramref name="basePitch"/>
  /// times the speed's size over <paramref name="nominal"/>, held within 0.6 to 1.4. A zero speed
  /// gives 0.6.</summary>
  /// <param name="speed">The run's speed in the unit the network reports; the sign is ignored.</param>
  /// <param name="nominal">The speed at which the hum plays at <paramref name="basePitch"/>, in the
  /// same unit as <paramref name="speed"/>, above 0.</param>
  /// <param name="basePitch">Pitch at the nominal speed, 1 = as recorded.</param>
  public static float PitchForSpeed(
    float speed,
    float nominal,
    float basePitch
  ) => Math.Clamp(basePitch * Math.Abs(speed) / nominal, 0.6f, 1.4f);

  /// <summary>The share of its volume a turning thing sounds at, 0 to 1: 0 up to
  /// <see cref="StandingShare"/> of the nominal speed, then three times the speed's share of nominal,
  /// so full from a third of it, as vanilla's quern does.</summary>
  /// <param name="speed">The thing's speed; the sign is ignored.</param>
  /// <param name="nominal">The nominal speed in the same unit, above 0.</param>
  public static float VolumeForSpeed(float speed, float nominal) {
    float share = Math.Abs(speed) / nominal;
    return share <= StandingShare ? 0f : Math.Min(1f, 3f * share);
  }

  /// <summary>Plays the loop at the centre of <paramref name="pos"/> while
  /// <paramref name="running"/>, stops it otherwise. Does nothing on the server or after
  /// <see cref="Dispose"/>. A loop with a <see cref="Rank"/> stays silent while
  /// <see cref="ExSoundVoices"/> refuses it.</summary>
  public void Update(ICoreAPI? api, BlockPos pos, bool running) {
    if (IsDisposed || api is not ICoreClientAPI capi)
      return;
    if (running)
      Point = Centre(pos);
    _share = MayPlay(capi, running) && running ? 1f : 0f;
    Apply(capi);
  }

  /// <summary>Sounds a turning thing in the cell at <paramref name="pos"/>; see
  /// <see cref="Follow(ICoreAPI, Vec3d, float, float)"/>.</summary>
  public void Follow(ICoreAPI? api, BlockPos pos, float speed, float nominal) =>
    Follow(api, Centre(pos), speed, nominal);

  /// <summary>Sounds a turning thing at its speed: silent standing (<see cref="VolumeForSpeed"/>), at
  /// its own pitch at the nominal speed (<see cref="PitchForSpeed"/>). Does nothing on the server or
  /// after <see cref="Dispose"/>.</summary>
  /// <remarks>Volume, pitch and place move to their new values over a fraction of a second of the
  /// client's clock, so call it every frame or client tick, standing included.</remarks>
  /// <param name="api">The owner's api; null does nothing.</param>
  /// <param name="point">World point the sound comes from; a silent loop, or one whose point moved by
  /// more than its range, takes it at once.</param>
  /// <param name="speed">The thing's speed; the sign is ignored.</param>
  /// <param name="nominal">The speed at which the clip plays as recorded, in the same unit, above
  /// 0.</param>
  public void Follow(ICoreAPI? api, Vec3d point, float speed, float nominal) {
    if (IsDisposed || api is not ICoreClientAPI capi)
      return;
    long now = capi.World.ElapsedMilliseconds;
    bool first = _followedMs < 0;
    float dt = first ? 0f : Math.Max(0, now - _followedMs) / 1000f;
    _followedMs = now;
    float pitch = BasePitch * PitchForSpeed(speed, nominal, 1f);
    if (first)
      _share = 0f;
    if (_share == 0f) {
      Point = point.Clone();
      Pitch = pitch;
    } else {
      Glide(point, dt);
      Pitch = Toward(Pitch, pitch, dt / RiseSeconds);
    }
    float share = VolumeForSpeed(speed, nominal);
    if (!MayPlay(capi, share > 0f))
      share = 0f;
    _share = Toward(_share, share, dt / RiseSeconds);
    Apply(capi);
  }

  /// <summary>Stops and releases the sound; later calls do nothing.</summary>
  public void Dispose() {
    IsDisposed = true;
    _voices?.Leave(this);
    if (_loaded == null)
      return;
    ExSounds.Untrack(this);
    _loaded.Stop();
    _loaded.Dispose();
    _loaded = null;
  }

  /// <summary>Sets the loaded sound to <see cref="Volume"/>, at the share its speed gives, times
  /// <see cref="ExSounds.MachineVolume"/> when that differs from what it plays at; does nothing
  /// before load or after <see cref="Dispose"/>.</summary>
  internal void ApplyVolume() {
    if (_loaded == null)
      return;
    float volume = Volume * _share * ExSounds.MachineVolume;
    if (volume == _appliedVolume)
      return;
    _loaded.SetVolume(volume);
    _appliedVolume = volume;
  }

  private bool MayPlay(ICoreClientAPI capi, bool wants) {
    if (Rank == null)
      return true;
    if (!wants) {
      _voices?.Leave(this);
      return false;
    }
    _voices ??= ExSoundVoices.For(capi);
    return _voices.Admits(this, capi.World.Player?.Entity?.CameraPos);
  }

  private void Apply(ICoreClientAPI capi) {
    if (_share <= 0f) {
      if (_loaded is { IsPlaying: true })
        _loaded.Stop();
      return;
    }
    if (_loaded == null) {
      _loaded = ExSounds.CreateLoop(
        capi,
        Point!,
        _sound,
        Volume * _share,
        Range,
        Pitch,
        LowPass
      );
      _appliedVolume = Volume * _share * ExSounds.MachineVolume;
      _appliedPitch = Pitch;
      _appliedPoint = Point;
      if (_loaded == null)
        return;
      ExSounds.Track(this);
    }
    ApplyVolume();
    if (Pitch != _appliedPitch) {
      _loaded.SetPitch(Pitch);
      _appliedPitch = Pitch;
    }
    if (!Point!.Equals(_appliedPoint)) {
      _loaded.SetPosition((float)Point.X, (float)Point.Y, (float)Point.Z);
      _appliedPoint = Point;
    }
    if (!_loaded.IsPlaying)
      _loaded.Start();
  }

  private void Glide(Vec3d to, float dt) {
    if (Point is not { } from || from.DistanceTo(to) > Range) {
      Point = to.Clone();
      return;
    }
    double step = Math.Min(1d, dt / GlideSeconds);
    Point = new Vec3d(
      from.X + (to.X - from.X) * step,
      from.Y + (to.Y - from.Y) * step,
      from.Z + (to.Z - from.Z) * step
    );
  }

  private static float Toward(float from, float to, float step) =>
    from + Math.Clamp(to - from, -step, step);

  private static Vec3d Centre(BlockPos pos) =>
    new(pos.X + 0.5, pos.Y + 0.5, pos.Z + 0.5);
}
