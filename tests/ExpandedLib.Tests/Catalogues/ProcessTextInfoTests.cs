using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using ExpandedLib.Catalogues;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The tooltip behaviour: where it is attached, what it prints and where in the tooltip it prints it.</summary>
[Collection("WorldState")]
public sealed class ProcessTextInfoTests : System.IDisposable {
  private sealed class Described : Item {
    public override string GetItemDescText() => "DESCRIPTION\n";
  }

  private sealed class Kept : CollectibleBehavior {
    public Kept(CollectibleObject collObj)
      : base(collObj) { }

    public override void GetHeldItemInfo(
      ItemSlot inSlot,
      StringBuilder dsc,
      IWorldAccessor world,
      bool withDebugInfo
    ) => dsc.AppendLine("KEPT-LINE");
  }

  private sealed class Half(string code) : IProgressReader {
    public bool Claims(CollectibleObject collectible) =>
      collectible.Code.ToString() == code;

    public bool TryRead(
      ItemStack stack,
      [NotNullWhen(true)] out ProgressState? state
    ) {
      state = new ProgressState(
        "t:plate",
        2,
        4,
        "exlib:progress-unit-steps",
        "File it"
      );
      return true;
    }
  }

  public ProcessTextInfoTests() => TestLang.Init();

  public void Dispose() => ProcessText.Shared.Clear();

  private static Item Add(TestWorld world, string code, int id) {
    var item = new Described { Code = new AssetLocation(code), ItemId = id };
    world.Register(item);
    return item;
  }

  private static ProcessEdge Edge(string input, string output) =>
    FakeTextSource.Edge(
      input,
      output,
      action: "exlib:processtext-action-job-shear"
    );

  private static string Tooltip(Item item, TestWorld world) {
    var text = new StringBuilder();
    item.GetHeldItemInfo(
      new DummySlot(new ItemStack(item)),
      text,
      world.World,
      false
    );
    return text.ToString();
  }

  // Fails when a stack with progress also prints its action lines, or one without progress prints the progress pair.
  [Fact]
  public void Progress_hides_made_from() {
    using var world = new TestWorld();
    Item part = Add(world, "t:part", 9101);
    Item plain = Add(world, "t:plain", 9102);
    ProcessText.Shared.Register(
      new FakeTextSource(
        "a",
        Edge("t:part", "t:blank"),
        Edge("t:plain", "t:blank")
      )
    );
    ProcessText.Shared.RegisterReader(new Half("t:part"));
    ProcessText.Shared.Build(world.World);
    ProcessTextInfo.Attach(world.Api, ProcessText.Shared);

    string worked = Tooltip(part, world);
    string untouched = Tooltip(plain, world);

    Assert.Contains("exlib:progress-unfinished", worked);
    Assert.Contains("exlib:progress-next", worked);
    Assert.DoesNotContain("exlib:processtext-action-line", worked);
    Assert.Contains("exlib:processtext-action-line", untouched);
    Assert.DoesNotContain("exlib:progress-unfinished", untouched);
  }

  // Fails when the lines are appended after the description or after another behaviour's held line.
  [Fact]
  public void Lines_sit_above_the_description() {
    using var world = new TestWorld();
    Item item = Add(world, "t:part", 9101);
    item.CollectibleBehaviors = [new Kept(item)];
    ProcessText.Shared.Register(
      new FakeTextSource("a", Edge("t:part", "t:blank"))
    );
    ProcessText.Shared.Build(world.World);
    ProcessTextInfo.Attach(world.Api, ProcessText.Shared);

    string tooltip = Tooltip(item, world);

    int lines = tooltip.IndexOf(
      "exlib:processtext-action-line",
      System.StringComparison.Ordinal
    );
    Assert.True(lines >= 0);
    Assert.True(
      lines < tooltip.IndexOf("KEPT-LINE", System.StringComparison.Ordinal)
    );
    Assert.True(
      lines < tooltip.IndexOf("DESCRIPTION", System.StringComparison.Ordinal)
    );
  }

  // Fails when the behaviour goes on every collectible: the one no edge or reader names gains it.
  [Fact]
  public void Attached_only_where_an_edge_or_reader_names_it() {
    using var world = new TestWorld();
    Item made = Add(world, "t:made", 9101);
    Item taken = Add(world, "t:taken", 9102);
    Item worked = Add(world, "t:worked", 9103);
    Item other = Add(world, "t:other", 9104);
    ProcessText.Shared.Register(
      new FakeTextSource("a", Edge("t:taken", "t:made"))
    );
    ProcessText.Shared.RegisterReader(new Half("t:worked"));
    ProcessText.Shared.Build(world.World);

    int attached = ProcessTextInfo.Attach(world.Api, ProcessText.Shared);
    int again = ProcessTextInfo.Attach(world.Api, ProcessText.Shared);

    Assert.Equal(3, attached);
    Assert.Equal(0, again);
    Assert.All(
      new[] { made, taken, worked },
      i => Assert.NotNull(i.GetCollectibleBehavior<ProcessTextInfo>(false))
    );
    Assert.Null(other.GetCollectibleBehavior<ProcessTextInfo>(false));
  }
}
