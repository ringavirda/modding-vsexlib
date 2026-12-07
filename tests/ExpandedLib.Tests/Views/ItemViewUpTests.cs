using System.IO;
using System.Linq;
using ExpandedLib.Helpers;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A bulk or lump item drawn with its +Y up in the slot and on the ground.</summary>
[Collection("ItemViews")]
public class ItemViewUpTests {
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

  private static Item Probe(string kind, string shape) =>
    new() {
      Code = new AssetLocation("viewsfixture:probe"),
      Shape = new CompositeShape {
        Base = new AssetLocation("viewsfixture:item/" + shape),
      },
      Attributes = new JsonObject(
        JToken.Parse($"{{\"itemViews\":{{\"kind\":\"{kind}\"}}}}")
      ),
    };

  private static (double Gui, double Ground) Up(string kind, string shape) {
    Item probe = Probe(kind, shape);
    ItemViewSet set = ItemViews.Compute(World.Api, probe)!;
    ViewGroup group = ViewGates
      .Groups(World, "viewsfixture")
      .Single(g => g.Codes.Contains("viewsfixture:declaredlump")) with {
      Representative = probe,
      Kind = set.Kind,
      Gui = set.Gui,
      Ground = set.Ground,
    };
    return ViewGates.UpFace(group);
  }

  // Fails when Upright is skipped: the open bowl's +Y then points down in the slot or on the ground.
  [Theory]
  [InlineData("bulk")]
  [InlineData("lump")]
  public void An_open_bowl_is_drawn_open_side_up(string kind) {
    (double gui, double ground) = Up(kind, "openbowl");
    Assert.True(gui > 0, $"slot up {gui}");
    Assert.True(ground > 0.99, $"ground up {ground}");
  }
}
