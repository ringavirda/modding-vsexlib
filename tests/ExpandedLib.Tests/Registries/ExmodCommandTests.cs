using System.Collections.Generic;
using System.Reflection;
using ExpandedLib.Catalogues;
using ExpandedLib.Helpers;
using ExpandedLib.Migrations;
using ExpandedLib.Networks;
using ExpandedLib.Registries;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// <see cref="CommandRegistry.RegisterAll"/> over the exlib assembly: which root and sub-commands
/// register on each side, and that each wires up a handler.
/// </summary>
public class ExmodCommandTests {
  #region A fluent IChatCommand fake

  /// <summary>What one built command recorded: its description, its handler and its sub-commands by name.</summary>
  private sealed class CommandSpy {
    public string? Description;
    public OnCommandDelegate? Handler;
    public string? Privilege;
    public readonly Dictionary<string, CommandSpy> SubCommands = new();
  }

  // NSubstitute's default auto-substitute is a fresh one per call; the fluent chain needs every
  // member to resolve back to the same spy.
  private static IChatCommand FakeCommand(CommandSpy spy, IChatCommand? parent) {
    var cmd = Substitute.For<IChatCommand>();
    cmd.WithDescription(Arg.Do<string>(d => spy.Description = d)).Returns(cmd);
    cmd.WithArgs(Arg.Any<ICommandArgumentParser[]>()).Returns(cmd);
    cmd.RequiresPrivilege(Arg.Do<string>(p => spy.Privilege = p)).Returns(cmd);
    cmd.HandleWith(Arg.Do<OnCommandDelegate>(h => spy.Handler = h))
      .Returns(cmd);
    cmd.BeginSubCommand(Arg.Any<string>())
      .Returns(ci => {
        string name = ci.Arg<string>();
        if (!spy.SubCommands.TryGetValue(name, out var subSpy))
          spy.SubCommands[name] = subSpy = new CommandSpy();
        return FakeCommand(subSpy, cmd);
      });
    cmd.EndSubCommand().Returns(parent ?? cmd);
    return cmd;
  }

  /// <summary>An <see cref="IChatCommandApi"/> whose <c>GetOrCreate</c> is idempotent by name: repeat
  /// calls for the same root return fresh fakes wrapping the same spy.</summary>
  private static (
    IChatCommandApi Api,
    Dictionary<string, CommandSpy> Roots
  ) FakeChatCommandApi(ICoreAPI ownerApi) {
    var roots = new Dictionary<string, CommandSpy>();
    var chatApi = Substitute.For<IChatCommandApi>();
    chatApi.Parsers.Returns(new CommandArgumentParsers(ownerApi));
    chatApi
      .GetOrCreate(Arg.Any<string>())
      .Returns(ci => {
        string name = ci.Arg<string>();
        if (!roots.TryGetValue(name, out var spy))
          roots[name] = spy = new CommandSpy();
        return FakeCommand(spy, parent: null);
      });
    return (chatApi, roots);
  }

  #endregion

  #region RegisterAll wiring

  private static Mod FakeMod() {
    var mod = Substitute.For<Mod>();
    typeof(Mod)
      .GetProperty("Info")!
      .SetValue(mod, new ModInfo { ModID = "exlib", Version = "1.0.0" });
    return mod;
  }

  private static ICoreClientAPI FakeApi(
    EnumAppSide side,
    out Dictionary<string, CommandSpy> roots
  ) {
    var world = new TestWorld();
    var api = Substitute.For<ICoreClientAPI>();
    var (chatApi, r) = FakeChatCommandApi(api);
    roots = r;

    api.Side.Returns(side);
    api.ChatCommands.Returns(chatApi);
    ((ICoreAPI)api).ChatCommands.Returns(chatApi);
    api.Logger.Returns(world.Log);
    ((ICoreAPI)api).Logger.Returns(world.Log);

    var modLoader = world.Mods;
    modLoader.Register(new BlockEntityHealModSystem());
    modLoader.Register(new NetworkHighlightModSystem());
    api.ModLoader.Returns(modLoader);
    ((ICoreAPI)api).ModLoader.Returns(modLoader);

    var clientPlayer = Substitute.For<IClientPlayer>();
    clientPlayer.PlayerUID.Returns("test");
    var clientWorld = Substitute.For<IClientWorldAccessor>();
    clientWorld.Player.Returns(clientPlayer);
    api.World.Returns(clientWorld);

    return api;
  }

