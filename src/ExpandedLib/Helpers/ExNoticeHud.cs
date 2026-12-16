using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace ExpandedLib.Helpers;

/// <summary>Draws the notice line at the error line's place, in the discovery text's colour.</summary>
internal sealed class ExNoticeHud : HudElement {
  private const string TextKey = "notice";

  private readonly ExNoticeLine _line;
  private string _drawn = "";

  public ExNoticeHud(ICoreClientAPI capi, ExNoticeLine line)
    : base(capi) {
    _line = line;
    ElementBounds dialog = new() {
      Alignment = EnumDialogArea.CenterBottom,
      BothSizing = ElementSizing.Fixed,
      fixedWidth = 600,
      fixedHeight = 5,
    };
    ElementBounds text = ElementBounds.Fixed(0, -155, 600, 30);
    CairoFont font = CairoFont
      .WhiteSmallText()
      .WithColor(GuiStyle.DiscoveryTextColor)
      .WithStroke([0.0, 0.0, 0.0, 1.0], 2.0)
      .WithOrientation(EnumTextOrientation.Center);
    SingleComposer = capi
      .Gui.CreateCompo("exlib-notice", dialog.FlatCopy())
      .BeginChildElements(dialog)
      .AddDynamicText("", font, EnumTextOrientation.Center, text, TextKey)
      .EndChildElements()
      .Compose();
    TryOpen();
  }

  public override bool Focusable => false;

  public override bool ShouldReceiveKeyboardEvents() => false;

  public override bool TryClose() => false;

  public override void OnRenderGUI(float deltaTime) {
    string? line = _line.TextAt(capi.InWorldEllapsedMilliseconds);
    if (line == null)
      return;
    if (line != _drawn) {
      _drawn = line;
      SingleComposer.GetDynamicText(TextKey).SetNewText(line);
    }
    base.OnRenderGUI(deltaTime);
  }
}
