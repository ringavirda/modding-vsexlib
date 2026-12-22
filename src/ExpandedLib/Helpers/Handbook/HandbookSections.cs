#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ExpandedLib.Blocks;
using ExpandedLib.Catalogues;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace ExpandedLib.Helpers;

/// <summary>A piece of a handbook line.</summary>
internal abstract record HandbookPart;

/// <summary>Plain text.</summary>
internal sealed record TextPart(string Text) : HandbookPart;

/// <summary>Stacks shown as one clickable slideshow, each opening its own page, then the
/// <paramref name="Text"/> that names them.</summary>
internal sealed record StackPart(ItemStack[] Stacks, string Text)
  : HandbookPart;

/// <summary>A link that opens the handbook page <paramref name="PageCode"/>.</summary>
internal sealed record PageLinkPart(string Text, string PageCode)
  : HandbookPart;

/// <summary>A generated section of a block's handbook page: an optional heading, by its lang key,
/// and its lines.</summary>
internal sealed record HandbookSection(
  string? HeadingKey,
  HandbookPart[][] Lines
);

/// <summary>The sections a block's handbook page gains from its loaded definition, as a model that
/// <see cref="HandbookSectionsRender"/> turns into rich text.</summary>
internal static class HandbookSections
{
  private const string Slot = "\u0001";
  private const string Indent = "    ";
  private const string IngredientForKey = "Ingredient for";
  private const string CreatedByKey = "Created by";
  private const string RccBehaviorName = "ExRightClickConstructable";
  private const string TextPagesPath = "config/handbook";

  private static readonly Regex StoredPlaceholder = new(@"\{[^}]*\}");

  private static readonly ConditionalWeakTable<
    ICoreClientAPI,
    Dictionary<string, List<(string Domain, string Title)>>
  > TextPageTitles = new();

  /// <summary>Builds the Drives or Driven by section of a block; set by the Industry module, which
  /// holds the mechanical-power node types, and null while that module is not loaded.</summary>
  internal static System.Func<ICoreClientAPI, Block, HandbookSection?>? MpLinks;

  /// <summary>The sections of <paramref name="collectible"/>'s handbook page in page order; none
  /// for a collectible that has nothing to state. An item has the Bill section alone.</summary>
  public static List<HandbookSection> For(
    ICoreClientAPI capi,
    CollectibleObject collectible
  )
  {
    var sections = new List<HandbookSection>();
    if (collectible is not Block block)
    {
      Add(sections, HandbookBill.Section(capi.World, collectible));
      return sections;
    }
    Add(sections, Guide(capi, block));
    Add(sections, Operating(capi, block));
    Add(sections, Makes(capi, block, JobRegistry.Shared));
    Add(sections, MpLinks?.Invoke(capi, block));
    Add(sections, HandbookStructures.PartOf(capi, block));
    Add(sections, BuiltInPlace(capi.World, block));
    Add(sections, HandbookBill.Section(capi.World, block));
    return sections;
  }

  /// <summary>The generated Ingredient for and Created by lists of <paramref name="collectible"/>'s page,
  /// headed by vanilla's own lang keys so the renderer can join them to vanilla's sections; none for a
  /// collectible no route makes or takes in.</summary>
  public static List<HandbookSection> ProcessLists(
    ICoreClientAPI capi,
    CollectibleObject collectible
  ) =>
    ProcessLists(
      capi,
      collectible,
      ProcessText.Shared,
      ProcessWords.Of(capi.World)
    );

  internal static List<HandbookSection> ProcessLists(
    ICoreClientAPI capi,
    CollectibleObject collectible,
    ProcessText text,
    ProcessWords words
  )
  {
    var sections = new List<HandbookSection>();
    if (collectible.Code == null)
      return sections;
    string code = collectible.Code.ToString();
    Add(
      sections,
      ProcessList(capi, IngredientForKey, text.IngredientFor(code, words))
    );
    Add(sections, ProcessList(capi, CreatedByKey, text.CreatedBy(code, words)));
    return sections;
  }

  private static HandbookSection? ProcessList(
    ICoreClientAPI capi,
    string headingKey,
    IReadOnlyList<ProcessListEntry> entries
  )
  {
    if (entries.Count == 0)
      return null;
    var lines = new List<HandbookPart[]>();
    foreach (ProcessListEntry entry in entries)
    {
      ItemStack[] stacks =
      [
        .. entry.Codes.Select(c => StackOf(capi.World, c)).OfType<ItemStack>(),
      ];
      lines.Add([new StackPart(stacks, entry.Head)]);
      foreach (string detail in entry.Details)
        lines.Add([new TextPart(Indent + detail)]);
    }
    return new HandbookSection(headingKey, [.. lines]);
  }

  private static ItemStack? StackOf(IWorldAccessor world, string code)
  {
    var location = new AssetLocation(code);
    CollectibleObject? found =
      (CollectibleObject?)world.GetItem(location) ?? world.GetBlock(location);
    return found == null ? null : new ItemStack(found);
  }

  private static void Add(List<HandbookSection> into, HandbookSection? section)
  {
    if (section != null)
      into.Add(section);
  }

