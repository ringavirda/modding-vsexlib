using System;
using System.Collections.Generic;
using System.IO;
using ExpandedLib.Assembling;
using ExpandedLib.Testing;
using Newtonsoft.Json;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Xunit;
using Scene = ExpandedLib.Tests.HandAssemblyFixTests.Scene;

namespace ExpandedLib.Tests;

/// <summary>A hand assembly refusal names the tool by a noun per pattern word, not by the name of whichever item the pattern matches first.</summary>
[Collection(LangCollection.Name)]
public class HandAssemblyToolNounTests : IDisposable {
  private static readonly BlockPos Ground = new(64, 15, 64, 0);

  private readonly Dictionary<string, ITranslationService?> _saved = [];

  public HandAssemblyToolNounTests() => TestLang.Init();

  public void Dispose() {
    foreach ((string locale, ITranslationService? service) in _saved)
      if (service == null)
        Lang.AvailableLanguages.Remove(locale);
      else
        Lang.AvailableLanguages[locale] = service;
  }

  private void UseShippedLang(string locale) {
    Lang.AvailableLanguages.TryGetValue(locale, out var previous);
    _saved.TryAdd(locale, previous);
    Lang.AvailableLanguages[locale] = ShippedLang(locale);
  }

  private static ITranslationService ShippedLang(string locale) {
    var entries = JsonConvert.DeserializeObject<Dictionary<string, string>>(
      File.ReadAllText(
        Path.Combine(RepoPaths.Assets("exlib"), "lang", locale + ".json")
      )
    )!;
    string Lookup(string key) =>
      entries.TryGetValue(
        key.StartsWith("exlib:") ? key["exlib:".Length..] : key,
        out string? text
      )
        ? text
        : key;
    bool Has(string key) =>
      entries.ContainsKey(
        key.StartsWith("exlib:") ? key["exlib:".Length..] : key
      );
    var svc = Substitute.For<ITranslationService>();
    svc.LanguageCode.Returns(locale);
    svc.Get(Arg.Any<string>(), Arg.Any<object[]>())
      .Returns(ci =>
        string.Format(Lookup(ci.Arg<string>()), ci.Arg<object[]>())
      );
    svc.HasTranslation(Arg.Any<string>(), Arg.Any<bool>())
      .Returns(ci => Has(ci.Arg<string>()));
    svc.HasTranslation(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<bool>())
      .Returns(ci => Has(ci.Arg<string>()));
    return svc;
  }

  // Fails when a key refusal has no sentence in a shipped language.
  [Theory]
  [InlineData("en", HandAssemblyServer.Keyed, "That joint is already keyed.")]
  [InlineData("ru", HandAssemblyServer.Keyed, "Этот стык уже скреплён.")]
  [InlineData("uk", HandAssemblyServer.Keyed, "Цей стик уже скріплено.")]
  [InlineData("en", HandAssemblyServer.NoJoint, "No joint to key there.")]
  [InlineData(
    "ru",
    HandAssemblyServer.NoJoint,
    "Здесь нет стыка, чтобы скрепить."
  )]
  [InlineData(
    "uk",
    HandAssemblyServer.NoJoint,
    "Тут немає стику, щоб скріпити."
  )]
  public void KeyRefusals_ReadInEveryShippedLanguage(
    string locale,
    string code,
    string sentence
  ) {
    UseShippedLang(locale);

    Assert.Equal(sentence, HandAssemblyServer.Line(locale, code));
  }

  // Fails when the noun is the name of the first matching item, a metal and all.
  [Theory]
  [InlineData("en", "Needs a wrench in the off hand.")]
  [InlineData("ru", "Во второй руке нужно держать: гаечный ключ.")]
  [InlineData("uk", "У другій руці треба тримати: гайковий ключ.")]
  public void ToolNoun_WrenchPatternReadsWrench(string locale, string sentence) {
    UseShippedLang(locale);
    var scene = Scene.Standing(["ns"]);
    scene.World.RegisterItem("test:wrench-copper");
    scene.Player.ServerPlayer!.LanguageCode.Returns(locale);
    scene.Player.HoldOffHand(null);

    AssemblyResult? result = scene.Fix("ns", Ground, BlockFacing.UP);

    Assert.Equal(HandAssemblyServer.NeedsTool, result!.Code);
    Assert.Equal(
      sentence,
      HandAssemblyServer.Line(locale, result.Code, result.Args)
    );
  }

