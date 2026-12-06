using System;
using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Helpers;
using ExpandedLib.Industry.MechanicalPower;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The belt projection's pure parts: what is drawable, its mesh, colour and mark, and the stage it registers at.</summary>
public class BeltProjectionTests {
  private const float SmallRim = 0.48f;
  private const float LargeRim = 0.98f;

  private static BeltStrap Strap(
    BeltPulley to,
    bool crossed = false,
    bool refused = false
  ) =>
    new(
      new BeltPulley(new BlockPos(10, 10, 10), EnumAxis.X, 1),
      to,
      SmallRim,
      LargeRim,
      crossed,
      refused
    );

  private static BeltPulley At(
    int x,
    int y,
    int z,
    EnumAxis axis = EnumAxis.X
  ) => new(new BlockPos(x, y, z), axis, 2);

  // Fails when Drawable returns false always.
  [Fact]
  public void A_strap_in_one_plane_clear_of_the_rims_is_drawable() =>
    Assert.True(BeltProjection.Drawable(Strap(At(10, 13, 10))));

  // Fails when the axis guard is dropped.
  [Fact]
  public void A_strap_across_axes_is_not_drawable() =>
    Assert.False(BeltProjection.Drawable(Strap(At(10, 13, 10, EnumAxis.Z))));

  // Fails when the along-axis guard is dropped.
  [Fact]
  public void A_strap_out_of_the_plane_is_not_drawable() =>
    Assert.False(BeltProjection.Drawable(Strap(At(12, 13, 10))));

  // Fails when the rim-clearance guard is dropped.
  [Fact]
  public void A_strap_whose_rims_meet_is_not_drawable() =>
    Assert.False(BeltProjection.Drawable(Strap(At(10, 11, 10))));

  // Fails when Crossed is not passed on or the rims are swapped.
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void The_mesh_is_the_belts_mesh_open_and_crossed(bool crossed) {
    BeltStrap strap = Strap(At(10, 13, 12), crossed);

    MeshData expected = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, 3, 2),
      SmallRim,
      LargeRim,
      crossed
    );
    MeshData mesh = BeltProjection.Mesh(strap);

    Assert.Equal(expected.VerticesCount, mesh.VerticesCount);
    Assert.Equal(
      expected.xyz.Take(expected.VerticesCount * 3),
      mesh.xyz.Take(mesh.VerticesCount * 3)
    );
  }

  // Fails when Color returns Joined always.
  [Fact]
  public void A_refused_strap_takes_the_refused_colour() =>
    Assert.Equal(
      ProjectionColors.Refused,
      BeltProjection.Color(Strap(At(10, 13, 10), refused: true))
    );

  // Fails when Color returns Refused always.
  [Fact]
  public void An_accepted_strap_takes_the_joined_colour() =>
    Assert.Equal(
      ProjectionColors.Joined,
      BeltProjection.Color(Strap(At(10, 13, 10)))
    );

  // Fails when the mark takes the strap's far cell, or plain Joined.
  [Fact]
  public void The_mark_is_the_held_cell_in_the_marked_joined_colour() {
    var aim = new BeltAim(new BlockPos(10, 10, 10), Strap(At(10, 13, 10)), "x");

    (var cells, var colors) = BeltProjection.Mark(aim);

    Assert.Equal([new BlockPos(10, 10, 10)], cells);
    Assert.Equal([ProjectionColors.Marked(ProjectionColors.Joined)], colors);
  }

  // Fails when the renderer registers at Opaque.
  [Fact]
  public void The_projection_draws_after_oit_and_after_vanillas_users() {
    var capi = Substitute.For<ICoreClientAPI>();

    var projection = new BeltProjection(capi, _ => null);

    capi.Event.Received()
      .RegisterRenderer(
        projection,
        EnumRenderStage.AfterOIT,
        Arg.Any<string>()
      );
    Assert.True(projection.RenderOrder > 0.7);
  }
}
