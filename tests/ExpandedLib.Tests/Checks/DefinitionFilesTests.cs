using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using ExpandedLib.Checks;
using ExpandedLib.Definitions;
using ExpandedLib.Registries;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Definitions read from a domain's asset files beside the code-first ones:
/// <see cref="DefinitionGoldens.Collect"/> over planted files and an emitted mod assembly,
/// <see cref="AssetCheckSource.BlockDefinitions"/> over a loaded world's assets.</summary>
[Collection("ExDefinitions")]
public sealed class DefinitionFilesTests : IDisposable {
  private const string PressFile = """
    { "code": "press", "variantgroups": [{ "code": "side", "states": ["north", "south"] }] }
    """;

  private readonly string _domain = $"planteddefs{Guid.NewGuid():N}";
  private readonly PlantedFiles _files = new();
  private readonly ILogger? _logger = EntityRegistry.Logger;

  public DefinitionFilesTests() {
    // A world another test started leaves its logger here, which the Tests assembly's lookups warn into.
    EntityRegistry.Logger = null;
    ExDefinitions.Clear();
    RepoPaths.Register(_domain, _files.Root);
  }

  public void Dispose() {
    EntityRegistry.Logger = _logger;
    ExDefinitions.Clear();
    _files.Dispose();
  }

  // An assembly of _domain, with one provider of the block "press" when asked.
  private Assembly ModAssembly(bool providesPress = false) {
    var asm = AssemblyBuilder.DefineDynamicAssembly(
      new AssemblyName(_domain),
      AssemblyBuilderAccess.Run
    );
    asm.SetCustomAttribute(
      new CustomAttributeBuilder(
        typeof(ExDomainAttribute).GetConstructor([typeof(string)])!,
        [_domain]
      )
    );
    ModuleBuilder module = asm.DefineDynamicModule(_domain);
    if (!providesPress)
      return asm;
    TypeBuilder type = module.DefineType(
      "Planted.Press",
      TypeAttributes.Public | TypeAttributes.Class,
      typeof(object),
      [typeof(IExBlockDefProvider)]
    );
    MethodInfo declared = typeof(IExBlockDefProvider).GetMethod(
      nameof(IExBlockDefProvider.Definitions)
    )!;
    MethodBuilder method = type.DefineMethod(
      declared.Name,
      MethodAttributes.Public | MethodAttributes.Static,
      declared.ReturnType,
      [typeof(string)]
    );
    ILGenerator il = method.GetILGenerator();
    il.Emit(OpCodes.Ldc_I4_1);
    il.Emit(OpCodes.Newarr, typeof(ExBlockDef));
    il.Emit(OpCodes.Dup);
    il.Emit(OpCodes.Ldc_I4_0);
    il.Emit(OpCodes.Ldarg_0);
    il.Emit(OpCodes.Ldstr, "press");
    il.Emit(
      OpCodes.Call,
      typeof(ExBlockDef).GetMethod(
        nameof(ExBlockDef.Create),
        [typeof(string), typeof(string)]
      )!
    );
    il.Emit(OpCodes.Stelem_Ref);
    il.Emit(OpCodes.Ret);
    type.DefineMethodOverride(method, declared);
    type.CreateType();
    return asm;
  }

  private void Plant(string relative, string text) =>
    _files.Write($"assets/{_domain}/{relative}", text);

  // Fails when Collect or CollectOwned leaves the file definitions out, or reads them for an
  // assembly of another domain.
  [Fact]
  public void Collect_reads_the_definition_files_of_the_domains_own_assembly() {
    Plant("blocktypes/forming/press.json", PressFile);
    Plant("itemtypes/ore/lump.json", """{ "code": "lump" }""");
    Plant("recipes/grid/press.json", """[{ "name": "a" }, { "name": "b" }]""");
    Assembly asm = ModAssembly();

    foreach (
      var defs in new[]
      {
        DefinitionGoldens.Collect(_domain, asm),
        DefinitionGoldens.CollectOwned(_domain, asm),
      }
    ) {
      Assert.Equal(
        [
          "blocktypes/forming/press.json",
          "itemtypes/ore/lump.json",
          "recipes/grid/press.json",
        ],
        defs.Select(d => d.Location.Path)
      );
      ExBlockDef press = Assert.Single(defs.OfType<ExBlockDef>());
      Assert.Equal($"{_domain}:press-*", press.Any);
      Assert.True(JToken.DeepEquals(JToken.Parse(PressFile), press.ToJson()));
      Assert.Equal("lump", Assert.Single(defs.OfType<ExItemDef>()).Code);
      ExRecipeDef recipes = Assert.Single(defs.OfType<ExRecipeDef>());
      Assert.Equal(("grid", 2), (recipes.Category, recipes.Count));
    }
    Assert.DoesNotContain(
      DefinitionGoldens.Collect(_domain, GetType().Assembly),
      d => d.Location.Path == "itemtypes/ore/lump.json"
    );
  }

