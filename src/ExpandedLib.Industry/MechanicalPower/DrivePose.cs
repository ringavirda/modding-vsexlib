using System;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>An axis of a shape's own frame, the way a drawn shaft lies in the drawing before the block turns it.</summary>
public enum DrawnAxis {
  /// <summary>The drawing's x axis, east at rotation 0.</summary>
  X,

  /// <summary>The drawing's y axis, up.</summary>
  Y,

  /// <summary>The drawing's z axis, south at rotation 0.</summary>
  Z,
}

/// <summary>
/// A clip that a drive shaft plays: how many frames it has and how far the shaft turns in one pass of them.
/// </summary>
/// <param name="Frames">Frames in one pass of the clip, 1 or more.</param>
/// <param name="DriveRadPerPass">Radians the drive shaft turns in one pass of the clip, above 0: 2 pi for a clip keyed
/// over one turn, 4 pi for one keyed over two, the crank ratio times 2 pi for a crank geared down.</param>
public readonly record struct DriveClip(int Frames, double DriveRadPerPass) {
  /// <summary>A clip keyed over one turn of the drive.</summary>
  public static DriveClip OneTurn(int frames) => new(frames, Math.Tau);

  /// <summary>A clip of <paramref name="frames"/> frames that advances <paramref name="framesPerTurn"/> of them for
  /// each turn of the drive.</summary>
  public static DriveClip ByFramesPerTurn(int frames, double framesPerTurn) =>
    new(frames, Math.Tau * frames / framesPerTurn);

  /// <summary>The frame of this clip at <paramref name="phase"/>.</summary>
  public float FrameAt(double phase) => DrivePose.Frame(phase, Frames);

  /// <summary>The phase of a frame of this clip, radians of the pass.</summary>
  public double PhaseOf(float frame) => frame / (double)Frames * Math.Tau;
}

/// <summary>
/// The one function from a drive shaft's angle to the pose of what it drives: the sense the drawn part turns in for
/// the block's rotation, its phase through a clip, the clip's frame, and how far the shaft still turns to a frame.
/// It uses no game types and reads no world, so the server, the client renderer and an editor give the same answer
/// for the same angle.
/// </summary>
/// <remarks>
/// The phase is the drive's angle times the sense, folded into one pass of the clip and written as radians of that
/// pass, 0 up to 2 pi. Frame 0 is the drive at angle 0. Angles are the network's signed, unwrapped angle; a clip
/// keyed over more than one turn needs the unwrapped angle, since the wrapped one would jump at each turn.
/// </remarks>
public static class DrivePose {
  /// <summary>The sense of a vanilla axle whose positive end points along <paramref name="x"/>, <paramref name="y"/>,
  /// <paramref name="z"/> in the world: +1 east, south and down, -1 west, north and up.</summary>
  /// <param name="x">The direction's x, -1, 0 or 1.</param>
  /// <param name="y">The direction's y, -1, 0 or 1.</param>
  /// <param name="z">The direction's z, -1, 0 or 1.</param>
  /// <returns>+1 or -1; +1 for the zero vector.</returns>
  public static int FaceSign(int x, int y, int z) =>
    x != 0 ? Math.Sign(x)
    : y != 0 ? -Math.Sign(y)
    : z != 0 ? Math.Sign(z)
    : 1;

  /// <summary>Where the block's rotation about Y puts <paramref name="axis"/>'s positive end, as a world direction.</summary>
  /// <param name="axis">The drawn axis.</param>
  /// <param name="rotateYDeg">The shape's rotation about Y, a multiple of 90 degrees; other values are rounded to
  /// the nearest quarter turn.</param>
  /// <returns>The direction: rotation 90 takes the drawing's +x to north and its +z to east.</returns>
  public static (int X, int Y, int Z) Direction(DrawnAxis axis, float rotateYDeg) {
    int quarter = (int)Mod(Math.Round(rotateYDeg / 90.0), 4);
    (int x, int z) = axis switch {
      DrawnAxis.X => (1, 0),
      DrawnAxis.Z => (0, 1),
      _ => (0, 0),
    };
    if (axis == DrawnAxis.Y)
      return (0, 1, 0);
    // Right-handed about +y: x' = x cos + z sin, z' = -x sin + z cos.
    for (int i = 0; i < quarter; i++)
      (x, z) = (z, -x);
    return (x, 0, z);
  }

  /// <summary>The sense a part drawn turning about <paramref name="axis"/> turns in, against the drive's angle, once
  /// the block is turned by <paramref name="rotateYDeg"/>: multiply the drive's angle by it.</summary>
  /// <param name="axis">The axis the drawn shaft lies on in the shape.</param>
  /// <param name="rotateYDeg">The shape's rotation about Y, a multiple of 90 degrees.</param>
  /// <param name="keyedAgainst">True when the clip is keyed turning the opposite way to a vanilla axle on the face
  /// the axis's positive end points to.</param>
  /// <returns>+1 or -1.</returns>
  public static int Sense(DrawnAxis axis, float rotateYDeg, bool keyedAgainst = false) {
    (int x, int y, int z) = Direction(axis, rotateYDeg);
    int sign = FaceSign(x, y, z);
    return keyedAgainst ? -sign : sign;
  }