  [Fact]
  public void Server_side_registers_the_root_and_its_server_subcommands() {
    ICoreClientAPI api = FakeApi(EnumAppSide.Server, out var roots);

    CommandRegistry.RegisterAll(api, FakeMod(), typeof(ExmodCommand).Assembly);

    Assert.True(roots.TryGetValue("exmod", out var exmod));
    Assert.NotNull(exmod.Handler); // the root's own help handler
    foreach (string name in new[] { "config", "recipes", "verify", "heal" })
      Assert.True(
        exmod.SubCommands.TryGetValue(name, out var sub) && sub.Handler != null,
        $"expected a wired handler under exmod {name}"
      );
    // Client-only options never attach on this side.
    Assert.False(exmod.SubCommands.ContainsKey("network"));
    Assert.False(exmod.SubCommands.ContainsKey("measure"));
  }

  [Fact]
  public void Client_side_registers_the_root_and_its_client_subcommands() {
    ICoreClientAPI api = FakeApi(EnumAppSide.Client, out var roots);

    CommandRegistry.RegisterAll(api, FakeMod(), typeof(ExmodCommand).Assembly);

    Assert.True(roots.TryGetValue("exmod", out var exmod));
    Assert.NotNull(exmod.Handler);
    Assert.True(exmod.SubCommands.TryGetValue("network", out var network));
    Assert.True(
      network.SubCommands.TryGetValue("hi", out var hi) && hi.Handler != null
    );
    Assert.True(
      network.SubCommands.TryGetValue("unhi", out var unhi)
        && unhi.Handler != null
    );
    Assert.True(
      exmod.SubCommands.TryGetValue("measure", out var measure)
        && measure.Handler != null
    );
    // Server-only options never attach on this side.
    Assert.False(exmod.SubCommands.ContainsKey("config"));
    Assert.False(exmod.SubCommands.ContainsKey("recipes"));
    Assert.False(exmod.SubCommands.ContainsKey("verify"));
    Assert.False(exmod.SubCommands.ContainsKey("heal"));
  }

  [Fact]
  public void Industry_assembly_registers_the_sound_subcommand_on_the_client() {
    ICoreClientAPI api = FakeApi(EnumAppSide.Client, out var roots);

    CommandRegistry.RegisterAll(
      api,
      FakeMod(),
      typeof(ExpandedLib.Industry.Helpers.SoundSubCommand).Assembly
    );

    Assert.True(roots.TryGetValue("exmod", out var exmod));
    Assert.True(
      exmod.SubCommands.TryGetValue("sound", out var sound)
        && sound.Handler != null
    );
  }

  #endregion

  #region Privileges through the registered tree

  private static Dictionary<string, CommandSpy> RegisteredServerRoots() {
    var world = new TestWorld();
    var api = Substitute.For<ICoreServerAPI>();
    var (chatApi, roots) = FakeChatCommandApi(api);
    api.Side.Returns(EnumAppSide.Server);
    api.ChatCommands.Returns(chatApi);
    ((ICoreAPI)api).ChatCommands.Returns(chatApi);
    api.Logger.Returns(world.Log);
    ((ICoreAPI)api).Logger.Returns(world.Log);
    var modLoader = world.Mods;
    modLoader.Register(new BlockEntityHealModSystem());
    api.ModLoader.Returns(modLoader);
    ((ICoreAPI)api).ModLoader.Returns(modLoader);
    Mod mod = FakeMod();
    foreach (
      Assembly asm in new[]
      {
        typeof(ExmodCommand).Assembly,
        typeof(ExpandedLib.Industry.Helpers.MoltenSubCommand).Assembly,
#if GAME_GE_1_22
        typeof(ExpandedLib.Testing.Live.ScenarioSubCommand).Assembly,
#endif
      }
    )
      CommandRegistry.RegisterAll(api, mod, asm);
    return roots;
  }