  // Fails when a golden check reads Collect's list, the file definitions with it.
  [Fact]
  public void The_golden_checks_leave_file_definitions_out() {
    Plant("blocktypes/press.json", PressFile);
    Assembly asm = ModAssembly();
    using var goldens = new PlantedFiles();

    Assert.NotEmpty(DefinitionGoldens.Collect(_domain, asm));
    Assert.Empty(DefinitionGoldens.Cases(_domain, asm));
    Assert.Empty(
      DefinitionGoldens
        .CheckCompleteness(_domain, asm, goldens.Root, null)
        .missing
    );
    DefinitionGoldens.WriteAll(_domain, asm, goldens.Root, "1", null);
    Assert.False(
      System.IO.File.Exists(goldens.Path($"{_domain}/blocktypes/press.json"))
    );
  }

  // Fails when Collect takes both definitions of one location.
  [Fact]
  public void A_code_first_definition_and_a_file_of_one_location_throw() {
    Plant("blocktypes/press.json", PressFile);
    Assembly asm = ModAssembly(providesPress: true);

    var ex = Assert.Throws<InvalidOperationException>(() =>
      DefinitionGoldens.CollectOwned(_domain, asm)
    );

    Assert.StartsWith(
      $"{_domain}:blocktypes/press.json is both a code-first definition and the file",
      ex.Message
    );
  }

  // Fails when GoldenBlocktypes lists no asset file, or Premise.Covers cuts its path at the
  // goldens folder alone.
  [Fact]
  public void The_golden_blocktypes_take_in_the_domains_blocktype_files() {
    Plant("blocktypes/forming/press.json", PressFile);

    string listed = Assert.Single(SelectorCoverage.GoldenBlocktypes(_domain));

    Assert.Equal(
      _files.Path($"assets/{_domain}/blocktypes/forming/press.json"),
      System.IO.Path.GetFullPath(System.IO.Path.Combine(RepoPaths.Root, listed))
    );
    Premise.Covers([$"{_domain}/blocktypes/forming/press.json"], _domain);
  }

  private TestWorld Loaded(params (string Path, string Text)[] blocktypes) {
    var world = new TestWorld();
    world
      .Api.Assets.GetMany("blocktypes/", _domain)
      .Returns([
        .. blocktypes.Select(t =>
          ExSyntheticAsset.Create(
            new AssetLocation(_domain, t.Path),
            Encoding.UTF8.GetBytes(t.Text),
            new ExDefinitionOrigin()
          )
        ),
      ]);
    return world;
  }

  // Fails when BlockDefinitions leaves the blocktype files out, or yields the injected asset of a
  // registered definition as a second one.
  [Fact]
  public void A_loaded_blocktype_file_is_a_definition_beside_the_registered_ones() {
    ExBlockDef crate = ExBlockDef.Create(_domain, "crate");
    ExDefinitions.RegisterBlock(crate);
    using TestWorld world = Loaded(
      ("blocktypes/crate.json", crate.ToJson().ToString()),
      ("blocktypes/forming/press.json", PressFile)
    );

    var defs = new AssetCheckSource(world.Api).BlockDefinitions(_domain);

    Assert.Equal(
      ["blocktypes/crate.json", "blocktypes/forming/press.json"],
      defs.Select(d => d.Location.Path)
    );
  }

  // Fails when ExDefFile reads a root or group key in its own case only, keeps a disabled file, or
  // DefinitionCatalogueCheck multiplies a group that is added.
  [Fact]
  public void The_catalogue_check_reads_a_file_as_the_games_loader_does() {
    using TestWorld world = Loaded(
      (
        "blocktypes/chest.json",
        """
        { "Code": "chest", "variantGroups": [{ "Code": "size", "States": ["small"] }] }
        """
      ),
      (
        "blocktypes/lamp.json",
        """
        { "code": "lamp", "variantgroups": [
          { "code": "metal", "states": ["iron"] },
          { "code": "broken", "states": ["broken"], "Combine": "Add" } ] }
        """
      ),
      ("blocktypes/off.json", """{ "code": "off", "Enabled": false }"""),
      ("blocktypes/gone.json", """{ "code": "gone" }""")
    );
    foreach (
      (string code, int id) in new[]
      {
        ("chest-small", 900),
        ("lamp-iron", 901),
        ("lamp-broken", 902),
      }
    )
      world.Register(
        new Block { Code = new AssetLocation(_domain, code), BlockId = id }
      );

    var source = new AssetCheckSource(world.Api);

    CheckResult result = DefinitionCatalogueCheck.Run(source, _domain);

    Assert.Equal(
      ["chest", "lamp", "gone"],
      source.BlockDefinitions(_domain).Select(d => d.Code)
    );
    Assert.StartsWith(
      $"{_domain}:gone registers no block",
      Assert.Single(result.Errors)
    );
  }
}
