using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace ExpandedLib.Scenarios;

/// <summary>The <c>expect</c> forms that read the text a player is shown, each by lang key:
/// <c>{ at, help: [ { lang } ... ], control? }</c> (the rows the block offers the held stack, in order),
/// <c>{ refusal: { lang } }</c> (the last in-game error since the previous step) and
/// <c>{ slot | held, iteminfo: [ { lang } ... ] }</c> (the lines of the held item's info, in order, each
/// read as <see cref="SetupInfoExpect"/> reads a <c>lang</c>). Both layers read and test them here.</summary>
internal static class SetupTextExpect {
  private const string DefaultDomain = "game:";

  /// <summary>Whether the <c>expect</c> body reads help rows.</summary>
  public static bool IsHelp(JObject body) => body["help"] != null;

  /// <summary>Whether the <c>expect</c> body reads the last in-game error.</summary>
  public static bool IsRefusal(JObject body) => body["refusal"] != null;

  /// <summary>Whether the <c>expect</c> body reads a held item's info.</summary>
  public static bool IsItemInfo(JObject body) => body["iteminfo"] != null;

  /// <summary>Whether the <c>expect</c> body is any of the three.</summary>
  public static bool Is(JObject body) =>
    IsHelp(body) || IsRefusal(body) || IsItemInfo(body);

  /// <summary>Checks the keys of a help, refusal or item info reading.</summary>
  /// <exception cref="SetupFileException">The body has a key besides its form's, a help reading has no
  /// <c>at</c>, an entry is no <c>{ "lang": "&lt;key&gt;" }</c>, an item info reading is empty or names both
  /// or neither of <c>slot</c> and <c>held</c>, <c>held</c> is not <c>true</c>, or the slot is no hotbar
  /// index.</exception>
  public static void Validate(JObject body, SetupJson.Where at) {
    if (IsRefusal(body)) {
      SetupJson.RefuseUnknown(body, at, "refusal");
      Entry(body["refusal"], at.In("refusal"));
      return;
    }
    if (IsHelp(body)) {
      SetupJson.RefuseUnknown(body, at, "at", "help", "control");
      if (body["at"] == null)
        throw at.Fail("a help reading takes \"at\".");
      Entries(body["help"], at.In("help"), false);
      if (body["control"] != null)
        SetupJson.String(body["control"], at.In("control"));
      return;
    }
    SetupJson.RefuseUnknown(body, at, "slot", "held", "iteminfo");
    if ((body["slot"] == null) == (body["held"] == null))
      throw at.Fail("takes one of \"slot\" and \"held\".");
    if (body["held"] != null && !SetupJson.Bool(body["held"], at.In("held")))
      throw at.In("held").Fail("takes true.");
    if (body["slot"] != null) {
      int slot = SetupJson.Integer(body["slot"], at.In("slot"));
      if (slot < 0 || slot >= SetupSlotExpect.Slots)
        throw at.In("slot")
          .Fail($"takes a hotbar index from 0 to {SetupSlotExpect.Slots - 1}.");
    }
    Entries(body["iteminfo"], at.In("iteminfo"), true);
  }

  /// <summary>The keys of the rows a help reading names, in order.</summary>
  public static IReadOnlyList<string> HelpKeys(JObject body) =>
    Keys(body["help"]!);

  /// <summary>The keys the rows of <paramref name="help"/> name that the game's help hud shows for the
  /// selection, in order: a row with a stack list that <c>GetMatchingStacks</c> empties is left out, and
  /// a row with no stack list is left out when its <c>ShouldApply</c> answers false.</summary>
  /// <param name="help">What <c>Block.GetPlacedBlockInteractionHelp</c> returned; null for none.</param>
  /// <param name="block">The selection the player looks at.</param>
  public static IReadOnlyList<string> Offered(
    WorldInteraction[]? help,
    BlockSelection block
  ) {
    var shown = new List<string>();
    foreach (WorldInteraction row in help ?? []) {
      ItemStack[]? stacks = row.Itemstacks;
      if (stacks != null && row.GetMatchingStacks != null) {
        stacks = row.GetMatchingStacks(row, block, null);
        if (stacks == null || stacks.Length == 0)
          continue;
      }
      if (
        stacks != null
        || row.ShouldApply == null
        || row.ShouldApply(row, block, null)
      )
        shown.Add(row.ActionLangCode);
    }
    return shown;
  }

