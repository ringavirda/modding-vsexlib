#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.Common;
using ExpandedLib.DevTools;
using ExpandedLib.Registries;

namespace ExpandedLib.Recording;

/// <summary>What a <c>command</c> entry holds.</summary>
internal static class RecorderCommands
{
  /// <summary>How far apart, in milliseconds, a command and the chat lines repeating its reply can be.</summary>
  public const long ReplyWindowMs = 5000;

  /// <summary>The command as typed, <paramref name="prefix"/> included.</summary>
  public static string Text(char prefix, string name, string args) =>
    string.IsNullOrEmpty(args) ? prefix + name : $"{prefix}{name} {args}";

  /// <summary>Whether the command is the recorder's own, <c>exmod record</c>.</summary>
  public static bool IsOwn(string name, string args) =>
    name.Equals(DevToolsCommands.Root, StringComparison.OrdinalIgnoreCase)
    && args.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
      == RecordSubCommand.Name;

  /// <summary>The lines the game answers a server command with, in the player's language.</summary>
  public static JArray ServerReply(
    TextCommandResult result,
    string name,
    string lang
  )
  {
    var lines = new JArray();
    if (result.StatusMessage is { Length: > 0 } message)
      Split(
        lines,
        message.Contains('\n') ? message
          : result.MessageParams == null ? Lang.GetL(lang, message)
          : Lang.GetL(lang, message, result.MessageParams)
      );
    if (result.Status == EnumCommandStatus.NoSuchCommand)
      lines.Add(Lang.GetL(lang, "No such command exists"));
    if (result.Status == EnumCommandStatus.Error)
      lines.Add(Lang.GetL(lang, "For help, type <code>/help {0}</code>", name));
    return lines;
  }

  /// <summary>The lines the game shows for a client command.</summary>
  public static JArray ClientReply(TextCommandResult result)
  {
    var lines = new JArray();
    if (result.StatusMessage is { Length: > 0 } message)
      Split(lines, Lang.Get(message));
    if (result.Status == EnumCommandStatus.NoSuchCommand)
      lines.Add(Lang.Get("No such command exists"));
    return lines;
  }

  /// <summary>The entries without the <c>chat</c> entries that only repeat a command's reply: each line of
  /// the chat text, split at newlines, is a line of the reply of a <c>command</c> entry whose time is within
  /// <see cref="ReplyWindowMs"/> of the chat's, before or after it.</summary>
  /// <param name="entries">The recording's entries, in order.</param>
  /// <returns>The entries in the same order; a command keeps its reply.</returns>
  public static List<JObject> WithoutRepeatedReplies(
    IReadOnlyList<JObject> entries
  )
  {
    var replies = new List<(long T, HashSet<string> Lines)>();
    foreach (JObject entry in entries)
      if (
        (string?)entry["kind"] == "command"
        && entry["reply"] is JArray { Count: > 0 } reply
      )
        replies.Add(
          ((long)entry["t"]!, [.. reply.Values<string>().OfType<string>()])
        );
    return
    [
      .. entries.Where(entry =>
        (string?)entry["kind"] != "chat"
        || (string?)entry["text"] is not { } text
        || !replies.Exists(r =>
          Math.Abs((long)entry["t"]! - r.T) <= ReplyWindowMs
          && text.Split('\n').All(r.Lines.Contains)
        )
      ),
    ];
  }

  private static void Split(JArray lines, string message)
  {
    foreach (string line in message.Split('\n'))
      lines.Add(line);
  }
}

/// <summary>Hands each command a recording player runs, and the result it gets, to the recorder.</summary>
internal static class RecorderCommandPatches
{
  [HarmonyPatch(
    typeof(ChatCommandApi),
    nameof(ChatCommandApi.Execute),
    typeof(string),
    typeof(IServerPlayer),
    typeof(int),
    typeof(string),
    typeof(Action<TextCommandResult>)
  )]
  internal static class Server
  {
    private static void Prefix(
      ICoreAPI ___api,
      string commandName,
      IServerPlayer player,
      string args,
      ref Action<TextCommandResult>? onCommandComplete
    ) =>
      Observe(
        ___api,
        recorder => recorder.ServerCommand(player, commandName, args),
        ref onCommandComplete
      );
  }

  [HarmonyPatch(
    typeof(ChatCommandApi),
    nameof(ChatCommandApi.Execute),
    typeof(string),
    typeof(IClientPlayer),
    typeof(int),
    typeof(string),
    typeof(Action<TextCommandResult>)
  )]
  internal static class Client
  {
    private static void Prefix(
      ICoreAPI ___api,
      string commandName,
      string args,
      ref Action<TextCommandResult>? onCommandComplete
    ) =>
      Observe(
        ___api,
        recorder => recorder.ClientCommand(commandName, args),
        ref onCommandComplete
      );
  }

  // Nothing thrown here may reach the command: the game's own callback runs first and alone.
  private static void Observe(
    ICoreAPI api,
    System.Func<PlayRecorderModSystem, Action<TextCommandResult>?> begin,
    ref Action<TextCommandResult>? onCommandComplete
  )
  {
    try
    {
      if (
        api.ModLoader.GetModSystem<PlayRecorderModSystem>() is not { } recorder
        || begin(recorder) is not { } observe
      )
        return;
      Action<TextCommandResult>? game = onCommandComplete;
      onCommandComplete = result =>
      {
        game?.Invoke(result);
        try
        {
          observe(result);
        }
        catch (Exception e)
        {
          api.Logger.Error(
            "Play recording command not written: {0}",
            e.Message
          );
        }
      };
    }
    catch (Exception e)
    {
      api.Logger.Error("Play recording command not written: {0}", e.Message);
    }
  }
}
#endif
