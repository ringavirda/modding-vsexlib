#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Testing;
using ExpandedLib.Tests.Scenarios;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests.Setups;

internal sealed class SetupStartPress : BlockEntity
{
  private const int StartPacket = 1001;

  public int Level;

  public int Last { get; private set; }

  public void Turn(int by) => Last = Level + by + StartPacket;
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
        {"expect": {"at": {"of": "press"}, "refusal": {"lang": "setupstart:full"}}}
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

  private static readonly SetupRunOptions Options = new()
  {
    ModFolder = id =>
      Fixture(id == "setupcraft" ? "SetupCraft" : "SetupStart"),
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
        .RegisterClass("SetupStartPress", typeof(SetupStartPress));
    },
  };

  private IReadOnlyList<string> Faults(string text)
  {
    string path = Path.Combine(_folder, "press.json");
    File.WriteAllText(path, text);
    using SetupStarts starts = SetupStarts.Load(_folder, Options);
    return starts.Faults(path);
  }

  private static string Planted(string from, string to)
  {
    Assert.Contains(from, Good);
    return Good.Replace(from, to);
  }

  [Fact]
  public void A_file_whose_names_all_exist_has_no_fault() =>
    Assert.Empty(Faults(Good));

  [Fact]
  public void A_control_code_draws_is_taken_as_existing() =>
    Assert.Empty(Faults(Planted("\"control\": \"lever\"", "\"control\": \"painted\"")));

  [Fact]
  public void A_side_turns_the_cells_its_controls_stand_in() =>
    Assert.Empty(Faults(Planted("press-n", "press-w")));

  [Theory]
  [InlineData(
    "\"code\": \"setupstart:press-n\"",
    "\"code\": \"setupstart:press-s\"",
    "steps[0]: \"setupstart:press-s\" is not registered by the load."
  )]
  [InlineData(
    "\"recipe\": \"setupcraft:frame\"",
    "\"recipe\": \"setupcraft:gone\"",
    "has no order that makes setupcraft:frame by setupcraft:gone"
  )]
  [InlineData(
    "\"control\": \"lever\"",
    "\"control\": \"crank\"",
    "setupstart:press-n has no control \"crank\"; its controls are lever, hatch."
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
  [InlineData(
    "\"gathered\"",
    "\"after\": {\"exlib/setups/gone\": 1}, \"gathered\"",
    "\"exlib/setups/gone\" names no setup."
  )]
  public void A_stale_name_is_the_one_fault(
    string from,
    string to,
    string fault
  ) => Assert.Contains(fault, Assert.Single(Faults(Planted(from, to))));

  [Fact]
  public void A_stale_name_of_a_variant_carries_the_variants_name()
  {
    string text = Planted(
      "\"seconds\": 10,",
      "\"seconds\": 10, \"variants\": {\"short\": {\"pack\": {\"gathered\": {\"setupcraft:plate\": 3}}}},"
    );

    Assert.StartsWith("short: ", Assert.Single(Faults(text)));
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
    Assert.Empty(starts.Faults(good));
  }
}
#endif
