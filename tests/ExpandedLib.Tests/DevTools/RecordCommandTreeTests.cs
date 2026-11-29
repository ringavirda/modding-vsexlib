#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExpandedLib.DevTools;
using ExpandedLib.Recording;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The recorder hangs <c>record start|mark|stop</c> on the <c>exmod</c> root of each side through
/// <see cref="DevToolsCommands.Attach"/>, and the handlers it leaves there are the dispatchers the other tests
/// call.</summary>
[Collection(LangCollection.Name)]
public sealed class RecordCommandTreeTests
{
  public RecordCommandTreeTests() => TestLang.Init();

  // A root that keeps the path of each sub-command and the handler set on it.
  private sealed class Tree
  {
    private readonly Stack<string> _path = new();
    public readonly Dictionary<string, OnCommandDelegate> Handlers = [];
    public readonly IChatCommand Root = Substitute.For<IChatCommand>();

    public Tree()
    {
      Root.RequiresPrivilege(Arg.Any<string>()).Returns(Root);
      Root.BeginSubCommand(Arg.Any<string>())
        .Returns(call =>
        {
          _path.Push(call.Arg<string>());
          return Root;
        });
      Root.EndSubCommand()
        .Returns(_ =>
        {
          _path.Pop();
          return Root;
        });
      Root.WithDescription(Arg.Any<string>()).Returns(Root);
      Root.WithArgs(Arg.Any<ICommandArgumentParser[]>()).Returns(Root);
      Root.HandleWith(Arg.Any<OnCommandDelegate>())
        .Returns(call =>
        {
          Handlers[string.Join(' ', _path.ToArray().Reverse())] =
            call.Arg<OnCommandDelegate>();
          return Root;
        });
    }
  }

  private static TextCommandCallingArgs Called() =>
    new() { LanguageCode = "en" };

  // Fails when the server start does not attach the record tree to the exmod root.
  [Fact]
  public void The_server_start_hangs_record_on_the_exmod_root()
  {
    using var world = new TestWorld();
    var tree = new Tree();
    world.Api.ChatCommands.Parsers.Returns(
      new CommandArgumentParsers(world.Api)
    );
    world
      .Api.ChatCommands.GetOrCreate(DevToolsCommands.Root)
      .Returns(tree.Root);

    new PlayRecorderModSystem().StartServerSide(world.Api);

    Assert.Equal(
      ["record mark", "record start", "record stop"],
      tree.Handlers.Keys.Order()
    );
    tree.Root.Received().RequiresPrivilege(Privilege.chat);
    Assert.Equal(
      Lang.GetL("en", RecorderLang.CommandRecordPlayer),
      tree.Handlers["record stop"](Called()).StatusMessage
    );
  }

  // Fails when the client start does not attach the record tree to the exmod root.
  [Fact]
  public void The_client_start_hangs_record_on_the_exmod_root()
  {
    using var world = new TestWorld();
    var tree = new Tree();
    world.ClientApi.ChatCommands.Parsers.Returns(
      new CommandArgumentParsers(world.ClientApi)
    );
    world
      .ClientApi.ChatCommands.GetOrCreate(DevToolsCommands.Root)
      .Returns(tree.Root);

    new PlayRecorderModSystem().StartClientSide(world.ClientApi);

    Assert.Equal(
      ["record mark", "record start", "record stop"],
      tree.Handlers.Keys.Order()
    );
    Assert.Equal(
      Lang.GetL("en", RecorderLang.CommandRecordNone),
      tree.Handlers["record stop"](Called()).StatusMessage
    );
  }

  // Fails when the start handler reads the switch from anywhere but Allowed, or only once at attach.
  [Fact]
  public void The_server_start_reads_the_switch_when_it_runs()
  {
    using var world = new TestWorld();
    var tree = new Tree();
    world.Api.ChatCommands.Parsers.Returns(
      new CommandArgumentParsers(world.Api)
    );
    world
      .Api.ChatCommands.GetOrCreate(DevToolsCommands.Root)
      .Returns(tree.Root);
    Func<bool> saved = PlayRecorderModSystem.Allowed;
    try
    {
      PlayRecorderModSystem.Allowed = () => true;
      new PlayRecorderModSystem().StartServerSide(world.Api);
      PlayRecorderModSystem.Allowed = () => false;
      TextCommandCallingArgs args = Called();
      args.Caller = new Caller { Player = Substitute.For<IServerPlayer>() };
      args.Parsers = [Substitute.For<ICommandArgumentParser>()];

      Assert.Equal(
        Lang.GetL("en", RecorderLang.CommandRecordOff),
        tree.Handlers["record start"](args).StatusMessage
      );
    }
    finally
    {
      PlayRecorderModSystem.Allowed = saved;
    }
  }

  // Fails when a RecorderLang constant differs from the generated key of the same name.
  [Fact]
  public void The_recorder_keys_are_the_generated_exlib_keys()
  {
    var own = typeof(RecorderLang).GetFields(
      BindingFlags.Static | BindingFlags.NonPublic
    );
    Assert.NotEmpty(own);
    foreach (FieldInfo field in own)
      Assert.Equal(
        typeof(ExlibLang).GetField(field.Name)!.GetRawConstantValue(),
        field.GetRawConstantValue()
      );
  }
}
#endif
