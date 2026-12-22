using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="TreeKeys.AssertDeclaresBaseKeys"/>, the guard for the "call
/// <c>base.DeclareState</c> first" convention, <see cref="TreeKeys.AssertGolden"/> and
/// <see cref="TreeKeys.OfDeclared"/>.</summary>
[Collection(RepoRootCollection.Name)]
public class TreeKeysTests {
  private const string Domain = "plantedtreekeys";

  private class BaseEntity : ExBlockEntity {
    public int BaseField;

    protected override void DeclareState(ExBlockState state) =>
      state.Int("baseKey", () => BaseField, v => BaseField = v);
  }

  private sealed class GoodDerived : BaseEntity {
    public int DerivedField;

    protected override void DeclareState(ExBlockState state) {
      base.DeclareState(state);
      state.Int("derivedKey", () => DerivedField, v => DerivedField = v);
    }
  }

  private sealed class BadDerived : BaseEntity {
    public int DerivedField;

    // Skips base.DeclareState(state): BaseField silently stops saving.
    protected override void DeclareState(ExBlockState state) =>
      state.Int("derivedKey", () => DerivedField, v => DerivedField = v);
  }

  private static void Place(BlockEntity be) {
    be.Pos = new BlockPos(0, 0, 0);
    be.Block = TestBlocks.Configure(new Block(), "test:treekeysguard", 1);
  }

  [Fact]
  public void A_subclass_that_calls_base_passes() {
    var be = new GoodDerived();
    Place(be);

    TreeKeys.AssertDeclaresBaseKeys(be);
  }

  [Fact]
  [PlantedDefect(typeof(TreeKeys), nameof(TreeKeys.AssertDeclaresBaseKeys))]
  public void A_subclass_that_skips_base_fails_naming_the_type_and_the_missing_keys() {
    var be = new BadDerived();
    Place(be);

    InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
      () =>
        TreeKeys.AssertDeclaresBaseKeys(be)
    );

    Assert.Contains("BaseEntity", ex.Message, StringComparison.Ordinal);
    Assert.Contains("baseKey", ex.Message, StringComparison.Ordinal);
  }

  /// <summary>A repository holding <paramref name="keys"/> as <see cref="GoodDerived"/>'s tree-key
  /// golden, made the process's repo root until disposed.</summary>
  private sealed class Golden : IDisposable {
    private readonly string? _previousRoot = DefinitionGoldens.RepoRootOverride;
    private readonly PlantedFiles _files = new();

    public Golden(IEnumerable<string> keys) {
      _files.Write(
        $"mods/{Domain}/tests/goldens/{Domain}/treekeys/{nameof(GoodDerived)}.txt",
        string.Join("\n", keys) + "\n"
      );
      DefinitionGoldens.RepoRootOverride = _files.Root;
    }

    public void Dispose() {
      DefinitionGoldens.RepoRootOverride = _previousRoot;
      _files.Dispose();
    }
  }

  [Fact]
  [PlantedDefect(typeof(TreeKeys), nameof(TreeKeys.AssertGolden))]
  public void A_key_missing_from_the_golden_fails_naming_the_type() {
    var be = new GoodDerived();
    Place(be);
    using var golden = new Golden(
      TreeKeys.Of(be).Where(k => !k.StartsWith("derivedKey"))
    );

    InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
      () =>
        TreeKeys.AssertGolden(be, Domain, write: false)
    );

    Assert.StartsWith(
      "GoodDerived tree keys diverged from its golden",
      ex.Message
    );
    Assert.Contains("derivedKey:int", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public void Keys_matching_the_golden_pass() {
    var be = new GoodDerived();
    Place(be);
    using var golden = new Golden(TreeKeys.Of(be));

    TreeKeys.AssertGolden(be, Domain, write: false);
  }

  private sealed class Hosting : BlockEntity { }

  private sealed class Unrelated : BlockEntity { }

  private sealed class PrefixWriter(BlockEntity be) : BlockEntityBehavior(be) {
    private string _prefix = "unset";

    public override void Initialize(ICoreAPI api, JsonObject properties) {
      base.Initialize(api, properties);
      _prefix = properties["prefix"].AsString(_prefix);
    }

    public override void ToTreeAttributes(ITreeAttribute tree) =>
      tree.SetInt(_prefix + "Count", 0);
  }

  private static Block Declaring(
    string code,
    int id,
    string entityClass,
    string prefix
  ) {
    Block block = TestBlocks.Configure(new Block(), code, id);
    block.EntityClass = entityClass;
    block.BlockEntityBehaviors =
    [
      new BlockEntityBehaviorType
      {
        Name = nameof(PrefixWriter),
        properties = JsonObject.FromJson($"{{\"prefix\":\"{prefix}\"}}"),
      },
    ];
    return block;
  }

  [Fact]
  public void Declared_behaviours_write_their_keys_with_the_entitys() {
    using var world = new TestWorld();
    world
      .RegisterClass(nameof(Hosting), typeof(Hosting))
      .RegisterClass(nameof(Unrelated), typeof(Unrelated))
      .RegisterClass(nameof(PrefixWriter), typeof(PrefixWriter));
    world.Register(Declaring("test:left", 1, nameof(Hosting), "left"));
    world.Register(Declaring("test:right", 2, nameof(Hosting), "right"));
    world.Register(Declaring("test:other", 3, nameof(Unrelated), "other"));

    IReadOnlyList<string> keys = TreeKeys.OfDeclared(typeof(Hosting), world);

    Assert.Equal(
      ["leftCount:int", "rightCount:int"],
      keys.Where(k => k.EndsWith("Count:int", StringComparison.Ordinal))
    );
    Assert.Contains("posx:int", keys);
  }
}
