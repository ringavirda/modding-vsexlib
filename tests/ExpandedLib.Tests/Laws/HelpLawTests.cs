#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Machines;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The help law against small machines whose help and clicks disagree one way each, and
/// one whose help and clicks agree.</summary>
public class HelpLawTests
{
  private static readonly System.Reflection.Assembly[] Exlib =
  [
    typeof(BlockStructureFiller).Assembly,
  ];

  private static readonly Cuboidf Slab = new(0f, 0f, 0f, 1f, 0.5f, 1f);
  private static readonly Cuboidf Tap = new(
    0.25f,
    0.5f,
    0.25f,
    0.75f,
    1f,
    0.75f
  );
  private static readonly Cuboidf Bell = new(0f, 0.5f, 0f, 0.2f, 1f, 0.2f);
  private static readonly Cuboidf Gear = new(0.8f, 0.5f, 0.8f, 1f, 1f, 1f);
  private static readonly Cuboidf Valve = new(0f, 0.5f, 0.8f, 0.2f, 1f, 1f);

  private static void Prepare(TestWorld world)
  {
    world.RegisterClass("test-switchboard", typeof(Switchboard));
    world.RegisterClass("test-windowed", typeof(Windowed));
  }

  private static BlockLaws.Law Run(ExBlockDef def) =>
    HelpLaw.Run(BlockLaws.Stand([def], Exlib, Prepare), "test");

  private static JArray Table() =>
    new(
      new[]
      {
        ("tap", "hud"),
        ("bell", "hud"),
        ("gear", "part"),
        ("valve", "hud"),
      }.Select(r => new JObject
      {
        ["id"] = r.Item1,
        ["kind"] = r.Item2,
        ["alsoIds"] = new JArray(),
        ["stage"] = 0,
      })
    );

  private static ExBlockDef Machine(
    string code,
    string[] acts,
    string[] errors,
    params (string Id, string Action)[] lines
  ) => Machine(code, acts, errors, [], lines);

  private static ExBlockDef Machine(
    string code,
    string[] acts,
    string[] errors,
    string[] opens,
    params (string Id, string Action)[] lines
  )
  {
    var principal = new CellBoxes(
      [Slab],
      [Slab, Tap, Bell, Gear, Valve],
      [
        new ControlBox("tap", Tap),
        new ControlBox("bell", Bell),
        new ControlBox("gear", Gear),
        new ControlBox("valve", Valve),
      ]
    );
    var row = new JObject();
    principal.WriteTo(row);
    return ExBlockDef
      .Create("test", code)
      .Class("test-switchboard")
      .EntityClass("test-windowed")
      .SideVariant()
      .FillerOffsets([new FillerCellSpec(1, 0, 0)])
      .Attribute("controls", Table())
      .Attribute("principalCell", row)
      .Attribute("acts", new JArray(acts))
      .Attribute("errors", new JArray(errors))
      .Attribute("opens", new JArray(opens))
      .Attribute(
        "lines",
        new JArray(
          lines.Select(l => new JObject
          {
            ["id"] = l.Id,
            ["action"] = l.Action,
          })
        )
      );
  }

  private static bool Names(BlockLaws.Law law, params string[] parts) =>
    law.Findings.Any(f => parts.All(f.Contains));

  // Fails when the law stops asking a control that answers an empty hand for a help line.
  [Fact]
  [PlantedDefect(typeof(HelpLaw), nameof(HelpLaw.Run))]
  public void A_control_that_answers_an_empty_hand_with_no_help_line_is_named()
  {
    BlockLaws.Law law = Run(
      Machine("silent", ["valve", "tap"], [], ("tap", "test:tap"))
    );

    Assert.Equal(1, law.Blocks);
    Assert.Single(law.Findings);
    Assert.True(
      Names(law, "control valve", "offers no help line", "up", "north")
    );
  }

  // Fails when the law stops clicking the lines a part or a box with no id offers.
  [Fact]
  [PlantedDefect(typeof(HelpLaw), nameof(HelpLaw.Run))]
  public void A_line_on_a_part_whose_click_changes_nothing_is_named()
  {
    BlockLaws.Law law = Run(Machine("spins", [], [], ("gear", "test:spin")));

    Assert.Single(law.Findings);
    Assert.True(
      Names(law, "\"test:spin\"", "control gear", "(part)", "up face")
    );
  }

