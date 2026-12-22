#if GAME_GE_1_22
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using ExpandedLib.Helpers;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="HandbookPageFiles"/> over the client twin's asset manager, loaded with the
/// descriptors and page files of a domain that is not exlib's.</summary>
public class HandbookPageFilesTests {
  private const string Domain = "othermod";

  private readonly ICoreClientAPI _capi = new TestWorld().ClientApi;
  private readonly Dictionary<AssetLocation, GuiHandbookTextPage> _descriptors =
    new();

  // Init measures the page's text with the game's fonts.
  public HandbookPageFilesTests() => CairoNative.Ensure();

  private GuiHandbookTextPage Descriptor(string name, string pageCode) {
    _descriptors[new AssetLocation(Domain, $"config/handbook/{name}.json")] =
      new GuiHandbookTextPage { pageCode = pageCode };
    return new GuiHandbookTextPage {
      pageCode = pageCode,
      Title = "title",
      Text = "built",
    };
  }

  private void Holds(string path, string content) {
    IAsset asset = Substitute.For<IAsset>();
    asset.ToText().Returns(content);
    _capi
      .Assets.TryGet(
        Arg.Is<AssetLocation>(l => l.ToString() == Domain + ":" + path),
        Arg.Any<bool>()
      )
      .Returns(asset);
  }

  private void Lists() =>
    _capi
      .Assets.GetMany<GuiHandbookTextPage>(
        Arg.Any<ILogger>(),
        "config/handbook",
        Arg.Any<string>()
      )
      .Returns(_descriptors);

  [Fact]
  public void A_page_takes_its_file_in_the_language_as_literal_text() {
    GuiHandbookTextPage page = Descriptor("01-intro", "othermod-intro");
    Holds("handbook/en/01-intro.vtml", "Hello");
    Holds("handbook/ru/01-intro.vtml", "Привет\n  <br>мир\n");
    Lists();

    HandbookPageFiles.Fill(_capi, [page], "ru");

    Assert.Equal("Привет <br>мир", page.Text.TrimEnd());
    Assert.Equal(255, page.Text.Length);
  }

  // A short text with braces reaches the page unchanged: Init would format it as a lang key.
  [Fact]
  public void A_short_page_is_not_read_as_a_lang_key() {
    GuiHandbookTextPage page = Descriptor("01-intro", "othermod-intro");
    Holds("handbook/en/01-intro.vtml", "{{a}}");
    Lists();

    HandbookPageFiles.Fill(_capi, [page], "en");

    Assert.Equal("{{a}}", page.Text.TrimEnd());
  }

  [Fact]
  public void A_long_page_is_kept_whole() {
    GuiHandbookTextPage page = Descriptor("01-intro", "othermod-intro");
    string text = new StringBuilder().Insert(0, "word ", 80).ToString().Trim();
    Holds("handbook/en/01-intro.vtml", text);
    Lists();

    HandbookPageFiles.Fill(_capi, [page], "en");

    Assert.Equal(text, page.Text);
  }

  [Fact]
  public void A_ukrainian_player_reads_a_foreign_mods_english_only_page() {
    GuiHandbookTextPage page = Descriptor("01-intro", "othermod-intro");
    Holds("handbook/en/01-intro.vtml", "Hello");
    Lists();

    HandbookPageFiles.Fill(_capi, [page], "uk");

    Assert.Equal("Hello", page.Text.TrimEnd());
  }

  [Fact]
  public void A_page_with_no_file_keeps_what_the_game_built() {
    GuiHandbookTextPage page = Descriptor("01-intro", "othermod-intro");
    GuiHandbookTextPage other = Descriptor("02-other", "othermod-other");
    Holds("handbook/en/02-other.vtml", "Other");
    Lists();

    HandbookPageFiles.Fill(_capi, [page, other], "en");

    Assert.Equal("built", page.Text);
    Assert.Equal("Other", other.Text.TrimEnd());
  }

  [Fact]
  public void The_folder_is_one_asset_category() {
    AssetCategory category = HandbookPageFiles.Category();

    Assert.Equal("handbook", category.Code);
    Assert.Same(category, HandbookPageFiles.Category());
  }

  [Fact]
  public void The_attached_handbook_fills_its_pages_when_it_builds_them() {
    var handbook = new ModSystemSurvivalHandbook();
    _capi.ModLoader.GetModSystem<ModSystemSurvivalHandbook>().Returns(handbook);
    GuiHandbookTextPage page = Descriptor("01-intro", "othermod-intro");
    Holds("handbook/en/01-intro.vtml", "Hello");
    Lists();

    HandbookPageFiles.Attach(_capi);
    typeof(ModSystemSurvivalHandbook)
      .GetMethod(
        "TriggerOnInitCustomPages",
        BindingFlags.Instance | BindingFlags.NonPublic
      )!
      .Invoke(handbook, [new List<GuiHandbookPage> { page }]);

    Assert.Equal("Hello", page.Text.TrimEnd());
  }
}
#endif
