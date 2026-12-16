#if GAME_GE_1_22
using System;
using System.Linq;
using ExpandedLib.DevTools;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The <c>chat</c> entries of the play recorder: the lines that repeat the reply of a <c>command</c>
/// entry within five seconds of it are left out of the file, every other line is kept.</summary>
public sealed class RecorderChatTests : IDisposable
{
  private readonly RecorderRig _rig = new();

  public RecorderChatTests()
  {
    ((IServerWorldAccessor)_rig.World.Api.World).WorldName.Returns(
      "Test World"
    );
    _rig.StartClient();
    _rig.Begin();
  }

  public void Dispose() => _rig.Dispose();

  private void Command(string reply) =>
    _rig
      .System.ServerCommand(_rig.Player, "help", "")
      ?.Invoke(TextCommandResult.Success(reply));

  private void Chat(string text) =>
    _rig.World.ClientApi.Event.ChatMessage += Raise.Event<ChatLineDelegate>(
      0,
      text,
      EnumChatType.Notification,
      ""
    );

  private (JObject[] Commands, string[] Chats) Written()
  {
    _rig.System.Stop(_rig.Player);
    var (doc, _) = RecordingReader.Read(Assert.Single(_rig.Zips()));
    return (
      [.. doc.Entries.Where(e => (string?)e["kind"] == "command")],
      [
        .. doc
          .Entries.Where(e => (string?)e["kind"] == "chat")
          .Select(e => (string)e["text"]!),
      ]
    );
  }

  // Fails when the client does not hook the in-game error event.
  [Fact]
  public void An_ingame_error_is_written_with_its_code_and_text()
  {
    _rig.World.ClientApi.Event.InGameError += Raise.Event<IngameErrorDelegate>(
      this,
      "iiex-castingbed-toohot",
      "Wait for the pig to harden before collecting it!"
    );

    _rig.System.Stop(_rig.Player);
    var (doc, _) = RecordingReader.Read(Assert.Single(_rig.Zips()));
    JObject error = Assert.Single(
      doc.Entries.Where(e => (string?)e["kind"] == "error")
    );
    Assert.Equal("iiex-castingbed-toohot", (string?)error["code"]);
    Assert.Equal(
      "Wait for the pig to harden before collecting it!",
      (string?)error["text"]
    );
  }

  // Fails when the chat message that carries the whole reply is written again, or the command loses its reply.
  [Fact]
  public void A_chat_message_repeating_the_whole_reply_is_left_out_and_the_command_keeps_it()
  {
    Command("alpha\nbeta");
    Chat("alpha\nbeta");

    var (commands, chats) = Written();

    Assert.Empty(chats);
    Assert.Equal(
      ["alpha", "beta"],
      Assert.Single(commands)["reply"]!.Values<string>()
    );
  }

  // Fails when only a chat message of the whole reply is matched, not one of its lines.
  [Fact]
  public void A_chat_message_of_one_reply_line_is_left_out()
  {
    Command("alpha\nbeta");
    Chat("beta");

    Assert.Empty(Written().Chats);
  }

  // Fails when a line the reply does not hold is left out beside one it does.
  [Fact]
  public void A_chat_message_with_a_line_the_reply_lacks_is_kept()
  {
    Command("alpha\nbeta");
    Chat("alpha\ngamma");

    Assert.Equal(["alpha\ngamma"], Written().Chats);
  }

  // Fails when the five seconds are not counted from the command to the chat.
  [Fact]
  public void A_chat_message_five_seconds_after_the_command_is_left_out()
  {
    Command("alpha");
    _rig.Pass(50);
    Chat("alpha");

    Assert.Empty(Written().Chats);
  }

  // Fails when the window is not five seconds, or a late chat line is dropped.
  [Fact]
  public void A_chat_message_past_five_seconds_is_kept()
  {
    Command("alpha");
    _rig.Pass(51);
    Chat("alpha");

    Assert.Equal(["alpha"], Written().Chats);
  }

  // Fails when only a chat line after the command is dropped, so the order of the two packets matters.
  [Fact]
  public void A_chat_message_before_the_command_is_left_out()
  {
    Chat("alpha");
    _rig.Pass(10);
    Command("alpha");

    Assert.Empty(Written().Chats);
  }

  // Fails when a command long after the chat line takes it for a repeat.
  [Fact]
  public void A_chat_message_more_than_five_seconds_before_the_command_is_kept()
  {
    Chat("alpha");
    _rig.Pass(51);
    Command("alpha");

    Assert.Equal(["alpha"], Written().Chats);
  }

  // Fails when a chat line is dropped with no command to repeat.
  [Fact]
  public void A_chat_message_matching_no_reply_is_kept()
  {
    Command("alpha");
    Chat("something else");

    Assert.Equal(["something else"], Written().Chats);
  }

  // Fails when the same text is dropped with no command near it.
  [Fact]
  public void A_chat_message_with_no_command_at_all_is_kept()
  {
    Chat("alpha");

    Assert.Equal(["alpha"], Written().Chats);
  }
}
#endif