  /// <summary>The phase of <paramref name="clip"/> that the drive's angle stands for.</summary>
  /// <param name="driveAngleRad">The drive's signed, unwrapped angle, radians.</param>
  /// <param name="sense">+1 or -1, from <see cref="Sense"/> or a face's sign.</param>
  /// <param name="clip">The clip the drive plays.</param>
  /// <returns>Radians of the pass, 0 up to 2 pi.</returns>
  public static double Phase(double driveAngleRad, int sense, DriveClip clip) =>
    Wrap(sense * driveAngleRad / clip.DriveRadPerPass * Math.Tau);

  /// <summary>The frame a phase stands at in a clip of <paramref name="frames"/> frames.</summary>
  /// <param name="phase">Radians of the pass; any value, folded into one pass.</param>
  /// <param name="frames">Frames in the clip; 1 or less gives frame 0.</param>
  /// <returns>0 up to <paramref name="frames"/>, never <paramref name="frames"/> itself.</returns>
  public static float Frame(double phase, int frames) {
    if (frames <= 1)
      return 0f;
    float frame = (float)Mod(phase / Math.Tau * frames, frames);
    // A phase a rounding short of a whole pass lands on frames itself, one past the clip's last index.
    return frame < frames ? frame : 0f;
  }

  /// <summary>The frame of <paramref name="clip"/> for the drive's angle.</summary>
  /// <param name="driveAngleRad">The drive's signed, unwrapped angle, radians.</param>
  /// <param name="sense">+1 or -1.</param>
  /// <param name="clip">The clip the drive plays.</param>
  public static float Frame(double driveAngleRad, int sense, DriveClip clip) =>
    Frame(Phase(driveAngleRad, sense, clip), clip.Frames);

  /// <summary>The frame a clip held at the progress of a job stands at: the first at 0, the last at 1.</summary>
  /// <param name="progress">0 to 1; values outside are clamped.</param>
  /// <param name="frames">Frames in the clip, 1 or more.</param>
  public static float ProgressFrame(double progress, int frames) =>
    (float)(Math.Clamp(progress, 0d, 1d) * Math.Max(frames - 1, 0));

  /// <summary>Radians of pass from <paramref name="phase"/> on to <paramref name="target"/>, turning the way the
  /// phase moves.</summary>
  /// <param name="phase">The phase now, radians of the pass.</param>
  /// <param name="target">The phase to reach, radians of the pass.</param>
  /// <param name="forward">True when the phase rises; false when it falls.</param>
  /// <returns>0 up to 2 pi; 0 when the phase stands on the target.</returns>
  public static double Ahead(double phase, double target, bool forward) =>
    Wrap(forward ? target - phase : phase - target);

  /// <summary>Radians of the drive's own turn until <paramref name="clip"/> next reaches <paramref name="target"/>.</summary>
  /// <param name="phase">The phase now.</param>
  /// <param name="target">The phase to reach.</param>
  /// <param name="forward">True when the phase rises.</param>
  /// <param name="clip">The clip, for the drive's radians per pass.</param>
  /// <param name="onWithinDriveRad">Drive radians within which the phase counts as standing on the target; such a
  /// phase answers a whole pass, so a strike just made is not made again.</param>
  /// <returns>Drive radians, above 0 and at most one pass of the drive.</returns>
  public static double DriveToReach(
    double phase,
    double target,
    bool forward,
    DriveClip clip,
    double onWithinDriveRad = 0d
  ) {
    double ahead = Ahead(phase, target, forward) / Math.Tau * clip.DriveRadPerPass;
    return ahead <= onWithinDriveRad ? clip.DriveRadPerPass : ahead;
  }

  /// <summary>Whether a phase stepped from <paramref name="previous"/> on to <paramref name="now"/> passed
  /// <paramref name="target"/>, the step taken the short way forward.</summary>
  /// <param name="previous">The phase before the step.</param>
  /// <param name="now">The phase after it; behind <paramref name="previous"/> when the step wrapped.</param>
  /// <param name="target">The phase watched for.</param>
  /// <returns>True when the target lies after <paramref name="previous"/> and no later than <paramref name="now"/>;
  /// false for a step of nothing.</returns>
  public static bool Crossed(double previous, double now, double target) {
    double step = Wrap(now - previous);
    double to = Wrap(target - previous);
    return step > 0d && to > 0d && to <= step;
  }

  /// <summary>Folds <paramref name="radians"/> into 0 up to 2 pi.</summary>
  public static double Wrap(double radians) {
    double wrapped = Mod(radians, Math.Tau);
    return wrapped < Math.Tau ? wrapped : 0d;
  }

  private static double Mod(double value, double by) => value - by * Math.Floor(value / by);
}