  // The game checks the root's privilege, then the sub-command's; a path is open when the player holds every one set.
  private static bool Admits(
    CommandSpy root,
    CommandSpy sub,
    IServerPlayer player
  ) =>
    (root.Privilege == null || player.HasPrivilege(root.Privilege))
    && (sub.Privilege == null || player.HasPrivilege(sub.Privilege));

  private static IServerPlayer PlayerHolding(params string[] privileges) {
    var player = Substitute.For<IServerPlayer>();
    player.HasPrivilege(Arg.Any<string>()).Returns(false);
    foreach (string privilege in privileges)
      player.HasPrivilege(privilege).Returns(true);
    return player;
  }

  // Fails when the server root requires controlserver again, or a sub-command drops its own privilege.
  [Fact]
  public void A_chat_player_is_admitted_to_molten_and_to_no_other_server_subcommand() {
    var roots = RegisteredServerRoots();
    CommandSpy exmod = roots["exmod"];
    IServerPlayer player = PlayerHolding(Privilege.chat);

    Assert.True(Admits(exmod, exmod.SubCommands["molten"], player));
    foreach (
      string name in new[]
      {
        "verify",
        "heal",
        "config",
        "recipes",
#if GAME_GE_1_22
        "scenario",
#endif
      }
    )
      Assert.False(
        Admits(exmod, exmod.SubCommands[name], player),
        $"a chat-only player reached /exmod {name}"
      );
  }

  // Fails when a sub-command asks for a privilege an op lacks, or the root shuts an op out.
  [Fact]
  public void An_op_is_admitted_to_every_server_subcommand() {
    var roots = RegisteredServerRoots();
    CommandSpy exmod = roots["exmod"];
    IServerPlayer op = PlayerHolding(Privilege.chat, Privilege.controlserver);

    foreach (var (name, sub) in exmod.SubCommands)
      Assert.True(Admits(exmod, sub, op), $"an op was refused /exmod {name}");
  }

  // Fails when creative is no longer enough: the tree admits the player and Dispatch must go past its privilege gate to the target step.
  [Fact]
  public void A_creative_player_without_controlserver_passes_the_tree_and_is_served_by_molten() {
    var roots = RegisteredServerRoots();
    CommandSpy exmod = roots["exmod"];
    var world = new TestWorld();
    world.RegisterItem("game:ingot-iron", 1500f);
    TestPlayer player = world.Player();
    player.GameMode = EnumGameMode.Creative;
    player.ServerPlayer!.HasPrivilege(Privilege.chat).Returns(true);
    player.Entity.World = world.World;

    Assert.True(
      Admits(exmod, exmod.SubCommands["molten"], player.ServerPlayer)
    );
    Assert.False(
      Admits(exmod, exmod.SubCommands["verify"], player.ServerPlayer)
    );
    TextCommandResult result =
      ExpandedLib.Industry.Helpers.MoltenSubCommand.Dispatch(
        player.ServerPlayer,
        "iron",
        10,
        0f,
        "en"
      );
    Assert.DoesNotContain("command-molten-denied", result.StatusMessage);
    Assert.Contains("command-molten-target", result.StatusMessage);
  }

  // Fails when the creative gate in Dispatch is dropped: the tree admits the survival player, Dispatch must refuse.
  [Fact]
  public void A_survival_player_without_controlserver_passes_the_tree_and_is_refused_by_molten() {
    var roots = RegisteredServerRoots();
    CommandSpy exmod = roots["exmod"];
    var world = new TestWorld();
    world.RegisterItem("game:ingot-iron", 1500f);
    TestPlayer player = world.Player();
    player.GameMode = EnumGameMode.Survival;
    player.ServerPlayer!.HasPrivilege(Privilege.chat).Returns(true);
    player.Entity.World = world.World;

    Assert.True(
      Admits(exmod, exmod.SubCommands["molten"], player.ServerPlayer)
    );
    TextCommandResult result =
      ExpandedLib.Industry.Helpers.MoltenSubCommand.Dispatch(
        player.ServerPlayer,
        "iron",
        10,
        0f,
        "en"
      );
    Assert.Equal(EnumCommandStatus.Error, result.Status);
    Assert.Contains("command-molten-denied", result.StatusMessage);
  }

  #endregion

  #region VerifySubCommand.Dispatch