  /// <summary>Tests the offered rows against a help reading.</summary>
  /// <param name="body">The <c>expect</c> body.</param>
  /// <param name="offered">The keys <see cref="Offered"/> returned.</param>
  /// <returns>What differs, or null when the reading names exactly the offered rows in their order. A
  /// <c>game:</c> prefix is the same key as none.</returns>
  public static string? HelpMismatch(
    JObject body,
    IReadOnlyList<string> offered
  ) {
    IReadOnlyList<string> expected = HelpKeys(body);
    return expected.Select(Bare).SequenceEqual(offered.Select(Bare))
      ? null
      : $"offers [{string.Join(", ", offered)}], expected [{string.Join(", ", expected)}]";
  }

  /// <summary>Tests the last in-game error against a refusal reading.</summary>
  /// <param name="body">The <c>expect</c> body.</param>
  /// <param name="refused">The errors sent to the player since the previous step, in order, as
  /// <c>SendIngameError</c> took them: the code and the message, null when the game resolves the code
  /// through <c>ingameerror-&lt;code&gt;</c>.</param>
  /// <param name="unformatted">The current language's <c>Lang.GetUnformatted</c>; null takes the
  /// game's.</param>
  /// <returns>What differs, or null when the last error is the key's: the code resolves to it, or the
  /// message is the key (a language that echoes keys) or one line of the key's template.</returns>
  public static string? RefusalMismatch(
    JObject body,
    IReadOnlyList<(string Code, string? Message)> refused,
    System.Func<string, string>? unformatted = null
  ) {
    string key = (string)body["refusal"]!["lang"]!;
    if (refused.Count == 0)
      return $"was not refused, expected lang \"{key}\"";
    (string code, string? message) = refused[^1];
    bool same =
      message == null
        ? Bare("ingameerror-" + code) == Bare(key)
        : Bare(message) == Bare(key)
          || SetupInfoExpect.Match(
            [message.Trim()],
            body["refusal"]!,
            unformatted
          ) != null;
    return same
      ? null
      : $"was refused with code {code}{(message == null ? "" : $" and text \"{message}\"")}, expected lang \"{key}\"";
  }

  /// <summary>Tests the lines of an item's info against an item info reading.</summary>
  /// <param name="body">The <c>expect</c> body.</param>
  /// <param name="lines">The info text's <see cref="SetupInfoExpect.Lines"/>.</param>
  /// <param name="unformatted">The current language's <c>Lang.GetUnformatted</c>; null takes the
  /// game's.</param>
  /// <returns>What differs, or null when each entry's template lines are found as a run of consecutive
  /// lines after the run of the entry before.</returns>
  public static string? ItemInfoMismatch(
    JObject body,
    IReadOnlyList<string> lines,
    System.Func<string, string>? unformatted = null
  ) {
    int from = 0;
    foreach (JToken entry in (JArray)body["iteminfo"]!) {
      var regexes = SetupInfoExpect.Patterns(entry, unformatted);
      int first = SetupInfoExpect.IndexOf(lines, regexes, from);
      if (first < 0)
        return $"has no line from line {from + 1} on that matches {SetupInfoExpect.Describe(entry, unformatted)}; it reads: {string.Join(" | ", lines)}";
      from = first + regexes.Length;
    }
    return null;
  }

  private static string Bare(string key) =>
    key.StartsWith(DefaultDomain, StringComparison.Ordinal)
      ? key[DefaultDomain.Length..]
      : key;

  private static IReadOnlyList<string> Keys(JToken entries) =>
    [.. ((JArray)entries).Select(e => (string)e["lang"]!)];

  private static void Entries(JToken? token, SetupJson.Where at, bool nonEmpty) {
    JArray list = SetupJson.Array(token, at);
    if (nonEmpty && list.Count == 0)
      throw at.Fail("takes at least one entry.");
    for (int i = 0; i < list.Count; i++)
      Entry(list[i], at.At(i));
  }

  private static void Entry(JToken? token, SetupJson.Where at) {
    JObject entry = SetupJson.Object(token, at);
    SetupJson.RefuseUnknown(entry, at, "lang");
    SetupJson.String(entry["lang"], at.In("lang"));
  }
}
