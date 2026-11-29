using System.Collections.Generic;
using ExpandedLib.DevTools;
using Vintagestory.API.Config;

namespace ExpandedLib.Registries;

/// <summary>The chat prompt that precedes a recording, and the pending choice it leaves behind.</summary>
internal static class RecordPrompt {
  /// <summary>How long after the prompt <c>start all</c> or <c>start touched</c> begins a recording, in ms.</summary>
  internal const long PendingMs = 60_000;

  internal const string All = "all";
  internal const string Touched = "touched";

  /// <summary>Whether <paramref name="choice"/> is one of the two recording choices.</summary>
  internal static bool IsChoice(string? choice) => choice is All or Touched;

  /// <summary>The prompt as one chat message: the lang text, then a <c>command://</c> link per choice.</summary>
  /// <param name="lang">Language code of the reader.</param>
  internal static string Build(string lang) =>
    Lang.GetL(lang, RecorderLang.CommandRecordPrompt)
    + " "
    + Link(All, Lang.GetL(lang, RecorderLang.CommandRecordChoiceAll))
    + " "
    + Link(Touched, Lang.GetL(lang, RecorderLang.CommandRecordChoiceTouched));

  private static string Link(string choice, string label) =>
    $"<a href=\"command:///exmod record start {choice}\">[{label}]</a>";
}

/// <summary>The players whose prompt is still open, each until <see cref="RecordPrompt.PendingMs"/> after it was shown.</summary>
internal sealed class RecordPending {
  private readonly Dictionary<string, long> _until = [];

  /// <summary>Opens the prompt for <paramref name="playerUid"/>, replacing an earlier one.</summary>
  /// <param name="nowMs">The world's elapsed milliseconds.</param>
  internal void Arm(string playerUid, long nowMs) =>
    _until[playerUid] = nowMs + RecordPrompt.PendingMs;

  /// <summary>Closes the player's prompt.</summary>
  /// <returns>True when it was open and had not run out; false otherwise.</returns>
  internal bool Take(string playerUid, long nowMs) =>
    _until.Remove(playerUid, out long until) && nowMs <= until;
}
