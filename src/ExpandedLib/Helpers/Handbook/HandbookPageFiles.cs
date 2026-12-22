using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace ExpandedLib.Helpers;

/// <summary>Fills the survival handbook's text pages from
/// <c>assets/&lt;domain&gt;/handbook/&lt;language&gt;/&lt;page&gt;.vtml</c>, <c>&lt;page&gt;</c> the
/// file name of the page's <c>config/handbook</c> descriptor, in the player's language, else English.</summary>
/// <remarks>A descriptor with neither file keeps the text the game built from it. A page code belongs
/// to one domain: the game opens one page per code.</remarks>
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
  /// composes it again. A page whose code another domain's descriptor gave first, in asset location
  /// order, is logged as an error and taken out of <paramref name="pages"/>.</summary>
  /// <param name="capi">The client whose assets hold the descriptors and page files.</param>
  /// <param name="pages">The handbook's pages, those of <c>config/handbook</c> first among them
  /// and in asset location order.</param>
  /// <param name="language">The language code, such as <c>ru</c>.</param>
  internal static void Fill(
    ICoreClientAPI capi,
    List<GuiHandbookPage> pages,
    string language
  ) {
    var listed = pages
      .OfType<GuiHandbookTextPage>()
      .Where(page => page.pageCode != null)
      .GroupBy(page => page.pageCode)
      .ToDictionary(
        group => group.Key,
        group => new Queue<GuiHandbookTextPage>(group)
      );
    var givers = new Dictionary<string, AssetLocation>();

    foreach (
      (AssetLocation location, GuiHandbookTextPage descriptor) in capi
        .Assets.GetMany<GuiHandbookTextPage>(
          capi.Logger,
          Descriptors.TrimEnd('/')
        )
        .OrderBy(pair => pair.Key.ToString())
    ) {
      if (
        descriptor?.pageCode == null
        || !listed.TryGetValue(descriptor.pageCode, out var queue)
        || !queue.TryDequeue(out GuiHandbookTextPage? page)
      )
        continue;

      givers.TryAdd(descriptor.pageCode, location);
      AssetLocation first = givers[descriptor.pageCode];
      if (first.Domain != location.Domain) {
        capi.Logger.Error(
          "Handbook page code '{0}' is given by {1} and {2}; the page of {1} is kept.",
          descriptor.pageCode,
          first,
          location
        );
        pages.Remove(page);
        continue;
      }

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
