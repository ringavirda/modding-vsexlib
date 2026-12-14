using System;
using System.IO;
using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A declared <c>itemViews.grip</c> on the cranked fixture tool: where the hand closes, which side is up, the box
/// the item is held in, G14's grip rule and the builder's entries.</summary>
[Collection("ItemViews")]
public class ItemViewHandGripTests {
  private static readonly Vec3d Grip = new(1.8, 2.26, 8);

  private static string Fixture =>
    Path.Combine(
      RepoPaths.Root,
      "tests",
      "ExpandedLib.Tests",
      "Helpers",
      "Views",
      "Fixtures",
      "viewsfixture"
    );

  private static TestWorld World => GameWorlds.Get([Fixture]);

  private static Item Cranked =>
    World.World.GetItem(new AssetLocation("viewsfixture:crankedtool"));

  private static ViewGroup Group =>
    ViewGates
      .Groups(World, "viewsfixture")
      .Single(g => g.Codes.Contains("viewsfixture:crankedtool"));

  private static Item WithViews(string views) =>
    new() {
      Code = new AssetLocation("viewsfixture:probe"),
      Shape = Cranked.Shape,
      Attributes = new JsonObject(JToken.Parse($"{{\"itemViews\":{views}}}")),
    };

  private static SeraphPose Pose(ViewGroup group) =>
    SeraphPose.At(World.Api, ViewGates.HeldClip(World, group.Held));

  private static double Miss(ViewGroup group) {
    double[] g = ViewGates.GripPoint(group.Hand, Pose(group));
    return (new Vec3d(g[0], g[1], g[2]) - Grip).Length();
  }

  // Fails when the declared grip is ignored for the hand's origin: the hand then closes at the box's grip point.
  [Fact]
  public void The_declared_grip_lands_on_the_hand_and_G14_passes() {
    ViewGroup group = Group;
    Assert.True(Miss(group) < 0.01, $"the hand closes {Miss(group)} off");
    GateReading g14 = ViewGates
      .Rules(World, group)
      .Single(r => r.Gate == "G14");
    Assert.True(g14.Pass, g14.Detail);
  }

  // Fails when GripUp returns the lay unchanged: the handle then lies beside the blade, not above it.
  [Fact]
  public void The_handle_centre_is_held_above_the_blade_centre() {
    ViewGroup group = Group;
    Mat4 m = ViewMatrices.Hand(group.Hand, Pose(group));
    Vec3d handle = m.Apply(new Vec3d(2.3, 2.86, 8.0) / 16);
    Vec3d blade = m.Apply(new Vec3d(5.5, 0.45, 8.0) / 16);
    Assert.True(handle.Y > blade.Y + 0.01, $"{handle.Y} against {blade.Y}");
  }

  // Fails when BoxOf drops the shape frame for a tipped item: the box then takes the tilted frame of the least volume.
  [Fact]
  public void A_tipped_item_is_boxed_along_the_shapes_axes() {
    CollectibleViews.ViewBox box = CollectibleViews.BoxOf(World.Api, Cranked)!;
    Assert.True(IsIdentity(box), "the declared box is tilted");
    Assert.False(
      IsIdentity(CollectibleViews.ItemBox(World.Api, Cranked.Shape)!),
      "the unframed box is not tilted, so the fixture proves nothing"
    );
  }

  private static bool IsIdentity(CollectibleViews.ViewBox box) =>
    box
      .Axes.Select(
        (a, k) =>
          Math.Abs(a.X - (k == 0 ? 1 : 0)) < 1e-6
          && Math.Abs(a.Y - (k == 1 ? 1 : 0)) < 1e-6
          && Math.Abs(a.Z - (k == 2 ? 1 : 0)) < 1e-6
      )
      .All(same => same);

  // Fails when G14 does not read the declared grip: the hand computed without one closes off the handle, and passes.
  [Fact]
  public void A_hand_computed_without_the_grip_fails_G14() {
    ViewGroup group = Group;
    ItemViewSet bare = ItemViews.Compute(
      World.Api,
      WithViews("{\"kind\":\"lump\",\"tip\":\"+x\"}")
    )!;
    ViewGroup off = group with { Hand = bare.TpHand };
    Assert.True(Miss(off) > ViewGates.HandGripVoxels);
    GateReading g14 = ViewGates.Rules(World, off).Single(r => r.Gate == "G14");
    Assert.False(g14.Pass);
    Assert.Contains("declared grip", g14.Detail);
  }

  // Fails when HandGrip replaces the whole itemViews object and drops the kind, or Views drops the grip.
  [Fact]
  public void HandGrip_and_Views_keep_each_others_entries_in_either_order() {
    JToken ViewsOf(ExItemDef d) => d.ToJson()["attributes"]!["itemViews"]!;

    JToken first = ViewsOf(
      ExItemDef
        .Create("viewsfixture", "a", "a")
        .HandGrip(Grip)
        .Views(ItemViewKind.Lump, "+x")
    );
    JToken second = ViewsOf(
      ExItemDef
        .Create("viewsfixture", "b", "b")
        .Views(ItemViewKind.Lump, "+x")
        .HandGrip(Grip)
    );

    foreach (JToken views in new[] { first, second }) {
      Assert.Equal([1.8, 2.26, 8d], views["grip"]!.Select(t => (double)t));
      Assert.Equal("lump", (string?)views["kind"]);
      Assert.Equal("+x", (string?)views["tip"]);
    }
  }

  // Fails when a grip that is not three numbers is read as none or accepted.
  [Theory]
  [InlineData("[1,2]")]
  [InlineData("[\"a\",0,0]")]
  [InlineData("[1,null,3]")]
  [InlineData("[\"1\",\"2\",\"3\"]")]
  public void A_grip_that_is_not_three_numbers_is_refused(string value) {
    Assert.Throws<ArgumentException>(() =>
      ItemViews.Compute(
        World.Api,
        WithViews($"{{\"kind\":\"lump\",\"tip\":\"+x\",\"grip\":{value}}}")
      )
    );
  }
}
