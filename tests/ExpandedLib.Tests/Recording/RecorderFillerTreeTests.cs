#if GAME_GE_1_22
using ExpandedLib.DevTools;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins a structure filler's hosted behaviours in the recorder's tree and in a save: the properties JSON is
/// recorded whole with no <c>treeError</c>, a string attribute holding quotes and line breaks is recorded as its text,
/// and a world saved with the properties as a string still loads. Fails when the properties are written as a string
/// the tree cannot parse, when the recorder parses a string leaf as JSON, or when the old string form is not read.</summary>
public sealed class RecorderFillerTreeTests : System.IDisposable
{
  private static readonly BlockPos A = new(101, 64, 200);

  private static readonly BlockPos B = new(102, 64, 200);

  private const string Properties =
    "{\n  \"networkType\": \"pipe\",\n  \"face\": \"north\",\n  \"bore\": 0.5\n}";

  private readonly RecorderRig _rig = new();

  public void Dispose() => _rig.Dispose();

  private BlockEntityStructureFiller Place(
    BlockPos pos,
    FillerBehavior[]? hosted
  )
  {
    var be = new BlockEntityStructureFiller { HostedBehaviors = hosted };
    _rig.World.Place(pos, _rig.World.Filler, be);
    return be;
  }

  private static FillerBehavior[] Hosting() =>
    [
      new FillerBehavior(
        "TestMember",
        BlockFacing.NORTH,
        new JsonObject(JToken.Parse(Properties))
      ),
    ];

  [Fact]
  public void A_filler_hosting_a_behaviour_records_its_tree_with_no_error()
  {
    Place(A, Hosting());

    JObject result = RecorderTrees.Read(_rig.World.Accessor, A);

    Assert.Null(result["treeError"]);
    JObject tree = Assert.IsType<JObject>(result["tree"]);
    Assert.NotNull(tree["hostedBehaviors"]);
    Assert.Equal("TestMember", (string?)tree["hostedBehaviors"]!["c0"]);
  }

  [Fact]
  public void A_string_leaf_with_quotes_and_line_breaks_is_recorded_as_its_text()
  {
    var be = new TextEntity();
    _rig.World.Place(A, _rig.World.Filler, be);

    JObject result = RecorderTrees.Read(_rig.World.Accessor, A);

    Assert.Null(result["treeError"]);
    Assert.Equal(Properties, (string?)result["tree"]!["text"]);
  }

  [Fact]
  public void A_filler_saved_with_properties_as_a_string_loads_them()
  {
    var tree = new TreeAttribute();
    var hosted = new TreeAttribute();
    hosted.SetInt("n", 1);
    hosted.SetString("c0", "TestMember");
    hosted.SetString("f0", "north");
    hosted.SetString("p0", Properties);
    tree["hostedBehaviors"] = hosted;
    BlockEntityStructureFiller be = Place(B, null);

    be.FromTreeAttributes(tree, _rig.World.Api.World);

    FillerBehavior spec = Assert.Single(be.HostedBehaviors!);
    Assert.Equal("pipe", (string?)spec.Properties!["networkType"].AsString());
    Assert.Equal(0.5f, spec.Properties["bore"].AsFloat());
  }

  [Fact]
  public void A_filler_round_trips_its_hosted_properties_through_the_tree()
  {
    BlockEntityStructureFiller be = Place(A, Hosting());
    var tree = new TreeAttribute();
    be.ToTreeAttributes(tree);
    BlockEntityStructureFiller loaded = Place(B, null);
    Assert.IsNotType<StringAttribute>(
      ((ITreeAttribute)tree["hostedBehaviors"])["p0"]
    );

    loaded.FromTreeAttributes(tree, _rig.World.Api.World);

    FillerBehavior spec = Assert.Single(loaded.HostedBehaviors!);
    Assert.Equal("pipe", spec.Properties!["networkType"].AsString());
  }

  private sealed class TextEntity : BlockEntity
  {
    public override void ToTreeAttributes(ITreeAttribute tree) =>
      tree.SetString("text", Properties);
  }
}
#endif
