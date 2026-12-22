#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests.Setups;

/// <summary>What <see cref="SetupStarts"/> counts of the work a file plays: a smithed piece, a chiselled canal
/// and the staged parts of a structure, with one count or name of each spoilt (setups.md, The start
/// check).</summary>
[Collection("Setups")]
public class SetupStartPlayTests : IDisposable
{
  private readonly string _folder = Path.Combine(
    Path.GetTempPath(),
    "exlib-setup-start-play-" + Guid.NewGuid().ToString("N")
  );

  private const string Smith =
    "{\"call\": {\"at\": {\"of\": \"anvil\"}, \"method\": \"Smith\", \"args\": [\"setupstart:rivet\"]}},";

  private const string Part =
    "{\"place\": {\"id\": \"part\", \"code\": \"setupstart:part\", \"at\": [1, 0, 0]}},";

  private const string Again =
    "{\"place\": {\"code\": \"setupstart:part\", \"at\": [1, 0, 0]}},";

  private const string Complete = "{\"complete\": {\"of\": \"anchor\"}},";

  private const string Emptied =
    "{\"expect\": {\"at\": {\"of\": \"canal\"}, \"member\": \"Solidified\", \"equals\": false}},";

  private const string Good =
    """
      {
        "setup": "yard",
        "description": "d",
        "mods": ["setupstart", "setupcraft"],
        "pack": {
          "scope": "all",
          "gathered": {
            "game:anvil-iron": 1,
            "game:ingot-iron": 1,
            "setupstart:post": 1,
            "setupstart:anchor": 1,
            "setupstart:part": 1,
            "setupstart:canal": 1,
            "setupstart:crowbar-iron": 1,
            "setupstart:wrench-iron": 1,
            "setupstart:chisel": 1,
            "setupstart:hammer": 1,
            "setupstart:blank": 1,
            "setupstart:bolt": 2,
            "setupcraft:plate": 3
          }
        },
        "layout": {
          "legend": {"P": {"id": "post", "code": "setupstart:post"}},
          "layers": {"0": ["P"]},
          "origin": [20, 0]
        },
        "steps": [
          {"place": {"id": "anvil", "code": "game:anvil-iron", "at": [0, 0, 10]}},
          {"interact": {"at": {"of": "anvil"}, "with": {"stack": "game:ingot-iron"}}},

      """
    + Smith
    + """
          {"place": {"id": "anchor", "code": "setupstart:anchor", "at": [0, 0, 0]}},

      """
    + Part
    + Complete
    + """
          {"place": {"id": "canal", "code": "setupstart:canal", "at": [5, 0, 0]}},
          {"interact": {"at": {"of": "canal"}, "with": {"stack": "setupstart:chisel"}, "offHand": {"stack": "setupstart:hammer"}, "returns": true}},
      """
    + Emptied
    + """
          {"interact": {"at": {"of": "canal"}, "with": {"stack": "setupstart:metalbit-iron", "count": 4}, "keep": true}},
          {"interact": {"at": {"of": "part"}, "with": {"stack": "setupstart:blank"}, "keep": true}},
          {"expect": {"at": {"of": "part"}, "member": "Piece", "equals": "setupstart:worked"}},
          {"interact": {"at": {"of": "part"}, "with": {"stack": "setupstart:worked", "count": 1}, "keep": true}},
          {"repeat": {"times": 2, "steps": [{"insert": {"at": {"of": "post"}, "slot": 0, "stack": "setupcraft:plate"}}]}},
          {"cap": {"at": {"of": "post"}, "face": "up", "fails": "generic"}}
        ],
        "seconds": 10,
        "record": {}
      }
      """;

  public SetupStartPlayTests() => Directory.CreateDirectory(_folder);

  public void Dispose() => Directory.Delete(_folder, recursive: true);

  private IReadOnlyList<string> Faults(params (string From, string To)[] plants)
  {
    string text = Good;
    foreach (var (from, to) in plants)
    {
      Assert.Contains(from, text);
      text = text.Replace(from, to);
    }
    string path = Path.Combine(_folder, "yard.json");
    File.WriteAllText(path, text);
    using SetupStarts starts = SetupStarts.Load(
      _folder,
      SetupStartsTests.Options
    );
    return starts.Faults(path);
  }