  // TestLang echoes the lang key back unformatted; asserts check the key, not the rendered text.
  [Fact]
  public void Verify_rejects_a_domain_no_loaded_mod_answers_to() {
    var world = new TestWorld();
    world.Mods.Add("stub", "1.0.0");

    TextCommandResult result = VerifySubCommand.Dispatch(
      world.Api,
      "nosuchmod",
      "en"
    );

    Assert.Equal(EnumCommandStatus.Error, result.Status);
    Assert.Contains("command-verify-unknown", result.StatusMessage);
  }

  [Fact]
  public void Verify_over_a_known_domain_with_nothing_shipped_reports_zero_errors() {
    var world = new TestWorld();
    world.Mods.Add("stub", "1.0.0");

    TextCommandResult result = VerifySubCommand.Dispatch(
      world.Api,
      "stub",
      "en"
    );

    Assert.Equal(EnumCommandStatus.Success, result.Status);
    Assert.Contains("command-verify-summary", result.StatusMessage);
  }

  // Fails when a catalogue's load errors are not kept past the log, are counted or listed under another domain, are
  // held twice when both sides load the same file, or outlive their world.
  [Fact]
  public void Verify_lists_the_load_problems_of_the_domain_asked_for() {
    var world = new TestWorld();
    world.Mods.Add("stub", "1.0.0");
    world.Mods.Add("other", "1.0.0");
    LoadProblems.ResetForWorld();
    var log = new RecordingLogger();
    log.Expect(EnumLogType.Error, "[exlib]");
    log.Expect(EnumLogType.Warning, "load problems");
    world.Log.Expect(EnumLogType.Error, "[exlib]");
    string[] errors =
    [
      "stub:config/jobs/a.json: id: is missing",
      "stub:config/jobs/b.json: inputs: is missing",
      "other:config/jobs/c.json: id: is missing",
      "skipping a def with no code",
    ];
    for (int side = 0; side < 2; side++)
      new CatalogueLoadReport("jobs", 4, 0, errors).Log(log);

    Assert.Equal(errors[..2], LoadProblems.Of("stub"));
    Assert.Equal([errors[3]], LoadProblems.Of("exlib"));
    TextCommandResult result = VerifySubCommand.Dispatch(
      world.Api,
      "stub",
      "en"
    );
    Assert.Equal(EnumCommandStatus.Error, result.Status);
    Assert.Equal(errors[..2], result.StatusMessage.Split('\n')[1..]);

    LoadProblems.LogCounts(log);
    Assert.Equal(
      "[exlib] load problems: exlib 1, other 1, stub 2; list them with /exmod verify <domain>",
      Assert.Single(log.Warnings)
    );

    ExWorldState.ResetOnLoad(world.Api);
    Assert.Empty(LoadProblems.Of(null));
  }

  #endregion

  #region HealSubCommand.Dispatch

  [Fact]
  public void Heal_reports_the_healer_s_own_count() {
    var world = new TestWorld();
    var healer = new BlockEntityHealModSystem();
    ReflectionHelpers.SetField(healer, "_sapi", world.Api);

    TextCommandResult result = HealSubCommand.Dispatch(healer, "en");

    // A bare world has no orphaned block entities to heal.
    Assert.Equal(EnumCommandStatus.Success, result.Status);
    Assert.Contains("command-heal-result", result.StatusMessage);
    Assert.Equal(0, healer.HealLoadedChunks());
  }

  #endregion

  #region NetworkSubCommand.DispatchHi / DispatchUnhi

  [Fact]
  public void Network_hi_reports_success_and_does_not_throw_with_no_client_channel() {
    var highlight = new NetworkHighlightModSystem();

    TextCommandResult result = NetworkSubCommand.DispatchHi(highlight);

    Assert.Equal(EnumCommandStatus.Success, result.Status);
  }

  [Fact]
  public void Network_unhi_reports_success_and_does_not_throw_with_no_client_channel() {
    var highlight = new NetworkHighlightModSystem();

    TextCommandResult result = NetworkSubCommand.DispatchUnhi(highlight);

    Assert.Equal(EnumCommandStatus.Success, result.Status);
  }

