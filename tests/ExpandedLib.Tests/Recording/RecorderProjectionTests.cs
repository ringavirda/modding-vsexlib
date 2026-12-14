#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Helpers;
using ExpandedLib.Structures;
using ExpandedLib.Recording;
using ExpandedLib.DevTools;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The <c>projection</c> entries of the play recorder: one when a placing projection is shown, changes
/// or goes, none while it stands still.</summary>
public sealed class RecorderProjectionTests : IDisposable
{
  private sealed class Source : IPlacingProjection
  {
    public JObject? Now;

    public JObject? Drawn() => (JObject?)Now?.DeepClone();
  }

  private readonly RecorderRig _rig = new();
  private readonly Source _source = new();

  public void Dispose() => _rig.Dispose();

  private static JObject Fields(string projection, string state) =>
    new()
    {
      ["projection"] = projection,
      ["code"] = "test:thing",
      ["state"] = state,
    };

  private void Begin()
  {
    _rig.StartClient();
    _rig.World.Mods.Register(_rig.System);
    PlacingProjections.Register(_rig.World.ClientApi, _source);
    _rig.System.Start("all", false);
  }

  private void Tick() => _rig.World.StepClientFrames(0.3f, 1);

  private List<JObject> Written()
  {
    _rig.System.Stop();
    return RecordingReader
      .Read(Assert.Single(_rig.Zips()))
      .Doc.Entries.Where(e => (string?)e["kind"] == "projection")
      .ToList();
  }

  // Fails when the tick reads no projection.
  [Fact]
  public void A_projection_shown_writes_one_entry_with_what_it_draws_and_its_time()
  {
    Begin();
    _source.Now = Fields("cap", "fits");
    Tick();

    JObject entry = Assert.Single(Written());

    Assert.Equal("cap", (string?)entry["projection"]);
    Assert.Equal("test:thing", (string?)entry["code"]);
    Assert.Equal("fits", (string?)entry["state"]);
    Assert.NotNull(entry["costMs"]);
  }

  // Fails when an unchanged projection is not skipped.
  [Fact]
  public void An_unchanged_tick_writes_no_projection_entry()
  {
    Begin();
    _source.Now = Fields("cap", "fits");
    Tick();
    Tick();
    Tick();

    Assert.Single(Written());
  }

  // Fails when only the projection's name is compared.
  [Fact]
  public void A_changed_projection_writes_a_new_entry()
  {
    Begin();
    _source.Now = Fields("cap", "fits");
    Tick();
    _source.Now = Fields("cap", "refused");
    Tick();

    Assert.Equal(
      ["fits", "refused"],
      Written().Select(e => (string?)e["state"])
    );
  }

  // Fails when a projection that goes writes nothing.
  [Fact]
  public void A_hidden_projection_writes_one_gone_entry()
  {
    Begin();
    _source.Now = Fields("cap", "fits");
    Tick();
    _source.Now = null;
    Tick();
    Tick();

    List<JObject> entries = Written();

    Assert.Equal(2, entries.Count);
    Assert.True((bool?)entries[1]["gone"]);
    Assert.Equal("cap", (string?)entries[1]["projection"]);
    Assert.Equal("test:thing", (string?)entries[1]["code"]);
  }

  // Fails when gone is written only where nothing is drawn at all.
  [Fact]
  public void A_switch_to_another_kind_writes_the_first_gone()
  {
    Begin();
    _source.Now = Fields("cap", "fits");
    Tick();
    _source.Now = Fields("fit", "fits");
    Tick();

    Assert.Equal(
      ["cap", "cap gone", "fit"],
      Written()
        .Select(e =>
          (string?)e["projection"] + ((bool?)e["gone"] == true ? " gone" : "")
        )
    );
  }

  // Fails when a course preview is not registered with the recorder, or one with a refused cell reads as
  // fitting.
  [Fact]
  public void A_course_preview_is_read_with_its_cells_and_colour_state()
  {
    _rig.StartClient();
    _rig.World.Mods.Register(_rig.System);
    TestPlayer player = _rig.World.Player();
    Item held = _rig.World.RegisterItem("hoop-test");
    player.Hold(new ItemStack(held));
    var preview = new ExCoursePreview(
      _rig.World.ClientApi,
      "test:record-" + Guid.NewGuid(),
      1,
      2
    );
    _rig.System.Start("all", false);

    var at = new BlockPos(1, 5, 5);
    preview.Drive(
      player.Player,
      held,
      new BlockSelection { Position = at },
      _ => ([at], [])
    );
    Tick();
    preview.Clear();
    preview.Drive(
      player.Player,
      held,
      new BlockSelection { Position = at },
      _ => ([at], [at.AddCopy(1, 0, 0)])
    );
    Tick();

    List<JObject> entries = Written();

    Assert.Equal(["fits", "refused"], entries.Select(e => (string?)e["state"]));
    Assert.Equal("course", (string?)entries[0]["projection"]);
    Assert.EndsWith("hoop-test", (string?)entries[0]["code"]);
    Assert.Equal("[[1,5,5]]", Flat(entries[0]["cells"]));
    Assert.Equal("[[2,5,5]]", Flat(entries[1]["refusedCells"]));
  }

  private sealed class Tinted : Block, IMegablockFootprint
  {
    public Block? PlacedBlock(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) => this;

    public List<FillerCell> ReservedCellsAt(
      IWorldAccessor world,
      BlockPos pos
    ) => [new FillerCell(pos.AddCopy(1, 0, 0), false, null)];

    public bool HasRoomAt(IWorldAccessor world, BlockPos pos) => true;

    public bool PreviewsPlacedShape => false;
  }

  // Fails when the tint-only preview drops the refusal reason: the refused entry has no line.
  [Fact]
  public void A_refused_tint_preview_names_its_reason()
  {
    _rig.StartClient();
    _rig.World.Mods.Register(_rig.System);
    TestPlayer player = _rig.World.Player();
    var held = TestBlocks.Configure(new Tinted(), "test:tinted", 1);
    _rig.World.Register(held);
    _rig.World.Register(
      TestBlocks.Configure(
        new BlockStructureFiller(),
        StructureFillers.FillerCode.ToString(),
        90
      )
    );
    var at = new BlockPos(1, 5, 5);
    _rig.World.Place(
      at.AddCopy(1, 0, 0),
      TestBlocks.Configure(new Block(), "test:stone", 2)
    );
    player.Hold(new ItemStack(held));
    player.Player.CurrentBlockSelection.Returns(
      new BlockSelection { Position = at, Face = BlockFacing.UP }
    );
    var behavior = new CollectibleBehaviorMegablockPreview(held);
    _rig.System.Start("all", false);

    behavior.Preview(_rig.World.ClientApi, player.Player);
    Tick();

    JObject entry = Assert.Single(Written());

    Assert.Equal("refused", (string?)entry["state"]);
    Assert.Equal(
      Vintagestory.API.Config.Lang.Get(ExlibLang.MegablockRefusedRoom),
      (string?)entry["line"]
    );
  }

  private static string Flat(JToken? token) =>
    token!.ToString(Newtonsoft.Json.Formatting.None);
}
#endif