  // Fails when the law stops clicking the lines a control offers, or counts an ingame error as a
  // change.
  [Fact]
  [PlantedDefect(typeof(HelpLaw), nameof(HelpLaw.Run))]
  public void A_line_on_a_control_whose_click_changes_nothing_is_named()
  {
    BlockLaws.Law law = Run(
      Machine(
        "idle",
        ["valve"],
        ["bell"],
        ("tap", "test:take"),
        ("bell", "test:ring"),
        ("valve", "test:open")
      )
    );

    Assert.Equal(2, law.Findings.Count(f => f.Contains("changed nothing")));
    Assert.True(Names(law, "\"test:take\"", "control tap"));
    Assert.True(Names(law, "\"test:ring\"", "control bell"));
    Assert.DoesNotContain(law.Findings, f => f.Contains("test:open"));
  }

  // Fails when the law asks a control that refuses an empty hand, a held-item control, for a line, or
  // judges a line that works.
  [Fact]
  [PlantedDefect(typeof(HelpLaw), nameof(HelpLaw.Run))]
  public void Lines_that_work_and_controls_that_refuse_are_left_alone()
  {
    BlockLaws.Law law = Run(Machine("tidy", ["tap"], [], ("tap", "test:tap")));

    Assert.Equal(1, law.Blocks);
    Assert.True(law.Cases > 0);
    Assert.Empty(law.Findings);
  }

  // Fails when the law stops counting a click that reaches the station's window toggle as an answer
  // to the line that opens the window, or counts a click that does not reach it.
  [Fact]
  [PlantedDefect(typeof(HelpLaw), nameof(HelpLaw.Run))]
  public void A_line_that_opens_a_station_window_is_answered_at_the_toggle()
  {
    BlockLaws.Law law = Run(
      Machine(
        "opener",
        [],
        [],
        ["valve"],
        ("valve", "test:open"),
        ("bell", "test:shut")
      )
    );

    Assert.Single(law.Findings);
    Assert.True(Names(law, "\"test:shut\"", "control bell"));
  }

  // Fails when a place line that lists no items is clicked empty-handed instead of judged by a
  // placeable block landing, or when a landing is not what answers it.
  [Fact]
  [PlantedDefect(typeof(HelpLaw), nameof(HelpLaw.Run))]
  public void A_place_line_with_no_items_is_answered_when_a_block_lands()
  {
    BlockLaws.Law law = Run(
      Machine(
        "placer",
        [],
        [],
        ("bell", "test:bench-place"),
        ("tap", "test:bench-put")
      )
    );

    Assert.Single(law.Findings);
    Assert.True(Names(law, "\"test:bench-put\"", "control tap"));
  }

  // Fails when a cell that declares no selection box is left unclicked, so the lines it offers
  // are never asked to change anything.
  [Fact]
  [PlantedDefect(typeof(HelpLaw), nameof(HelpLaw.Run))]
  public void A_line_on_a_cell_with_no_selection_box_is_still_judged()
  {
    var row = new JObject();
    new CellBoxes([Slab], [], [new ControlBox("tap", Tap)]).WriteTo(row);
    ExBlockDef def = Machine("bare", [], [], ("", "test:flat"))
      .Attribute("principalCell", row);

    BlockLaws.Law law = Run(def);

    Assert.True(Names(law, "\"test:flat\"", "box with no id"));
  }

  #region Text and icon rows

  private static readonly HashSet<string> Tools =
  [
    "shovel",
    "hammer",
    "wrench",
    "iron hammer",
  ];

  private static List<(string Name, string? Tool)> Stacks(
    params (string Name, string? Tool)[] stacks
  ) => [.. stacks];

  // Fails when the row named is dropped from the law, or any other row also reads the input.
  [Theory]
  [InlineData("Lower the top roll to its working position", "HT1")]
  [InlineData("Take the key, then the face", "HT2")]
  [InlineData("Open or shut the door", "HT3")]
  [InlineData("Add coke up to 8", "HT4")]
  [InlineData("Free stuck stock (wrench)", "HT5")]
  [InlineData("Click to fix the part", "HT6")]
  [InlineData("Hold to feed the cut", "HT6")]
  [InlineData("Lift the leaf when lit", "HT7")]
  [InlineData("The job's diagram in off hand", "HT8")]
  [InlineData("Needs the lever", "HT8")]
  public void Each_text_row_names_only_its_own_input(string text, string row) =>
    Assert.Equal([row], HelpLaw.TextFindings(text, Tools));

