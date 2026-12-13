#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Helpers;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The generated process lists of an item's handbook page: the sections they are built as, and how
/// they join the sections vanilla prints.</summary>
[Collection("WorldState")]
public sealed class HandbookProcessListTests : IDisposable
{
  private readonly TestWorld _world = new();

  public HandbookProcessListTests() => TestLang.Init();

  public void Dispose() => _world.Dispose();

  private static (HandbookSectionsRender.PageKind, string) Heading(
    string key
  ) => (HandbookSectionsRender.PageKind.Heading, Lang.Get(key) + "\n");

  private static (HandbookSectionsRender.PageKind, string) Space =>
    (HandbookSectionsRender.PageKind.Space, "");

  private static (HandbookSectionsRender.PageKind, string) Other =>
    (HandbookSectionsRender.PageKind.Other, "");

  // Fails when the list does not find vanilla's Created by heading, so opens a second one, or lands anywhere
  // but at the end of vanilla's section: before the spacer ahead of the next heading.
  [Fact]
  public void Joins_vanilla_created_by()
  {
    (HandbookSectionsRender.PageKind, string)[] page =
    [
      Heading("Created by"),
      Other,
      Space,
      Heading("Ingredient for"),
      Other,
    ];

    Assert.Equal(2, HandbookSectionsRender.JoinIndex(page, "Created by\n"));
    Assert.Equal(5, HandbookSectionsRender.JoinIndex(page, "Ingredient for\n"));
  }

  // Fails when a page vanilla gives no such heading is joined anyway.
  [Fact]
  public void Adds_the_heading_where_vanilla_has_none()
  {
    (HandbookSectionsRender.PageKind, string)[] page =
    [
      Heading("Alloy for"),
      Other,
    ];

    Assert.Equal(
      -1,
      HandbookSectionsRender.JoinIndex(page, "Ingredient for\n")
    );
  }

  // Fails when Ingredient for follows Created by, or a detail is not indented under its route.
  [Fact]
  public void The_lists_read_ingredient_for_then_created_by_with_details_indented()
  {
    var text = new ProcessText();
    text.Register(
      new FakeTextSource(
        "a",
        new ProcessEdge(
          "t:blank",
          1,
          "t:plate",
          1,
          "fake",
          "exlib:processtext-craft",
          null,
          false,
          [new ProcessDetail("exlib:processtext-steps", "3")]
        ),
        FakeTextSource.Edge("t:plate", "t:bar")
      )
    );
    text.Build(_world.World);
    var plate = new Item { Code = new AssetLocation("t:plate"), ItemId = 9301 };

    List<HandbookSection> lists = HandbookSections.ProcessLists(
      _world.ClientApi,
      plate,
      text,
      ProcessTextWords.Of(
        new Dictionary<string, string> { ["t:blank"] = "Blank" }
      )
    );

    Assert.Equal(
      ["Ingredient for", "Created by"],
      lists.Select(l => l.HeadingKey)
    );
    Assert.Equal(
      ["a blank, worked", "    in 3 steps"],
      lists[1].Lines.Select(l => string.Concat(l.Select(Part)))
    );
  }

  private static string Part(HandbookPart part) =>
    part switch
    {
      TextPart text => text.Text,
      StackPart stack => stack.Text,
      _ => "",
    };

  // Fails when the Made at patch or its lang keys come back.
  [Fact]
  public void Made_at_is_gone()
  {
    string src = Path.Combine(RepoPaths.Root, "src");
    string[] hits =
    [
      .. Directory
        .EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
        .Where(f =>
          !f.Contains(
            $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"
          )
        )
        .Where(f =>
          !f.Contains(
            $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"
          )
        )
        .Where(f => f.EndsWith(".cs") || f.EndsWith(".json"))
        .Where(f =>
          File.ReadAllText(f).Contains("handbook-madeat")
          || File.ReadAllText(f).Contains("handbook-diagram-makes")
        ),
    ];

    Assert.Empty(hits);
  }
}
#endif
