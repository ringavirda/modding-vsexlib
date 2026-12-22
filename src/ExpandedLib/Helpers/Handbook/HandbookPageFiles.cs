using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace ExpandedLib.Helpers;

/// <summary>Fills the survival handbook's text pages from
/// <c>assets/&lt;domain&gt;/handbook/&lt;language&gt;/&lt;page&gt;.vtml</c>, where
/// <c>&lt;page&gt;</c> is the file name of the domain's <c>config/handbook/&lt;page&gt;.json</c>
/// descriptor. A page with no file in the player's language takes the English one, and a
/// descriptor with neither keeps the text the game built from it.</summary>
internal static class HandbookPageFiles {
  internal const string Folder = "handbook";
  internal const string FallbackLanguage = "en";

  private const string Descriptors = "config/handbook/";

  // GuiHandbookTextPage.Init reads a shorter Text as a lang key.
  private const int LiteralLength = 255;

  // A non-breaking space is content, so the class names the file's own layout characters.
  private static readonly Regex Layout = new(@"[ \t\r\n]+");

  /// <summary>The asset category of the <c>handbook/</c> folder, registered by the first call. The
  /// asset manager compares categories by reference, so it is never made twice. Called from
  /// <c>StartPre</c>, before the manager indexes the mods' assets.</summary>
  internal static AssetCategory Category() =>
    AssetCategory.FromCode(Folder)
    ?? new AssetCategory(Folder, false, EnumAppSide.Universal);

  /// <summary>Where the text of <paramref name="page"/> in <paramref name="language"/>
  /// lives.</summary>
  internal static AssetLocation Location(
    string domain,
    string language,
    string page
  ) => new(domain, $"{Folder}/{language}/{page}.vtml");

  /// <summary>A page file's content as the page shows it: each run of line breaks and blanks is one
  /// space, so only the markup breaks a line.</summary>
  internal static string Text(string file) => Layout.Replace(file, " ").Trim();

  /// <summary>Fills the pages each time the survival handbook builds its list, in the language the
  /// game then runs in.</summary>
  internal static void Attach(ICoreClientAPI capi) {
    if (
      capi.ModLoader.GetModSystem<ModSystemSurvivalHandbook>() is { } handbook
    )
      handbook.OnInitCustomPages += pages =>
        Fill(capi, pages, Lang.CurrentLocale);
  }

  /// <summary>Gives each text page of <paramref name="pages"/> the content of its page file and
  /// composes it again.</summary>
  /// <param name="capi">The client whose assets hold the descriptors and page files.</param>
  /// <param name="pages">The handbook's pages, those of <c>config/handbook</c> among them.</param>
  /// <param name="language">The language code, such as <c>ru</c>.</param>
  internal static void Fill(
    ICoreClientAPI capi,
    IEnumerable<GuiHandbookPage> pages,
    string language
  ) {
    var listed = new Dictionary<string, GuiHandbookTextPage>();
    foreach (GuiHandbookTextPage page in pages.OfType<GuiHandbookTextPage>())
      if (page.pageCode != null)
        listed[page.pageCode] = page;

    foreach (
      (AssetLocation location, GuiHandbookTextPage descriptor) in capi.Assets
        .GetMany<GuiHandbookTextPage>(capi.Logger, Descriptors.TrimEnd('/'))
    ) {
      if (
        descriptor?.pageCode == null
        || !listed.TryGetValue(descriptor.pageCode, out var page)
      )
        continue;

      string name = location.Path[Descriptors.Length..^".json".Length];
      IAsset? file =
        capi.Assets.TryGet(Location(location.Domain, language, name))
        ?? capi.Assets.TryGet(
          Location(location.Domain, FallbackLanguage, name)
        );
      if (file == null)
        continue;

      page.Text = Text(file.ToText()).PadRight(LiteralLength);
      page.Init(capi);
    }
  }
}
