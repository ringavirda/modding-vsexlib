using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Industry.Helpers;
using ExpandedLib.Networks;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>One cell of a line that sounds: where its shaft lies.</summary>
internal sealed record MpLineCell(
  BEBehaviorTurningParts Owner,
  MpLineSound Sound,
  EnumAxis Axis,
  byte Slot
) {
  /// <summary>The point of the cell's shaft nearest <paramref name="to"/>: on the cell's centre line, within the
  /// cell.</summary>
  public Vec3d Nearest(Vec3d to) {
    BlockPos pos = Owner.Blockentity.Pos;
    var point = new Vec3d(pos.X + 0.5, pos.InternalY + 0.5, pos.Z + 0.5);
    switch (Axis) {
      case EnumAxis.X:
        point.X = Math.Clamp(to.X, pos.X, pos.X + 1d);
        break;
      case EnumAxis.Y:
        point.Y = Math.Clamp(to.Y, pos.InternalY, pos.InternalY + 1d);
        break;
      default:
        point.Z = Math.Clamp(to.Z, pos.Z, pos.Z + 1d);
        break;
    }
    return point;
  }
}

/// <summary>
/// The voices of one client's lines of shafts: one loop a run, at the point of the run nearest the player, found
/// again every <see cref="TickMs"/> ms of the client's clock.
/// </summary>
internal sealed class MpLineVoices {
  private const string CacheKey = "exlib:mplinevoices";

  /// <summary>Milliseconds between two looks for the nearest point.</summary>
  internal const int TickMs = 50;

  // Blocks within which the voice of a run that was named anew is taken over by the new name.
  private const double SameLineBlocks = 4;

  private readonly ICoreClientAPI _capi;
  private readonly HashSet<MpLineCell> _cells = new(
    ReferenceEqualityComparer.Instance
  );
  private readonly Dictionary<
    (NodeKey Anchor, MpLineSound Sound),
    ExSoundLoop
  > _voices = [];

  private MpLineVoices(ICoreClientAPI capi) {
    _capi = capi;
    capi.Event.RegisterGameTickListener(_ => Tick(), TickMs);
  }

  /// <summary>The voices of one client, made on first use, when their tick is registered, and kept in the client's
  /// object cache.</summary>
  internal static MpLineVoices For(ICoreClientAPI capi) =>
    ObjectCacheUtil.GetOrCreate(capi, CacheKey, () => new MpLineVoices(capi));

  internal IReadOnlyCollection<ExSoundLoop> Voices => _voices.Values;

  internal void Add(MpLineCell cell) => _cells.Add(cell);

  /// <summary>Takes a cell out; the last one to go releases every voice.</summary>
  internal void Remove(MpLineCell cell) {
    _cells.Remove(cell);
    if (_cells.Count > 0)
      return;
    foreach (ExSoundLoop voice in _voices.Values)
      voice.Dispose();
    _voices.Clear();
  }

  /// <summary>Moves each run's voice toward the point of the run nearest the player and to the speed of the cell there,
  /// and releases the voices of runs with no cell left.</summary>
  internal void Tick() {
    if (_capi.World.Player?.Entity?.CameraPos is not { } listener)
      return;
    var nearest =
      new Dictionary<
        (NodeKey Anchor, MpLineSound Sound),
        (Vec3d Point, double Away, float Speed)
      >();
    foreach (MpLineCell cell in _cells) {
      if (
        !cell.Owner.TryRun(
          cell.Slot,
          out NodeKey anchor,
          out float ratio,
          out MpRunAngles.Run run
        )
      )
        continue;
      Vec3d point = cell.Nearest(listener);
      double away = point.SquareDistanceTo(listener);
      var key = (anchor, cell.Sound);
      if (!nearest.TryGetValue(key, out var held) || away < held.Away)
        nearest[key] = (point, away, run.Speed * ratio);
    }
    var gone = _voices.Keys.Where(k => !nearest.ContainsKey(k)).ToList();
    foreach (var (key, at) in nearest) {
      if (!_voices.TryGetValue(key, out ExSoundLoop? voice))
        _voices[key] = voice =
          Renamed(gone, key.Sound, at.Point) ?? New(key.Sound);
      voice.Follow(_capi, at.Point, at.Speed, key.Sound.NominalRadS);
    }
    foreach (var key in gone)
      if (_voices.Remove(key, out ExSoundLoop? voice))
        voice.Dispose();
  }

  private static ExSoundLoop New(MpLineSound sound) =>
    new(sound.Clip, sound.Volume, sound.Range) {
      Rank = SoundRank.Line,
      BasePitch = sound.BasePitch,
      LowPass = sound.LowPass,
    };

  // A run is named by its least cell, so a shaft added at that end names it anew; its voice plays on.
  private ExSoundLoop? Renamed(
    List<(NodeKey Anchor, MpLineSound Sound)> gone,
    MpLineSound sound,
    Vec3d at
  ) {
    foreach (var key in gone)
      if (
        key.Sound == sound
        && _voices[key].Point is { } point
        && point.DistanceTo(at) <= SameLineBlocks
      ) {
        gone.Remove(key);
        _voices.Remove(key, out ExSoundLoop? voice);
        return voice;
      }
    return null;
  }
}
