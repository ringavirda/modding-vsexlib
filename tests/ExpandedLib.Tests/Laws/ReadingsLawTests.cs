#if GAME_GE_1_22
using System.Linq;
using System.Text;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The readings law against small machines whose block info drops the principal's readings
/// on a body box, on a control box, or nowhere.</summary>
public class ReadingsLawTests
{
  private static readonly System.Reflection.Assembly[] Exlib =
  [
    typeof(BlockStructureFiller).Assembly,
  ];

  private static readonly Cuboidf Slab = new(0f, 0f, 0f, 1f, 0.5f, 1f);
  private static readonly Cuboidf Dial = new(
    0.25f,
    0.5f,
    0.25f,
    0.75f,
    1f,
    0.75f
  );

  private static void Prepare(TestWorld world)
  {
    world.RegisterClass("test-readingsblock", typeof(ReadingsBlock));
    world.RegisterClass("test-readingsentity", typeof(ReadingsEntity));
  }

  private static BlockLaws.Law Run(
    string readings,
    bool dropsOnBody = false,
    string? dropsOnControl = null
  )
  {
    var principal = new CellBoxes(
      [Slab],
      [Slab, Dial],
      [new ControlBox("dial", Dial)]
    );
    var row = new JObject();
    principal.WriteTo(row);
    ExBlockDef def = ExBlockDef
      .Create("test", "gauge")
      .Class("test-readingsblock")
      .EntityClass("test-readingsentity")
      .SideVariant()
      .FillerOffsets([new FillerCellSpec(1, 0, 0)])
      .Attribute(
        "controls",
        new JArray(
          new JObject
          {
            ["id"] = "dial",
            ["kind"] = "hud",
            ["alsoIds"] = new JArray(),
            ["stage"] = 0,
          }
        )
      )
      .Attribute("principalCell", row)
      .Attribute("readings", readings)
      .Attribute("dropsOnBody", dropsOnBody)
      .Attribute("dropsOnControl", dropsOnControl ?? "");
    return ReadingsLaw.Run(BlockLaws.Stand([def], Exlib, Prepare), "test");
  }

  // Fails when the law stops reading the info of a box with no control id.
  [Fact]
  [PlantedDefect(typeof(ReadingsLaw), nameof(ReadingsLaw.Run))]
  public void A_body_box_whose_info_lacks_the_readings_is_named()
  {
    BlockLaws.Law law = Run("Pressure: 3", dropsOnBody: true);

    string finding = Assert.Single(law.Findings);
    Assert.Contains("box ", finding);
    Assert.DoesNotContain("control dial", finding);
  }

  // Fails when the law stops aiming at a control's box, so a control whose info carries its own text
  // but drops the readings passes.
  [Fact]
  [PlantedDefect(typeof(ReadingsLaw), nameof(ReadingsLaw.Run))]
  public void A_control_box_whose_info_drops_the_readings_is_named()
  {
    BlockLaws.Law law = Run("Pressure: 3", dropsOnControl: "dial");

    string finding = Assert.Single(law.Findings);
    Assert.Contains("control dial in its cell", finding);
    Assert.DoesNotContain("box 0", finding);
  }

  // Fails when a block with empty readings is judged, which reads its boxes.
  [Fact]
  [PlantedDefect(typeof(ReadingsLaw), nameof(ReadingsLaw.Run))]
  public void A_block_with_no_readings_is_skipped()
  {
    BlockLaws.Law law = Run("", dropsOnBody: true);

    Assert.Equal(1, law.Blocks);
    Assert.Equal(0, law.Cases);
    Assert.Empty(law.Findings);
  }

  // Fails when the law reports a box whose info holds the readings.
  [Fact]
  [PlantedDefect(typeof(ReadingsLaw), nameof(ReadingsLaw.Run))]
  public void A_machine_that_shows_its_readings_everywhere_is_left_alone()
  {
    BlockLaws.Law law = Run("Pressure: 3");

    Assert.True(law.Cases >= 2);
    Assert.Empty(law.Findings);
  }

  private sealed class ReadingsEntity : BlockEntity
  {
    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc) =>
      dsc.AppendLine(Block.Attributes["readings"].AsString());
  }

  private sealed class ReadingsBlock : BlockFilledMegastructure
  {
    public override string GetPlacedBlockInfo(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer forPlayer
    )
    {
      string? id = forPlayer.CurrentBlockSelection?.SelectionBoxId;
      if (
        id == null && Attributes["dropsOnBody"].AsBool()
        || id != null && id == Attributes["dropsOnControl"].AsString()
      )
        return "Turn the dial";
      return base.GetPlacedBlockInfo(world, pos, forPlayer);
    }
  }
}
#endif
