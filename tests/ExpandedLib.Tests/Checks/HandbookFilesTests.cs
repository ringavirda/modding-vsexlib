using System;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="HandbookFiles"/> over a planted one-page handbook in two languages, in a
/// temporary repository.</summary>
[Collection(RepoRootCollection.Name)]
public class HandbookFilesTests {
  private const string Domain = "plantedhandbook";
  private const string Assets =
    "mods/plantedhandbook/assets/plantedhandbook/";
  private const string Descriptor = Assets + "config/handbook/01-intro.json";
  private const string English = Assets + "handbook/en/01-intro.vtml";
  private const string Russian = Assets + "handbook/ru/01-intro.vtml";

  /// <summary>A repository holding one whole page, made the process's repo root until
  /// disposed.</summary>
  private sealed class Handbook : IDisposable {
    private readonly string? _previousRoot = DefinitionGoldens.RepoRootOverride;

    public Handbook() {
      Files.Write(
        "exmod.json",
        """{ "mods": { "plantedhandbook": { "path": "mods/plantedhandbook" } } }"""
      );
      Files.Write(Descriptor, """{ "pageCode": "planted-intro" }""");
      Files.Write(Assets + "lang/en.json", "{ }");
      Files.Write(Assets + "lang/ru.json", "{ }");
      Files.Write(Assets + "lang/worldconfig-en.json", "{ }");
      Files.Write(
        English,
        "Hello\n  <a href=\"handbook://planted-intro\">world</a>\u00a0.\n"
      );
      Files.Write(Russian, "Привет");
      DefinitionGoldens.RepoRootOverride = Files.Root;
    }

    public PlantedFiles Files { get; } = new();

    public void Delete(string path) => System.IO.File.Delete(Files.Path(path));

    public void Dispose() {
      DefinitionGoldens.RepoRootOverride = _previousRoot;
      Files.Dispose();
    }
  }

  [Fact]
  public void A_whole_page_has_no_problems() {
    using var handbook = new Handbook();

    Assert.Equal([Domain], HandbookFiles.Domains());
    Assert.Empty(HandbookFiles.Problems(Domain));
  }

  // The no-break space stays: only line breaks, tabs and spaces are layout.
  [Fact]
  public void A_text_is_read_as_the_page_shows_it() {
    using var handbook = new Handbook();

    Assert.Equal(
      "Hello <a href=\"handbook://planted-intro\">world</a>\u00a0.",
      HandbookFiles.Texts(Domain, "en")["01-intro"]
    );
    Assert.Empty(HandbookFiles.Texts(Domain, "uk"));
  }

  [Fact]
  [PlantedDefect(typeof(HandbookFiles), nameof(HandbookFiles.Problems))]
  public void A_page_missing_in_a_language_is_reported() {
    using var handbook = new Handbook();
    handbook.Delete(Russian);

    Assert.Equal(
      [
        "plantedhandbook: page 01-intro has no handbook/ru/01-intro.vtml",
      ],
      HandbookFiles.Problems(Domain)
    );
  }

  [Fact]
  [PlantedDefect(typeof(HandbookFiles), nameof(HandbookFiles.Problems))]
  public void A_link_to_a_missing_page_is_reported() {
    using var handbook = new Handbook();
    handbook.Files.Write(
      Russian,
      "<a href=\"handbook://planted-gone\">a</a> "
        + "<a href=\"handbook://item-planted:x\">b</a> "
        + "<a href=\"handbook://block-planted:y\">c</a>"
    );

    Assert.Equal(
      [
        "plantedhandbook: ru/01-intro.vtml links handbook://planted-gone, which no page has",
      ],
      HandbookFiles.Problems(Domain)
    );
    Assert.Empty(HandbookFiles.Problems(Domain, "planted-gone"));
  }

  [Fact]
  [PlantedDefect(typeof(HandbookFiles), nameof(HandbookFiles.Problems))]
  public void A_page_file_with_no_descriptor_is_reported() {
    using var handbook = new Handbook();
    handbook.Files.Write(Assets + "handbook/en/02-extra.vtml", "x");

    Assert.Equal(
      [
        "plantedhandbook: handbook/en/02-extra.vtml has no config/handbook/02-extra.json",
      ],
      HandbookFiles.Problems(Domain)
    );
  }

  [Fact]
  [PlantedDefect(typeof(HandbookFiles), nameof(HandbookFiles.Problems))]
  public void A_text_key_beside_page_files_is_reported() {
    using var handbook = new Handbook();
    handbook.Files.Write(
      Descriptor,
      """{ "pageCode": "planted-intro", "text": "plantedhandbook:intro" }"""
    );

    Assert.Equal(
      [
        "plantedhandbook: page 01-intro declares a 'text' key its page files replace",
      ],
      HandbookFiles.Problems(Domain)
    );
  }

  [Fact]
  public void A_lang_page_needs_no_page_file() {
    using var handbook = new Handbook();
    handbook.Files.Write(
      Assets + "config/handbook/02-lang.json",
      """{ "pageCode": "planted-lang", "text": "plantedhandbook:lang" }"""
    );

    Assert.Empty(HandbookFiles.Problems(Domain));
  }
}