  // Fails when the exempt parenthesis is read as text: counted in HT1, a bracket for HT5, "hold"
  // for HT6, "off hand" for HT8.
  [Theory]
  [InlineData("Drive in a plate (hammer in off hand)")]
  [InlineData("Feed the cut (hold)")]
  [InlineData("Fit the part")]
  public void The_exempt_parenthesis_and_a_clean_line_break_no_text_row(
    string text
  ) => Assert.Empty(HelpLaw.TextFindings(text, Tools));

  // Fails when a parenthesis naming no tool word is exempted.
  [Fact]
  public void An_off_hand_parenthesis_naming_no_tool_is_a_bracket() =>
    Assert.Equal(
      ["HT5"],
      HelpLaw.TextFindings("Fit it (bucket in off hand)", Tools)
    );

  // Fails when the HT8 row is dropped from the public rows, which every help key of a mod is read through.
  [Fact]
  [PlantedDefect(typeof(HelpLaw), nameof(HelpLaw.TextFindings))]
  public void Text_findings_name_ht8() =>
    Assert.Equal(["HT8"], HelpLaw.TextFindings("Needs a key", Tools));

  // Fails when HI1 is dropped, or reads a line whose stacks could show the tool.
  [Fact]
  public void A_tool_named_in_words_with_no_stack_to_show_it_is_named()
  {
    Assert.Equal(
      ["HI1"],
      HelpLaw.IconRows("Dig with a shovel", Stacks(), Tools)
    );
    Assert.Empty(
      HelpLaw.IconRows("Dig with a shovel", Stacks(("Flint", null)), Tools)
    );
  }

  // Fails when HI2 is dropped, or reads a name the stacks do not show.
  [Fact]
  public void An_item_named_in_words_that_its_own_stacks_show_is_named()
  {
    Assert.Equal(
      ["HI2"],
      HelpLaw.IconRows("Add charcoal", Stacks(("Charcoal", null)), Tools)
    );
    Assert.Empty(
      HelpLaw.IconRows("Add fuel", Stacks(("Charcoal", null)), Tools)
    );
  }

  // Fails when HI3 is dropped, or names a line whose stacks are not the off-hand tool.
  [Fact]
  public void An_off_hand_tool_the_stacks_show_is_named()
  {
    Assert.Equal(
      ["HI3"],
      HelpLaw.IconRows(
        "Fit the gear (hammer in off hand)",
        Stacks(("Iron hammer", "hammer")),
        Tools
      )
    );
    Assert.Empty(
      HelpLaw.IconRows(
        "Fit the gear (hammer in off hand)",
        Stacks(("Iron gear", null)),
        Tools
      )
    );
  }

  // Fails when the law stops reading the text of a line it finds on a box, or reads it without the row id.
  [Fact]
  [PlantedDefect(typeof(HelpLaw), nameof(HelpLaw.Run))]
  public void A_line_whose_text_breaks_a_row_is_named()
  {
    BlockLaws.Law law = Run(
      Machine("wordy", ["tap"], [], ("tap", "Click to fix the part"))
    );

    Assert.Single(law.Findings);
    Assert.True(Names(law, "\"Click to fix the part\"", "HT6"));
  }

  #endregion

  private sealed class Windowed : BlockEntityMachineStation
  {
    protected override MachineSlotSpec[] SlotSpecs => [];

    public override string InventoryClassName => "test-windowed";
  }

  private sealed class Switchboard : BlockFilledMegastructure
  {
    private bool Lists(string key, string? id) =>
      id != null && Attributes[key].AsArray<string>()?.Contains(id) == true;

    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    )
    {
      string? id = blockSel.SelectionBoxId;
      if (Lists("acts", id))
      {
        world.PlaySoundAt(
          new AssetLocation("game:sounds/effect/latch"),
          blockSel.Position,
          0,
          byPlayer
        );
        return true;
      }
      if (
        Lists("opens", id)
        && world.BlockAccessor.GetBlockEntity(blockSel.Position)
          is BlockEntityMachineStation station
      )
      {
        station.ToggleWindow(byPlayer);
        return true;
      }
      if (Lists("errors", id))
      {
        (byPlayer as IServerPlayer)?.SendIngameError("test-jammed");
        return true;
      }
      return false;
    }

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(
      IWorldAccessor world,
      BlockSelection selection,
      IPlayer forPlayer
    ) =>
      [
        .. Attributes["lines"]
          .AsArray()
          .Where(l => l["id"].AsString() == (selection.SelectionBoxId ?? ""))
          .Select(l => new WorldInteraction
          {
            ActionLangCode = l["action"].AsString(),
            MouseButton = EnumMouseButton.Right,
            Itemstacks = [],
          }),
      ];
  }
}
#endif