  /// <summary>One row per construction stage after the first, numbered from 1, then a Total row
  /// summing each material across the stages in first-seen order. An optional stage reads Optional in place
  /// of its number and stays out of the total. A stage that takes neither
  /// material nor tool keeps its row, reading none. Null for a block with no stages or whose
  /// stages all take nothing.</summary>
  internal static HandbookSection? BuiltInPlace(
    IWorldAccessor world,
    Block block
  )
  {
    ExConstructionStage[]? stages = block
      .BlockEntityBehaviors?.FirstOrDefault(b => b.Name == RccBehaviorName)
      ?.properties?["stages"].AsObject<ExConstructionStage[]>(null);
    if (stages == null)
      return null;

    var lines = new List<HandbookPart[]>();
    var totals =
      new List<(string Key, ItemStack[] Stacks, string Name, int Quantity)>();
    bool anyTakes = false;
    for (int i = 1; i < stages.Length; i++)
    {
      var parts = new List<HandbookPart>
      {
        new TextPart(
          (
            stages[i].Optional
              ? Lang.Get(ExlibLang.HandbookBuiltinplaceOptional)
              : Lang.Get(ExlibLang.HandbookBuiltinplaceStage, i)
          ) + ": "
        ),
      };
      var items = new List<HandbookPart>();
      foreach (ExConstructionIngredient ing in stages[i].RequireStacks ?? [])
      {
        (string key, ItemStack[] stacks, string name) = Material(world, ing);
        items.Add(MaterialPart(stacks, ing.Quantity, name));
        if (stages[i].Optional)
          continue;
        int at = totals.FindIndex(t => t.Key == key);
        if (at < 0)
          totals.Add((key, stacks, name, ing.Quantity));
        else
          totals[at] = totals[at] with
          {
            Quantity = totals[at].Quantity + ing.Quantity,
          };
      }
      if (stages[i].Tool != null)
        items.Add(
          new TextPart(
            Lang.Get(
                ExlibLang.ConstructionInfoTool,
                ExRightClickConstruction.ToolKindName(world, stages[i].Tool!)
              )
              .Trim()
          )
        );
      if (ExRightClickConstruction.OffHandName(world, stages[i]) is { } offHand)
        items.Add(
          new TextPart(
            Lang.Get(ExlibLang.ConstructionInfoOffhand, offHand).Trim()
          )
        );
      anyTakes |= items.Count > 0;
      parts.AddRange(Separated(items));
      if (items.Count == 0)
        parts.Add(new TextPart(Lang.Get(ExlibLang.HandbookBuiltinplaceNone)));
      lines.Add([.. parts]);
    }
    if (!anyTakes)
      return null;

    if (totals.Count > 0)
    {
      var parts = new List<HandbookPart>
      {
        new TextPart(Lang.Get(ExlibLang.HandbookBuiltinplaceTotal) + ": "),
      };
      parts.AddRange(
        Separated(
          totals.Select(t => MaterialPart(t.Stacks, t.Quantity, t.Name))
        )
      );
      lines.Add([.. parts]);
    }
    return new HandbookSection(ExlibLang.HandbookBuiltinplace, [.. lines]);
  }

  private static (string Key, ItemStack[] Stacks, string Name) Material(
    IWorldAccessor world,
    ExConstructionIngredient ingredient
  )
  {
    ExConstructionIngredient ing = ingredient.Clone();
    if (ing.Code != null)
      ing.Code = new AssetLocation(
        StoredPlaceholder.Replace(ing.Code.ToString(), "*")
      );
    ing.Resolve(world, "handbook built in place");
    if (ing.MatchesByPattern)
    {
      string patternName = ExRightClickConstruction.IngredientName(world, ing);
      return (
        $"{ing.Type}|{ing.Code}|{patternName}",
        [
          .. ConstructionHints
            .Matching(world, ing)
            .Select(c => new ItemStack(c, ing.Quantity)),
        ],
        patternName
      );
    }
    string name = ExRightClickConstruction.ExactName(world, ing);
    return (
      $"{ing.Type}|{ing.Code}|{name}",
      ing.ResolvedItemStack == null ? [] : [ing.ResolvedItemStack.Clone()],
      name
    );
  }

  private static StackPart MaterialPart(
    ItemStack[] stacks,
    int quantity,
    string name
  ) =>
    new(
      stacks,
      Lang.Get(ExlibLang.ConstructionInfoStack, quantity, name).Trim()
    );

  private static IEnumerable<HandbookPart> Separated(
    IEnumerable<HandbookPart> items
  )
  {
    bool first = true;
    foreach (HandbookPart item in items)
    {
      if (!first)
        yield return new TextPart(", ");
      first = false;
      yield return item;
    }
  }

