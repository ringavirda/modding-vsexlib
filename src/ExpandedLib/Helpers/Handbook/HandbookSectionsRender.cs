#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace ExpandedLib.Helpers;

/// <summary>Turns <see cref="HandbookSection"/> models into the rich text components of a handbook
/// page.</summary>
internal static class HandbookSectionsRender
{
  private const float StackSize = 30;

  public static void Add(
    ICoreClientAPI capi,
    IEnumerable<HandbookSection> sections,
    ActionConsumable<string> openDetailPageFor,
    List<RichTextComponentBase> into
  )
  {
    foreach (HandbookSection section in sections)
    {
      if (section.HeadingKey != null)
      {
        bool haveText = true;
        CollectibleBehaviorHandbookTextAndExtraInfo.AddHeading(
          into,
          capi,
          section.HeadingKey,
          ref haveText
        );
      }
      AddLines(capi, section, openDetailPageFor, into);
    }
  }

  /// <summary>Puts the lines of <paramref name="section"/> at the end of the section of
  /// <paramref name="page"/> whose bold heading reads as the section's heading, or under a heading of its own
  /// at the end of the page when there is none.</summary>
  public static void Join(
    ICoreClientAPI capi,
    HandbookSection section,
    ActionConsumable<string> openDetailPageFor,
    List<RichTextComponentBase> page
  )
  {
    int at = JoinIndex(
      [.. page.Select(Kind)],
      Lang.Get(section.HeadingKey!) + "\n"
    );
    if (at < 0)
    {
      Add(capi, [section], openDetailPageFor, page);
      return;
    }
    var lines = new List<RichTextComponentBase>();
    AddLines(capi, section, openDetailPageFor, lines);
    page.InsertRange(at, lines);
  }

  /// <summary>How a component of a page reads to <see cref="JoinIndex"/>.</summary>
  internal enum PageKind
  {
    Other,
    Space,
    Heading,
  }

  /// <summary>Where lines joined to the section headed <paramref name="heading"/> go.</summary>
  /// <param name="page">The page's components: each with its kind, and its text when it is a heading.</param>
  /// <param name="heading">The heading's text as vanilla writes it, with its line break.</param>
  /// <returns>The index of the next heading, or of the spacer in front of it, or the page's length when the
  /// section is the last; -1 when the page has no such heading.</returns>
  internal static int JoinIndex(
    IReadOnlyList<(PageKind Kind, string Text)> page,
    string heading
  )
  {
    int found = -1;
    for (int i = 0; i < page.Count && found < 0; i++)
      if (page[i].Kind == PageKind.Heading && page[i].Text == heading)
        found = i;
    if (found < 0)
      return -1;
    for (int i = found + 1; i < page.Count; i++)
    {
      if (page[i].Kind == PageKind.Heading)
        return i;
      if (
        page[i].Kind == PageKind.Space
        && i + 1 < page.Count
        && page[i + 1].Kind == PageKind.Heading
      )
        return i;
    }
    return page.Count;
  }

  private static (PageKind, string) Kind(RichTextComponentBase component) =>
    component switch
    {
      RichTextComponent { Font.FontWeight: Cairo.FontWeight.Bold } text => (
        PageKind.Heading,
        text.DisplayText
      ),
      ClearFloatTextComponent => (PageKind.Space, ""),
      _ => (PageKind.Other, ""),
    };

  private static void AddLines(
    ICoreClientAPI capi,
    HandbookSection section,
    ActionConsumable<string> openDetailPageFor,
    List<RichTextComponentBase> into
  )
  {
    foreach (HandbookPart[] line in section.Lines)
    {
      foreach (HandbookPart part in line)
        AddPart(capi, part, openDetailPageFor, into);
      into.Add(new RichTextComponent(capi, "\n", CairoFont.WhiteSmallText()));
    }
  }

  private static void AddPart(
    ICoreClientAPI capi,
    HandbookPart part,
    ActionConsumable<string> openDetailPageFor,
    List<RichTextComponentBase> into
  )
  {
    switch (part)
    {
      case TextPart text:
        into.Add(
          new RichTextComponent(capi, text.Text, CairoFont.WhiteSmallText())
        );
        break;
      case StackPart stack:
        if (stack.Stacks.Length > 0)
          into.Add(
            new SlideshowItemstackTextComponent(
              capi,
              stack.Stacks,
              StackSize,
              EnumFloat.Inline,
              cs => openDetailPageFor(HandbookSectionsPatch.PageCode(capi, cs))
            )
          );
        into.Add(
          new RichTextComponent(capi, stack.Text, CairoFont.WhiteSmallText())
        );
        break;
      case PageLinkPart link:
        into.Add(
          new LinkTextComponent(
            capi,
            link.Text,
            CairoFont.WhiteSmallText(),
            _ => openDetailPageFor(link.PageCode)
          )
        );
        break;
    }
  }
}
#endif
