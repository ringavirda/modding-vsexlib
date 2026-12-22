#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Industry.Molten;
using ExpandedLib.Testing;
using ExpandedLib.Tests.Scenarios;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests.Setups;

internal sealed class SetupStartPress : BlockEntity
{
  private const int StartPacket = 1001;

  public int Level;

  public string Piece = "";

  public int Last { get; private set; }

  public void Turn(int by) => Last = Level + by + StartPacket;

  public void Smith(string output) => Last = output.Length;
}

internal sealed class SetupStartSlide : BlockEntity, IControlBoxSource
{
  public IReadOnlyList<Cuboidf> ControlBoxesOf(string id) => [];
}

internal sealed class SetupStartCanal : BlockEntity, IMoltenCell
{
  public int CellAmount => 0;

  public string CellMetalType => "";

  public float CellTemperature => 0f;

  public int MaxUnitCapacity => 20;

  public bool Sealed => false;

  public bool Solidified => false;

  public bool IsFlowSource => false;

  public bool AcceptsSubMinimumFlow => false;

  public void EnsureMetalStack(IWorldAccessor world) { }

  public int PushMetalRaw(
    int amount,
    string metalType,
    float temperature,
    IWorldAccessor world
  ) => 0;

  public int DrainMetal(int amount) => 0;

  public void UpdateThermal(IWorldAccessor world) { }
}

internal sealed class SetupStartPlacer : ISetupPlacer
{
  public bool Takes(string code) => code == "setupcraft:bench";

  public string? StandIn(string code) => null;

  public void Place(SetupScene scene, Block block, BlockPos pos) { }
}

/// <summary>The faults <see cref="SetupStarts"/> finds without playing a file: one file that can start, and one
/// name of each kind made stale in it (setups.md, The start check).</summary>
[Collection("Setups")]
public class SetupStartsTests : IDisposable
{
  private readonly string _folder = Path.Combine(
    Path.GetTempPath(),
    "exlib-setup-starts-" + Guid.NewGuid().ToString("N")
  );

  private const string Good = """
    {
      "setup": "press",
      "description": "d",
      "mods": ["setupstart", "setupcraft"],
      "pack": {
        "scope": "all",
        "gathered": {
          "setupstart:press-n": 1,
          "setupcraft:bench": 1,
          "setupcraft:plate": 4,
          "setupcraft:stud": 1,
          "setupcraft:rod-copper": 2
        }
      },
      "steps": [
        {"place": {"id": "press", "code": "setupstart:press-n", "at": [0, 0, 0]}},
        {"place": {"id": "bench", "code": "setupcraft:bench", "at": [5, 0, 0]}},
        {"complete": {"of": "press", "to": 2}},
        {"interact": {"at": {"of": "press", "cell": [1, 0, 0]}, "control": "lever"}},
        {"interact": {"at": {"of": "press", "cell": [2, 0, 0]}, "control": "hatch"}},
        {"set": {"at": {"of": "press"}, "member": {"Level": 3}}},
        {"call": {"at": {"of": "press"}, "method": "Turn", "args": [1]}},
        {"window": {"at": {"of": "press"}, "press": {"id": 1001}}},
        {"craft": {"at": {"of": "bench"}, "output": "setupcraft:frame", "recipe": "setupcraft:frame"}},
        {"expect": {"refusal": {"lang": "setupstart:full"}}}
      ],
      "seconds": 10,
      "record": {"machines": {"press": {"series": {"state": {"words": ["idle"]}, "last": {"member": "Last", "unit": "u"}}}}}
    }
    """;

  public SetupStartsTests() => Directory.CreateDirectory(_folder);

  public void Dispose()
  {
    SetupPlacers.Clear();
    Directory.Delete(_folder, recursive: true);
  }

  private static string Fixture(string name) =>
    Path.Combine(
      RepoPaths.Root,
      "tests",
      "ExpandedLib.Tests",
      "Setups",
      "Fixtures",
      name
    );

  internal static readonly SetupRunOptions Options = new()
  {
    ModFolder = id => Fixture(id == "setupcraft" ? "SetupCraft" : "SetupStart"),
    Recordings = "unread",
    ExlibVersion = "0.8.4",
    DrawnControls = new HashSet<string> { "painted" },
    BeforeLoad = w =>
    {
      CraftStepTests.Register(w);
      w.RegisterClass(
          "ExRightClickConstructable",
          typeof(ExRightClickConstructable)
        )
        .RegisterClass("SetupStartPress", typeof(SetupStartPress))
        .RegisterClass("SetupStartCanal", typeof(SetupStartCanal))
        .RegisterClass("SetupStartSlide", typeof(SetupStartSlide));
    },
  };

