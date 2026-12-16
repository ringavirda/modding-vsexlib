using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="ChatSource"/> over planted sources.</summary>
public class ChatSourceTests {
  private static string[] Run(string source) {
    using var files = new PlantedFiles();
    files.Write("src/Planted.cs", source);
    return [.. ChatSource.Check(files.Path("src"))];
  }

  // Fails when every method is allowed to write chat.
  [Theory]
  [InlineData("SendMessage")]
  [InlineData("SendLocalisedMessage")]
  [InlineData("ShowChatMessage")]
  [PlantedDefect(typeof(ChatSource), nameof(ChatSource.Check))]
  public void Chat_in_a_block_method_is_a_finding(string call) =>
    Assert.Equal(
      [$"Planted.cs: OnBlockInteract calls {call}"],
      Run(
        $$"""
        class B {
          bool OnBlockInteract(IPlayer p) {
            p.{{call}}(1, "x");
            return true;
          }
        }
        """
      )
    );

  // Fails when the TextCommandResult and TextCommandCallingArgs rules are dropped.
  [Theory]
  [InlineData(
    "TextCommandResult Run(Foo a) { a.SendMessage(1); return null; }"
  )]
  [InlineData(
    "void Run(TextCommandCallingArgs a) { a.Caller.SendMessage(1); }"
  )]
  [InlineData(
    "void Start() { api.ChatCommands.Create(\"x\").HandleWith(args => { args.Caller.SendMessage(1); return null; }); }"
  )]
  [PlantedDefect(typeof(ChatSource), nameof(ChatSource.Check))]
  public void Chat_in_a_command_handler_is_clean(string method) =>
    Assert.Empty(Run($"class C {{ {method} }}"));

  // Fails when a call in a lambda is judged by nothing, or by the lambda alone.
  [Fact]
  [PlantedDefect(typeof(ChatSource), nameof(ChatSource.Check))]
  public void A_lambda_is_judged_by_the_method_around_it() =>
    Assert.Equal(
      ["Planted.cs: Tick calls SendMessage"],
      Run("class C { void Tick() { Each(p => { p.SendMessage(1); }); } }")
    );

  // Fails when comments or string literals are read as calls.
  [Fact]
  [PlantedDefect(typeof(ChatSource), nameof(ChatSource.Check))]
  public void Chat_named_in_a_comment_or_string_is_not_a_call() =>
    Assert.Empty(
      Run(
        """
        class C {
          void Tick() {
            // p.SendMessage(1);
            string s = "p.SendMessage(1); {";
            /* p.ShowChatMessage(1) */
          }
        }
        """
      )
    );

  // Fails when a method after a string holding a brace is read in the wrong scope.
  [Fact]
  [PlantedDefect(typeof(ChatSource), nameof(ChatSource.Check))]
  public void A_brace_in_a_string_does_not_move_the_scope() =>
    Assert.Equal(
      ["Planted.cs: Second calls SendMessage"],
      Run(
        """
        class C {
          TextCommandResult First() { var s = "}"; return null; }
          void Second(P p) { p.SendMessage(1); }
        }
        """
      )
    );
}