  // Fails when the network sub-command drops its controlserver requirement.
  [Fact]
  public void The_network_highlight_command_requires_controlserver() {
    ICoreClientAPI api = FakeApi(EnumAppSide.Client, out var roots);

    CommandRegistry.RegisterAll(api, FakeMod(), typeof(ExmodCommand).Assembly);

    Assert.Equal(
      Privilege.controlserver,
      roots["exmod"].SubCommands["network"].Privilege
    );
  }

  /// <summary>A server-side highlight with no networks, and the world its pushes reach.</summary>
  private static (
    NetworkHighlightModSystem Highlight,
    IServerWorldAccessor World
  ) ServerHighlight() {
    var highlight = new NetworkHighlightModSystem();
    var sapi = Substitute.For<ICoreServerAPI>();
    ReflectionHelpers.SetField(highlight, "_sapi", sapi);
    ReflectionHelpers.SetField(
      highlight,
      "_networks",
      new BlockNetworkModSystem()
    );
    return (highlight, sapi.World);
  }

  private static void Request(
    NetworkHighlightModSystem highlight,
    IServerPlayer player
  ) =>
    ReflectionHelpers.Invoke(
      highlight,
      "OnRequest",
      player,
      new NetworkHighlightRequest { Enable = true }
    );

  // Fails when the server's request handler drops its controlserver check: a chat player's request is pushed.
  [Fact]
  public void A_highlight_request_from_a_player_without_controlserver_is_dropped() {
    var (highlight, world) = ServerHighlight();
    IServerPlayer player = PlayerHolding(Privilege.chat);

    Request(highlight, player);

    world
      .DidNotReceive()
      .HighlightBlocks(
        Arg.Any<IPlayer>(),
        Arg.Any<int>(),
        Arg.Any<List<BlockPos>>(),
        Arg.Any<List<int>>()
      );
  }

  // Fails when the request handler checks a privilege other than controlserver: an operator's request is dropped.
  [Fact]
  public void A_highlight_request_from_a_controlserver_player_is_pushed() {
    var (highlight, world) = ServerHighlight();
    IServerPlayer player = PlayerHolding(Privilege.controlserver);

    Request(highlight, player);

    world
      .Received(1)
      .HighlightBlocks(
        player,
        Arg.Any<int>(),
        Arg.Any<List<BlockPos>>(),
        Arg.Any<List<int>>()
      );
  }

  #endregion

  #region MeasureSubCommand.Dispatch

  [Fact]
  public void Measure_with_no_word_reports_the_current_setting() {
    var world = new TestWorld();
    ICoreClientAPI api = ClientApiFor(world, "test");
    var pref = new MeasurePreference();

    TextCommandResult result = MeasureSubCommand.Dispatch(
      api,
      "exlib",
      pref,
      rawWord: null
    );

    Assert.Equal(EnumCommandStatus.Success, result.Status);
  }

  [Fact]
  public void Measure_with_an_invalid_word_is_rejected() {
    var world = new TestWorld();
    ICoreClientAPI api = ClientApiFor(world, "test");
    var pref = new MeasurePreference();

    TextCommandResult result = MeasureSubCommand.Dispatch(
      api,
      "exlib",
      pref,
      "furlongs"
    );

    Assert.Equal(EnumCommandStatus.Error, result.Status);
  }

  [Fact]
  public void Measure_with_a_valid_word_sets_the_preference_for_that_player() {
    var world = new TestWorld();
    const string uid = "measuretest";
    ICoreClientAPI api = ClientApiFor(world, uid);
    var pref = new MeasurePreference();

    TextCommandResult result = MeasureSubCommand.Dispatch(
      api,
      "exlib",
      pref,
      "imperial"
    );

    Assert.Equal(EnumCommandStatus.Success, result.Status);
    Assert.Equal("imperial", ExPreferences.GetForPlayer(uid, pref.Key));
  }

  private static ICoreClientAPI ClientApiFor(TestWorld world, string uid) {
    var api = Substitute.For<ICoreClientAPI>();
    var player = Substitute.For<IClientPlayer>();
    player.PlayerUID.Returns(uid);
    var clientWorld = Substitute.For<IClientWorldAccessor>();
    clientWorld.Player.Returns(player);
    api.World.Returns(clientWorld);
    api.Logger.Returns(world.Log);
    return api;
  }

  #endregion
}
