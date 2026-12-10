#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.DevTools;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The <c>shown</c> entry of the play recorder: the text comes from the client's block info HUD when it
/// is open on the clicked block, and from the block's own info call otherwise, and <c>from</c> says which.</summary>
public sealed class RecorderShownTests : IDisposable
{
  private static readonly BlockPos At = new(102, 63, 201);

  private sealed class InfoBlock : Block
  {
    public int Calls;

    public override string GetPlacedBlockInfo(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer forPlayer
    )
    {
      Calls++;
      return "from the call";
    }
  }

  private sealed class NoDetail
  {
    public sealed class HudElementBlockAndEntityInfo(ICoreClientAPI capi)
      : GuiDialog(capi)
    {
#pragma warning disable CS0414
      private string title = "Vice Bench";
      private BlockPos currentPos = At;
#pragma warning restore CS0414

      public override string ToggleKeyCombinationCode => "blockinfohud";

      public override bool IsOpened() => true;
    }
  }

  private sealed class Impostor(ICoreClientAPI capi) : GuiDialog(capi)
  {
#pragma warning disable CS0414
    private string title = "Impostor";
    private string detail = "from the impostor";
    private BlockPos currentPos = At;
#pragma warning restore CS0414

    public override string ToggleKeyCombinationCode => "impostor";

    public override bool IsOpened() => true;
  }

  private readonly RecorderRig _rig = new();
  private readonly InfoBlock _block = TestBlocks.Configure(
    new InfoBlock(),
    "iiex:vice-bench",
    70
  );

  public void Dispose() => _rig.Dispose();

  private HudElementBlockAndEntityInfo Hud(BlockPos at)
  {
    var hud = new HudElementBlockAndEntityInfo(_rig.World.ClientApi);
    hud.Aim(at);
    return hud;
  }

  private void Huds(params GuiDialog[] huds)
  {
    var gui = Substitute.For<IGuiAPI>();
    gui.LoadedGuis.Returns([.. huds]);
    _rig.World.ClientApi.Gui.Returns(gui);
  }

  private JObject Shown()
  {
    ((IServerWorldAccessor)_rig.World.Api.World).WorldName.Returns(
      "Test World"
    );
    _rig.StartClient();
    _rig.Begin();
    _rig.World.Place(At, _block);
    _rig.ClientClick(At);
    _rig.RunCallbacks();
    _rig.System.Stop(_rig.Player);
    var (doc, _) = RecordingReader.Read(Assert.Single(_rig.Zips()));
    return doc.Entries.Single(e => (string?)e["kind"] == "shown");
  }

  // Fails when the HUD's detail or title is not what is written, or the call still runs beside it.
  [Fact]
  public void An_open_hud_on_the_clicked_block_gives_the_text_and_no_info_call()
  {
    Huds(Hud(At));

    JObject shown = Shown();

    Assert.Equal("hud", (string?)shown["from"]);
    Assert.Equal("from the hud", (string?)shown["info"]);
    Assert.Equal("Vice Bench", (string?)shown["title"]);
    Assert.Equal(0, _block.Calls);
    Assert.NotNull(shown["block"]);
    Assert.NotNull(shown["help"]);
  }

  // Fails when the HUD is read though it shows another block.
  [Fact]
  public void A_hud_on_another_block_falls_back_to_the_call()
  {
    Huds(Hud(new BlockPos(At.X + 1, At.Y, At.Z)));

    JObject shown = Shown();

    Assert.Equal("call", (string?)shown["from"]);
    Assert.Equal("from the call", (string?)shown["info"]);
    Assert.Null(shown["title"]);
    Assert.Equal(1, _block.Calls);
  }

  // Fails when no HUD among the loaded dialogs is taken for a reason to write nothing.
  [Fact]
  public void No_hud_falls_back_to_the_call()
  {
    Huds();

    JObject shown = Shown();

    Assert.Equal("call", (string?)shown["from"]);
    Assert.Equal("from the call", (string?)shown["info"]);
    Assert.Equal(1, _block.Calls);
  }

  // Fails when the HUD is read while it is closed, where its text is the last one it built.
  [Fact]
  public void A_closed_hud_falls_back_to_the_call()
  {
    HudElementBlockAndEntityInfo hud = Hud(At);
    hud.Shown = false;
    Huds(hud);

    JObject shown = Shown();

    Assert.Equal("call", (string?)shown["from"]);
    Assert.Equal(1, _block.Calls);
  }

  // Fails when a HUD that lost a field after a game change is read anyway or throws.
  [Fact]
  public void A_hud_missing_a_field_falls_back_to_the_call()
  {
    Huds(new NoDetail.HudElementBlockAndEntityInfo(_rig.World.ClientApi));

    JObject shown = Shown();

    Assert.Equal("call", (string?)shown["from"]);
    Assert.Equal("from the call", (string?)shown["info"]);
    Assert.Equal(1, _block.Calls);
  }

  // Fails when a dialog is taken for the HUD by anything but its type name.
  [Fact]
  public void A_dialog_of_another_name_is_not_the_hud()
  {
    Huds(new Impostor(_rig.World.ClientApi));

    JObject shown = Shown();

    Assert.Equal("call", (string?)shown["from"]);
    Assert.Equal(1, _block.Calls);
  }

  // Fails when the hover is read from a cell that holds air.
  [Fact]
  public void A_click_on_air_writes_no_shown_entry()
  {
    Huds();
    ((IServerWorldAccessor)_rig.World.Api.World).WorldName.Returns(
      "Test World"
    );
    _rig.StartClient();
    _rig.Begin();
    _rig.ClientClick(At);
    _rig.RunCallbacks();
    _rig.System.Stop(_rig.Player);
    var (doc, _) = RecordingReader.Read(Assert.Single(_rig.Zips()));

    Assert.DoesNotContain(doc.Entries, e => (string?)e["kind"] == "shown");
  }
}
#endif