  private IReadOnlyList<string> Faults(string text)
  {
    string path = Path.Combine(_folder, "press.json");
    File.WriteAllText(path, text);
    using SetupStarts starts = SetupStarts.Load(_folder, Options);
    return starts.Faults(path);
  }

  internal static void None(IReadOnlyList<string> faults) =>
    Assert.True(faults.Count == 0, string.Join("\n", faults));

  internal static void One(string fault, IReadOnlyList<string> faults) =>
    Assert.True(
      faults.Count == 1 && faults[0].Contains(fault, StringComparison.Ordinal),
      string.Join("\n", faults)
    );

  private static string Planted(string from, string to)
  {
    Assert.Contains(from, Good);
    return Good.Replace(from, to);
  }

  [Fact]
  public void A_file_whose_names_all_exist_has_no_fault() => None(Faults(Good));

  [Fact]
  public void A_control_code_draws_is_taken_as_existing() =>
    None(Faults(Planted("\"control\": \"lever\"", "\"control\": \"painted\"")));

  [Fact]
  public void A_side_turns_the_cells_its_controls_stand_in() =>
    None(Faults(Planted("press-n", "press-w")));

  [Theory]
  [InlineData(
    "\"gathered\": {",
    "\"gathered\": {\"setupcraft:gone\": 1, ",
    "pack: \"setupcraft:gone\" is not registered by the load."
  )]
  [InlineData(
    "\"refusal\": {\"lang\": \"setupstart:full\"}",
    "\"slot\": 0, \"code\": \"setupcraft:gone\"",
    "steps[9]: \"setupcraft:gone\" is not registered by the load."
  )]
  [InlineData(
    "{\"expect\": {\"refusal\"",
    "{\"repeat\": {\"times\": 2, \"steps\": [{\"set\": {\"at\": {\"of\": \"press\"}, \"member\": {\"Height\": 3}}}]}}, {\"expect\": {\"refusal\"",
    "SetupStartPress has no member \"Height\"."
  )]
  [InlineData(
    "\"seconds\": 10,",
    "\"seconds\": 10, \"during\": [{\"at\": 5, \"steps\": [{\"set\": {\"at\": {\"of\": \"press\"}, \"member\": {\"Height\": 3}}}]}],",
    "SetupStartPress has no member \"Height\"."
  )]
  [InlineData(
    "\"recipe\": \"setupcraft:frame\"",
    "\"recipe\": \"setupcraft:gone\"",
    "has no order that makes setupcraft:frame by setupcraft:gone"
  )]
  [InlineData(
    "\"control\": \"lever\"",
    "\"control\": \"crank\"",
    "setupstart:press-n has no control \"crank\"; its controls are lever, hatch, wheel."
  )]
  [InlineData(
    "\"cell\": [1, 0, 0]",
    "\"cell\": [2, 0, 0]",
    "has no control \"lever\"; it is at (1, 0, 0)."
  )]
  [InlineData(
    "\"cell\": [2, 0, 0]",
    "\"cell\": [1, 0, 0]",
    "has no control \"hatch\"; it is at (2, 0, 0)."
  )]
  [InlineData(
    "{\"expect\": {\"refusal\"",
    "{\"interact\": {\"at\": [9, 9, 9], \"control\": \"crank\"}}, {\"expect\": {\"refusal\"",
    "no loaded block has a control \"crank\"."
  )]
  [InlineData(
    "{\"expect\": {\"refusal\"",
    "{\"set\": {\"at\": [9, 9, 9], \"member\": {\"Bend\": 3}}}, {\"expect\": {\"refusal\"",
    "no loaded block entity has a member \"Bend\"."
  )]
  [InlineData(
    "{\"expect\": {\"refusal\"",
    "{\"call\": {\"at\": [9, 9, 9], \"method\": \"Bend\", \"args\": []}}, {\"expect\": {\"refusal\"",
    "no loaded block entity has a public method Bend taking 0 arguments."
  )]
  [InlineData("\"to\": 2", "\"to\": 3", "steps[2]")]
  [InlineData(
    "{\"Level\": 3}",
    "{\"Height\": 3}",
    "SetupStartPress has no member \"Height\"."
  )]
  [InlineData(
    "\"member\": \"Last\"",
    "\"member\": \"First\"",
    "record.machines.press: SetupStartPress has no member \"First\"."
  )]
  [InlineData(
    "\"args\": [1]",
    "\"args\": [1, 2]",
    "SetupStartPress has no public method Turn taking 2 arguments."
  )]
  [InlineData(
    "\"press\": {\"id\": 1001}",
    "\"press\": {\"id\": 1002}",
    "SetupStartPress names no packet id 1002."
  )]
  [InlineData(
    "setupstart:full",
    "setupstart:empty",
    "\"setupstart:empty\" is no lang key of the load."
  )]
  [InlineData(
    "\"setupcraft:plate\": 4",
    "\"setupcraft:plate\": 3",
    "the pack holds 1 of setupcraft:plate; the step takes 2."
  )]
  [InlineData(
    "\"setupcraft:stud\": 1",
    "\"setupcraft:pin\": 1",
    "the pack holds 0 of setupcraft:stud; the step takes 1."
  )]
  public void A_stale_name_is_the_one_fault(
    string from,
    string to,
    string fault
  ) => One(fault, Faults(Planted(from, to)));

