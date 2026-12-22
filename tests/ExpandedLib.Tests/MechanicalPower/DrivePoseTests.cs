using System;
using ExpandedLib.Industry.MechanicalPower;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The shared shaft-angle-to-pose function: the sense a drawn part turns in for the block's rotation, the
/// phase and frame of a clip for the drive's angle, and how far the drive still turns to a frame.</summary>
public class DrivePoseTests {
  // Fails when the face sign stops matching the one MPAnim gave a vanilla axle on each face.
  [Fact]
  public void FaceSign_is_the_sign_of_a_vanilla_axle_on_each_face() {
    foreach (BlockFacing face in BlockFacing.ALLFACES) {
      int old = face.Axis switch {
        EnumAxis.X => face.Normali.X,
        EnumAxis.Y => -face.Normali.Y,
        _ => face.Normali.Z,
      };
      Assert.Equal(
        old,
        DrivePose.FaceSign(face.Normali.X, face.Normali.Y, face.Normali.Z)
      );
    }
  }

  // Fails when the quarter turns go the wrong way round: rotation 90 must take the drawing's +x north.
  [Theory]
  [InlineData(DrawnAxis.X, 0f, 1, 0)]
  [InlineData(DrawnAxis.X, 90f, 0, -1)]
  [InlineData(DrawnAxis.X, 180f, -1, 0)]
  [InlineData(DrawnAxis.X, 270f, 0, 1)]
  [InlineData(DrawnAxis.Z, 0f, 0, 1)]
  [InlineData(DrawnAxis.Z, 90f, 1, 0)]
  [InlineData(DrawnAxis.Z, 180f, 0, -1)]
  [InlineData(DrawnAxis.Z, 270f, -1, 0)]
  [InlineData(DrawnAxis.X, -90f, 0, 1)]
  [InlineData(DrawnAxis.X, 450f, 0, -1)]
  public void Direction_turns_the_drawn_axis_with_the_block(
    DrawnAxis axis,
    float rotateY,
    int x,
    int z
  ) => Assert.Equal((x, 0, z), DrivePose.Direction(axis, rotateY));

  // Fails when Sense stops reproducing the sign tables the machines kept on their own: the lathe's train
  // (-cos + sin), the bench's nail cutter (cos - sin), the riveter and bolt cutter (cos + sin).
  [Theory]
  [InlineData(0f)]
  [InlineData(90f)]
  [InlineData(180f)]
  [InlineData(270f)]
  public void Sense_reproduces_the_per_machine_sign_tables(float rotateY) {
    float r = rotateY * GameMath.DEG2RAD;
    int cos = (int)MathF.Round(MathF.Cos(r));
    int sin = (int)MathF.Round(MathF.Sin(r));
    Assert.Equal(
      -cos + sin,
      DrivePose.Sense(DrawnAxis.X, rotateY, keyedAgainst: true)
    );
    Assert.Equal(cos - sin, DrivePose.Sense(DrawnAxis.X, rotateY));
    Assert.Equal(cos + sin, DrivePose.Sense(DrawnAxis.Z, rotateY));
  }

  // Fails when the phase is not folded into one pass, or a clip keyed over two turns uses the wrapped angle.
  [Theory]
  [InlineData(0d, 0d)]
  [InlineData(Math.PI, Math.PI / 2)]
  [InlineData(3 * Math.PI, 3 * Math.PI / 2)]
  [InlineData(5 * Math.PI, Math.PI / 2)]
  [InlineData(-Math.PI, 3 * Math.PI / 2)]
  public void Phase_folds_a_two_turn_clip_into_one_pass(
    double angle,
    double phase
  ) =>
    Assert.Equal(
      phase,
      DrivePose.Phase(angle, 1, new DriveClip(60, 4 * Math.PI)),
      9
    );

  // Fails when a negative sense does not mirror the phase.
  [Fact]
  public void A_negative_sense_mirrors_the_phase() =>
    Assert.Equal(
      Math.Tau - 1d,
      DrivePose.Phase(1d, -1, DriveClip.OneTurn(30)),
      9
    );

  // Fails when a frame rounds up to the clip's length instead of folding back to 0.
  [Fact]
  public void A_phase_a_hair_short_of_a_pass_lands_on_frame_0() {
    float frame = DrivePose.Frame(Math.Tau - 1e-12, 30);
    Assert.True(frame < 30f);
  }

  // Fails when the frame stops following the clip's frames per turn: 30 frames a turn of a 60-frame clip.
  [Theory]
  [InlineData(0d, 0f)]
  [InlineData(Math.PI, 15f)]
  [InlineData(2 * Math.PI, 30f)]
  [InlineData(4 * Math.PI, 0f)]
  public void Frame_follows_the_frames_per_turn(double angle, float frame) =>
    Assert.Equal(
      frame,
      DrivePose.Frame(angle, 1, DriveClip.ByFramesPerTurn(60, 30)),
      4
    );

  // Fails when a clip of one frame or none answers anything but frame 0.
  [Fact]
  public void A_clip_of_one_frame_stands_at_0() =>
    Assert.Equal(0f, DrivePose.Frame(2d, 1));

  // Fails when the progress frame runs past the clip's last key or below its first.
  [Theory]
  [InlineData(-1d, 0f)]
  [InlineData(0d, 0f)]
  [InlineData(0.5d, 29.5f)]
  [InlineData(1d, 59f)]
  [InlineData(2d, 59f)]
  public void ProgressFrame_runs_from_the_first_key_to_the_last(
    double progress,
    float frame
  ) => Assert.Equal(frame, DrivePose.ProgressFrame(progress, 60), 4);

  // Fails when the drive radians to a frame ignore the clip's gearing, or a phase on the target answers 0.
  [Fact]
  public void DriveToReach_counts_in_drive_radians_and_takes_a_whole_pass_on_the_target() {
    var crank = new DriveClip(60, 2 * Math.Tau);
    Assert.Equal(
      Math.PI,
      DrivePose.DriveToReach(0d, Math.PI / 2, true, crank),
      9
    );
    Assert.Equal(
      3 * Math.PI,
      DrivePose.DriveToReach(0d, Math.PI / 2, false, crank),
      9
    );
    Assert.Equal(2 * Math.Tau, DrivePose.DriveToReach(1d, 1d, true, crank), 9);
  }

  // Fails when the tolerance on the target is not counted in drive radians.
  [Fact]
  public void DriveToReach_takes_a_whole_pass_within_the_tolerance() {
    var stroke = new DriveClip(60, Math.Tau);
    Assert.Equal(
      Math.Tau,
      DrivePose.DriveToReach(1d - 5e-5, 1d, true, stroke, 1e-4),
      9
    );
  }

  // Fails when a crossing is missed across the wrap, or counted for a step of nothing.
  [Theory]
  [InlineData(0.5d, 1.5d, 1d, true)]
  [InlineData(0.5d, 0.9d, 1d, false)]
  [InlineData(6d, 0.5d, 0.2d, true)]
  [InlineData(1d, 1d, 1d, false)]
  [InlineData(1d, 1.5d, 1d, false)]
  [InlineData(0.5d, 1d, 1d, true)]
  public void Crossed_reads_the_step_the_short_way_forward(
    double previous,
    double now,
    double target,
    bool crossed
  ) => Assert.Equal(crossed, DrivePose.Crossed(previous, now, target));
}