  // Fails when the crowbar has no entry in a shipped lang, so its refusal names the first matching item.
  [Theory]
  [InlineData("en", "crowbar")]
  [InlineData("ru", "монтировка")]
  [InlineData("uk", "лом")]
  public void ToolNoun_CrowbarPatternReadsCrowbar(string locale, string noun) {
    UseShippedLang(locale);
    var scene = Scene.Standing(["ns"]);
    scene.World.RegisterItem("game:crowbar-iron");

    Assert.Equal(
      noun,
      HandAssemblyServer.ToolNoun(scene.World.World, "game:crowbar-*", locale)
    );
  }

  // Fails when the trowel has no entry in a shipped lang, or an agreeing line leaves the feminine noun in the wrong case.
  [Theory]
  [InlineData("en", "Needs a trowel in the off hand.")]
  [InlineData("ru", "Во второй руке нужно держать: кельма.")]
  [InlineData("uk", "У другій руці треба тримати: кельма.")]
  public void ToolNoun_TrowelPatternReadsTrowelInTheToolLine(
    string locale,
    string sentence
  ) {
    UseShippedLang(locale);
    var scene = Scene.Standing(["ns"]);
    scene.World.RegisterItem("game:trowel-iron");

    string noun = HandAssemblyServer.ToolNoun(
      scene.World.World,
      "game:trowel-*",
      locale
    );

    Assert.Equal(
      sentence,
      HandAssemblyServer.Line(locale, HandAssemblyServer.NeedsTool, noun)
    );
  }

  // Fails when a word with no lang entry returns the bare word, not the item name.
  [Fact]
  public void ToolNoun_UnknownWordFallsBackToTheItemName() {
    var scene = Scene.Standing(["ns"]);
    scene.World.RegisterItem("test:saw-iron");
    string key = "exlib:handassembly-tool-saw";
    TestLang.Service.HasTranslation(key, Arg.Any<bool>()).Returns(false);
    try {
      string noun = HandAssemblyServer.ToolNoun(
        scene.World.World,
        "test:saw-*",
        "en"
      );

      Assert.Equal("test:item-saw-iron", noun);
    } finally {
      TestLang.Service.HasTranslation(key, Arg.Any<bool>()).Returns(true);
    }
  }

  // Fails when a pattern only a block matches reads back as the pattern, not the block's name.
  [Fact]
  public void ToolNoun_BlockOnlyToolReadsTheBlockName() {
    var scene = Scene.Standing(["ns"]);
    scene.World.Register(
      TestBlocks.Configure(new Block(), "test:vise-iron", 901)
    );
    string key = "exlib:handassembly-tool-vise";
    TestLang.Service.HasTranslation(key, Arg.Any<bool>()).Returns(false);
    try {
      string noun = HandAssemblyServer.ToolNoun(
        scene.World.World,
        "test:vise-*",
        "en"
      );

      Assert.Equal("test:block-vise-iron", noun);
    } finally {
      TestLang.Service.HasTranslation(key, Arg.Any<bool>()).Returns(true);
    }
  }

  // Fails when the survival gate words its refusal with the tool's item name.
  [Fact]
  public void Gate_SurvivalRefusalNamesTheNoun() {
    UseShippedLang("ru");
    var scene = Scene.Standing(["ns"]);
    scene.Player.GameMode = EnumGameMode.Survival;
    scene.Player.ServerPlayer!.LanguageCode.Returns("ru");
    string code = "";

    scene
      .Part("ns")
      .TryPlaceBlock(
        scene.World.World,
        scene.Player.Player,
        new ItemStack(scene.Part("ns")),
        Scene.Select(Ground, BlockFacing.UP),
        ref code
      );

    Assert.Contains(
      scene.Player.ServerPlayer!.ReceivedCalls(),
      call =>
        call.GetMethodInfo().Name == "SendIngameError"
        && (string)call.GetArguments()[1]!
          == "Во второй руке нужно держать: гаечный ключ."
    );
  }
}