  /// <summary>One line per interaction of each control of the block's
  /// <see cref="IHandbookOperatingHelp"/>, in order: the control's name when it has one, then the
  /// hotkeys joined to the mouse button, then the action text. Null when the block has no
  /// implementation or it returns no interaction. A line whose rendered text equals an earlier
  /// one is dropped.</summary>
  /// <summary>The Makes section of a machine's page: one line per job the block works, its made part then the piece
  /// it is made from, each opening its page; null for a block that works no job.</summary>
  internal static HandbookSection? Makes(
    ICoreClientAPI capi,
    Block block,
    JobRegistry jobs
  )
  {
    var lines = new List<HandbookPart[]>();
    foreach (Job job in jobs.WorkedBy(block))
    {
      ResolvedJob resolved = jobs.Resolved(job, capi.World);
      if (
        resolved.Output.ResolvedItemStack is not { } made
        || resolved.Piece.ResolvedItemStack is not { } piece
      )
        continue;
      lines.Add(
        [
          new StackPart(
            [made],
            Lang.Get(
              ExlibLang.HandbookMakesLine,
              made.GetName(),
              piece.GetName()
            )
          ),
        ]
      );
    }
    return lines.Count == 0
      ? null
      : new HandbookSection(ExlibLang.HandbookMakes, [.. lines]);
  }

  internal static HandbookSection? Operating(ICoreClientAPI capi, Block block)
  {
    HandbookControl[]? help = block
      .GetCollectibleInterface<IHandbookOperatingHelp>()
      ?.GetHandbookOperatingHelp(capi);
    if (help == null || help.Length == 0)
      return null;
    string[] texts =
    [
      .. help.SelectMany(control =>
          control.Interactions.Select(i =>
          {
            string line = Lang.Get(
              ExlibLang.HandbookOperatingLine,
              InputName(capi, i),
              Lang.Get(i.ActionLangCode)
            );
            return control.NameLangCode == null
              ? line
              : Lang.Get(
                ExlibLang.HandbookOperatingControl,
                Lang.Get(control.NameLangCode),
                line
              );
          })
        )
        .Distinct(),
    ];
    if (texts.Length == 0)
      return null;
    return new HandbookSection(
      ExlibLang.HandbookOperating,
      [.. texts.Select(text => (HandbookPart[])[new TextPart(text)])]
    );
  }

  private static string InputName(ICoreClientAPI capi, WorldInteraction input)
  {
    string button = input.MouseButton switch
    {
      EnumMouseButton.Right => Lang.Get(ExlibLang.HandbookOperatingRight),
      EnumMouseButton.Left => Lang.Get(ExlibLang.HandbookOperatingLeft),
      EnumMouseButton other => other.ToString(),
    };
    string[] codes =
      input.HotKeyCodes is { Length: > 0 } ? input.HotKeyCodes
      : string.IsNullOrEmpty(input.HotKeyCode) ? []
      : [input.HotKeyCode];
    return codes
      .Select(code => HotkeyName(capi, code))
      .Reverse()
      .Aggregate(
        button,
        (name, key) => Lang.Get(ExlibLang.HandbookOperatingHotkey, key, name)
      );
  }

  private static string HotkeyName(ICoreClientAPI capi, string code)
  {
    HotKey? hotkey = null;
    capi.Input?.HotKeys?.TryGetValue(code, out hotkey);
    return hotkey?.CurrentMapping?.ToString() ?? code;
  }

  /// <summary>The Guide line: a link to the text page named by the block's
  /// <c>attributes.handbook.page</c>, titled as the page of that code in the block's own domain is,
  /// else as the first such page in asset location order. Null when the block names none or no
  /// loaded text page has that code.</summary>
  internal static HandbookSection? Guide(ICoreClientAPI capi, Block block)
  {
    string? code = block.Attributes?["handbook"]?["page"]?.AsString();
    if (string.IsNullOrEmpty(code))
      return null;
    if (!TextPages(capi).TryGetValue(code, out var titles))
      return null;
    string title =
      titles.FirstOrDefault(t => t.Domain == block.Code.Domain).Title
      ?? titles[0].Title;

    string[] parts = Lang.Get(ExlibLang.HandbookGuide, Slot).Split(Slot, 2);
    var line = new List<HandbookPart>();
    if (parts[0].Length > 0)
      line.Add(new TextPart(parts[0]));
    line.Add(new PageLinkPart(Lang.Get(title), code));
    if (parts.Length > 1 && parts[1].Length > 0)
      line.Add(new TextPart(parts[1]));
    return new HandbookSection(
      null,
      [
        [.. line],
      ]
    );
  }

  private static Dictionary<
    string,
    List<(string Domain, string Title)>
  > TextPages(ICoreClientAPI capi) =>
    TextPageTitles.GetValue(
      capi,
      c =>
      {
        var titles =
          new Dictionary<string, List<(string Domain, string Title)>>();
        var pages = c.Assets?.GetMany<GuiHandbookTextPage>(
          c.Logger,
          TextPagesPath
        );
        if (pages != null)
          foreach (
            (AssetLocation location, GuiHandbookTextPage page) in pages.OrderBy(
              pair => pair.Key.ToString()
            )
          )
            if (page?.pageCode != null && page.Title != null)
            {
              if (!titles.TryGetValue(page.pageCode, out var list))
                titles[page.pageCode] = list = [];
              list.Add((location.Domain, page.Title));
            }
        return titles;
      }
    );
}
#endif