  [Fact]
  public void A_file_whose_work_pays_for_itself_has_no_fault() =>
    SetupStartsTests.None(Faults());

  [Theory]
  [InlineData(
    "\"setupstart:crowbar-iron\": 1,",
    "",
    "stage 1 of (1, 0, 0): the pack holds no setupstart:crowbar-*."
  )]
  [InlineData(
    "\"setupstart:wrench-iron\": 1,",
    "",
    "stage 1 of (1, 0, 0): the pack holds no setupstart:wrench-*."
  )]
  [InlineData(
    "\"setupstart:bolt\": 2",
    "\"setupstart:bolt\": 1",
    "the pack holds 1 of setupstart:bolt; the step takes 2."
  )]
  [InlineData(
    Smith,
    "",
    "the pack holds 0 of setupstart:rivet; the step takes 3."
  )]
  [InlineData(
    Complete,
    Complete
      + "{\"interact\": {\"at\": {\"of\": \"canal\"}, \"with\": {\"stack\": \"setupstart:rivet\"}, \"keep\": true}},",
    "the pack holds 0 of setupstart:rivet; the step takes 1."
  )]
  [InlineData(
    "\"count\": 4",
    "\"count\": 5",
    "the pack holds 4 of setupstart:metalbit-iron; the step takes 5."
  )]
  [InlineData(
    Emptied,
    "",
    "the pack holds 0 of setupstart:metalbit-iron; the step takes 4."
  )]
  [InlineData(
    "\"stack\": \"setupstart:chisel\"",
    "\"stack\": \"setupstart:crowbar-iron\"",
    "the pack holds 0 of setupstart:metalbit-iron; the step takes 4."
  )]
  [InlineData(
    "\"stack\": \"setupstart:worked\", \"count\": 1",
    "\"stack\": \"setupstart:worked\", \"count\": 2",
    "the pack holds 1 of setupstart:worked; the step takes 2."
  )]
  [InlineData(
    "\"equals\": \"setupstart:worked\"",
    "\"equals\": \"setupstart:blank\"",
    "the pack holds 0 of setupstart:worked; the step takes 1."
  )]
  [InlineData(
    "\"setupcraft:plate\": 3",
    "\"setupcraft:plate\": 2",
    "the pack holds 0 of setupcraft:plate; the step takes 1."
  )]
  [InlineData(
    "\"setupstart:post\": 1,",
    "",
    "the pack holds 0 of setupstart:post; the step takes 1."
  )]
  [InlineData(
    "\"fails\": \"generic\"",
    "\"fails\": \"gone\"",
    "\"game:placefailure-gone\" is no lang key of the load."
  )]
  public void A_spoilt_count_or_name_is_the_one_fault(
    string from,
    string to,
    string fault
  ) => SetupStartsTests.One(fault, Faults((from, to)));

  [Theory]
  [InlineData(
    "[\"setupstart:rivet\"]",
    "[\"setupstart:hammer\"]",
    "steps[2]: no smithing recipe makes setupstart:hammer."
  )]
  [InlineData(
    "\"id\": \"post\", \"code\": \"setupstart:post\"",
    "\"id\": \"post\", \"code\": \"setupstart:pole\"",
    "legend \"P\": \"setupstart:pole\" is not registered by the load."
  )]
  public void A_stale_name_the_work_hangs_on_is_the_first_fault(
    string from,
    string to,
    string fault
  ) => Assert.Contains(fault, Faults((from, to))[0]);

  [Fact]
  public void A_stale_code_of_a_drawn_run_is_a_fault() =>
    Assert.Contains(
      "legend \"R\": \"setupstart:pole\" is not registered by the load.",
      Faults(
        (
          "\"legend\": {",
          "\"legend\": {\"R\": {\"run\": \"line\", \"code\": \"setupstart:pole\"}, "
        ),
        ("[\"P\"]", "[\"PR\"]")
      )
    );