  [Theory]
  [InlineData(
    "\"code\": \"setupstart:press-n\"",
    "\"code\": \"setupstart:press-s\"",
    "steps[0]: \"setupstart:press-s\" is not registered by the load."
  )]
  [InlineData(
    "\"gathered\"",
    "\"after\": {\"exlib/setups/gone\": 1}, \"gathered\"",
    "\"exlib/setups/gone\" names no setup."
  )]
  public void A_stale_name_others_hang_on_is_the_first_fault(
    string from,
    string to,
    string fault
  ) => Assert.Contains(fault, Faults(Planted(from, to))[0]);

  [Fact]
  public void A_craft_at_a_bench_a_placer_places_is_read_off_its_orders()
  {
    SetupPlacers.Register(new SetupStartPlacer());

    Assert.Contains(
      "has no order that makes setupcraft:gone",
      string.Join(
        "\n",
        Faults(
          Planted(
            "\"output\": \"setupcraft:frame\"",
            "\"output\": \"setupcraft:gone\""
          )
        )
      )
    );
  }

  [Fact]
  public void A_control_a_box_source_moves_is_taken_at_any_cell() =>
    None(
      Faults(
        Planted(
            "{\"set\"",
            "{\"place\": {\"id\": \"slide\", \"code\": \"setupstart:slide\", \"at\": [8, 0, 0]}}, "
              + "{\"interact\": {\"at\": {\"of\": \"slide\", \"cell\": [2, 0, 0]}, \"control\": \"lever\"}}, {\"set\""
          )
          .Replace(
            "\"setupcraft:bench\": 1",
            "\"setupcraft:bench\": 1, \"setupstart:slide\": 1"
          )
      )
    );

  [Fact]
  public void A_control_with_a_track_is_taken_at_any_cell() =>
    None(
      Faults(
        Planted("\"control\": \"lever\"", "\"control\": \"wheel\"")
          .Replace(
            "{\"complete\"",
            "{\"place\": {\"code\": \"setupstart:post\", \"at\": [8, 0, 0]}}, {\"complete\""
          )
          .Replace(
            "\"setupcraft:bench\": 1",
            "\"setupcraft:bench\": 1, \"setupstart:post\": 1"
          )
      )
    );

  private const string Select =
    "{\"select\": {\"code\": \"setupcraft:plate\"}}, {\"complete\"";

  [Fact]
  public void A_selected_stack_the_pack_never_held_came_out_of_play() =>
    None(
      Faults(
        Planted("\"setupcraft:plate\": 4,", "").Replace("{\"complete\"", Select)
      )
    );

  [Fact]
  public void A_selected_stack_the_pack_held_keeps_its_short() =>
    One(
      "the pack holds 1 of setupcraft:plate; the step takes 2.",
      Faults(
        Planted("\"setupcraft:plate\": 4", "\"setupcraft:plate\": 3")
          .Replace("{\"complete\"", Select)
      )
    );

  [Fact]
  public void A_stale_name_of_a_variant_carries_the_variants_name()
  {
    string text = Planted(
      "\"seconds\": 10,",
      "\"seconds\": 10, \"variants\": {\"short\": {\"during\": [{\"at\": 5, \"steps\": [{\"set\": {\"at\": {\"of\": \"press\"}, \"member\": {\"Height\": 3}}}]}]}},"
    );

    One("short: ", Faults(text));
  }

  [Fact]
  public void A_file_the_reader_refuses_is_a_fault_and_stops_no_other()
  {
    File.WriteAllText(Path.Combine(_folder, "broken.json"), "{\"setup\": 1}");
    string good = Path.Combine(_folder, "press.json");
    File.WriteAllText(good, Good);

    using SetupStarts starts = SetupStarts.Load(_folder, Options);

    Assert.Equal(
      ["broken", "press"],
      SetupStarts.Rows(_folder).Select(r => (string)r[0])
    );
    Assert.Single(starts.Faults(Path.Combine(_folder, "broken.json")));
    None(starts.Faults(good));
  }
}
#endif