  [Fact]
  public void A_piece_that_still_reads_as_laid_is_not_paid_back() =>
    SetupStartsTests.One(
      "the pack holds 0 of setupstart:blank; the step takes 1.",
      Faults(
        (
          "\"equals\": \"setupstart:worked\"",
          "\"equals\": \"setupstart:blank\""
        ),
        ("\"stack\": \"setupstart:worked\"", "\"stack\": \"setupstart:blank\"")
      )
    );

  [Fact]
  public void A_canal_read_empty_twice_gave_its_bits_once() =>
    SetupStartsTests.One(
      "the pack holds 4 of setupstart:metalbit-iron; the step takes 5.",
      Faults((Emptied, Emptied + Emptied), ("\"count\": 4", "\"count\": 5"))
    );

  [Fact]
  public void A_part_outside_the_layout_is_not_asked_for_its_stages() =>
    SetupStartsTests.None(
      Faults(
        ("\"at\": [1, 0, 0]", "\"at\": [2, 0, 0]"),
        ("\"setupstart:bolt\": 2,", "")
      )
    );

  [Fact]
  public void An_anchor_stopped_below_its_last_stage_asks_nothing_of_its_parts() =>
    SetupStartsTests.None(
      Faults(
        (Complete, "{\"complete\": {\"of\": \"anchor\", \"to\": 0}},"),
        ("\"setupstart:bolt\": 2,", "")
      )
    );

  [Fact]
  public void A_part_finished_before_its_structure_pays_once() =>
    SetupStartsTests.None(
      Faults((Complete, "{\"complete\": {\"of\": \"part\"}}," + Complete))
    );

  [Fact]
  public void A_part_a_stack_was_clicked_onto_is_not_asked_for_its_stages() =>
    SetupStartsTests.None(
      Faults(
        (
          Complete,
          "{\"interact\": {\"at\": {\"of\": \"part\"}, \"with\": {\"stack\": \"setupstart:hammer\"}}},"
            + Complete
        ),
        ("\"setupstart:bolt\": 2,", "")
      )
    );

  [Fact]
  public void A_part_laid_again_pays_its_stages_again() =>
    SetupStartsTests.One(
      "the pack holds 0 of setupstart:bolt; the step takes 2.",
      Faults(
        ("\"setupstart:part\": 1", "\"setupstart:part\": 2"),
        (Complete, Complete + Again + "{\"complete\": {\"of\": \"part\"}},")
      )
    );

  [Fact]
  public void A_part_laid_again_forgets_the_stack_clicked_onto_it() =>
    SetupStartsTests.One(
      "the pack holds 1 of setupstart:bolt; the step takes 2.",
      Faults(
        ("\"setupstart:part\": 1", "\"setupstart:part\": 2"),
        ("\"setupstart:bolt\": 2", "\"setupstart:bolt\": 1"),
        (
          Complete,
          "{\"interact\": {\"at\": {\"of\": \"part\"}, \"with\": {\"stack\": \"setupstart:hammer\"}}},"
            + Again
            + Complete
        )
      )
    );

  [Fact]
  public void A_smith_that_says_what_it_gives_gives_no_more() =>
    SetupStartsTests.One(
      "the pack holds 1 of setupstart:rivet; the step takes 3.",
      Faults(
        (
          Smith,
          Smith.Replace("}},", "}, \"gives\": {\"setupstart:rivet\": 1}},")
        )
      )
    );

  [Fact]
  public void A_part_an_earlier_stage_left_standing_is_paid()
  {
    File.WriteAllText(
      Path.Combine(_folder, "before.json"),
      """
      {
        "setup": "before",
        "description": "d",
        "mods": ["setupstart", "setupcraft"],
        "pack": {"scope": "all", "gathered": {}, "ends": {"standing": ["setupstart:part@1,0,0"]}},
        "steps": [],
        "seconds": 10,
        "record": {}
      }
      """
    );

    SetupStartsTests.None(
      Faults(
        (
          "\"scope\": \"all\",",
          "\"scope\": \"all\", \"after\": {\"setupstart/setups/before\": 1},"
        ),
        ("\"setupstart:part\": 1,", ""),
        ("\"setupstart:bolt\": 2,", "")
      )
    );
  }
}
#endif
