using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using ExpandedLib.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;

namespace ExpandedLib.Testing;

/// <summary>Golden-file oracle for a block entity's save shape: <see cref="Of"/> reads back the keys
/// a fresh instance writes, and <see cref="AssertGolden"/> checks that list against a committed golden.</summary>
public static class TreeKeys {
  /// <summary>The keys a block entity of <paramref name="type"/> with no saved state writes, the
  /// behaviours its blocks declare included: the union over a probe block with no behaviour and, for
  /// each distinct behaviour declaration among the blocks of <paramref name="declared"/> that name
  /// the class, an entity on such a block with those behaviours created and initialised.</summary>
  /// <param name="type">A block entity class with a public parameterless constructor.</param>
  /// <param name="declared">A world loaded with the mods' blocks and classes
  /// (<see cref="TestWorld.LoadAsGame"/>); a type none of its blocks names writes only its own
  /// keys. A <c>MechanicalPowerMod</c> is registered and started in it when it holds none.</param>
  /// <returns>As <see cref="Of"/> returns them.</returns>
  [CheckHelper(
    "lists the keys a block entity and its declared behaviours write"
  )]
  public static IReadOnlyList<string> OfDeclared(Type type, TestWorld declared) {
    BlockEntity bare = Create(
      type,
      TestBlocks.Configure(new Block(), "exlib:probe", 1)
    );
    new TestWorld().Attach(bare);
    var keys = new SortedSet<string>(Of(bare), StringComparer.Ordinal);
    if (declared.Mods.GetModSystem<MechanicalPowerMod>() == null) {
      var power = new MechanicalPowerMod();
      declared.Mods.Register(power);
      power.Start(declared.Api);
    }
    foreach (Block block in Declarations(type, declared)) {
      BlockEntity be = Create(type, block);
      declared.Attach(be);
      be.CreateBehaviors(block, declared.World);
      foreach (BlockEntityBehavior behaviour in be.Behaviors)
        behaviour.Initialize(declared.Api, behaviour.properties);
      keys.UnionWith(Of(be));
    }
    return [.. keys];
  }

  private static BlockEntity Create(Type type, Block block) {
    var be = (BlockEntity)Activator.CreateInstance(type)!;
    be.Pos = new BlockPos(0, 1, 0);
    be.Block = block;
    return be;
  }

  // The first block by code of each distinct behaviour declaration on a block naming the type.
  private static IEnumerable<Block> Declarations(
    Type type,
    TestWorld declared
  ) =>
    declared
      .World.Blocks.Where(b =>
        b is { Code: not null, EntityClass: not null }
        && b.BlockEntityBehaviors is { Length: > 0 }
        && declared.Api.ClassRegistry.GetBlockEntity(b.EntityClass) == type
      )
      .OrderBy(b => b.Code.ToString(), StringComparer.Ordinal)
      .DistinctBy(b =>
        string.Join(
          "\n",
          b.BlockEntityBehaviors.Select(d => $"{d.Name} {d.properties}")
        )
      );

  /// <summary>The keys <paramref name="be"/> writes into <c>ToTreeAttributes</c>, sorted, each
  /// qualified with its attribute type ("temp:float"); a nested tree's keys are listed as
  /// "parent/child".</summary>
  [CheckHelper(
    "lists the keys a block entity writes, which the asserts compare"
  )]
  public static IReadOnlyList<string> Of(BlockEntity be) {
    var tree = new TreeAttribute();
    be.ToTreeAttributes(tree);
    var keys = new List<string>();
    Collect(tree, "", keys);
    keys.Sort(StringComparer.Ordinal);
    return keys;
  }

  private static void Collect(
    ITreeAttribute tree,
    string prefix,
    List<string> into
  ) {
    foreach (KeyValuePair<string, IAttribute> entry in tree) {
      string path = prefix + entry.Key;
      if (entry.Value is ITreeAttribute sub)
        Collect(sub, path + "/", into);
      else
        into.Add($"{path}:{TypeTag(entry.Value)}");
    }
  }

  // The attribute's own class name, minus the "Attribute" suffix and lowercased.
  private static string TypeTag(IAttribute attr) {
    string name = attr.GetType().Name;
    return (
      name.EndsWith("Attribute") ? name[..^"Attribute".Length] : name
    ).ToLowerInvariant();
  }

  /// <summary>Asserts that <paramref name="be"/>'s current <see cref="Of"/> matches the committed
  /// golden at <c>mods/&lt;mod&gt;/tests/goldens/&lt;domain&gt;/treekeys/&lt;ClassName&gt;.txt</c>, one
  /// key per line.</summary>
  public static void AssertGolden(BlockEntity be, string domain) =>
    AssertGolden(be, domain, DefinitionGoldens.WriteRequested);

  /// <summary>Asserts that <see cref="OfDeclared"/> of <paramref name="type"/> matches the same
  /// golden <see cref="AssertGolden(BlockEntity, string)"/> reads.</summary>
  /// <param name="type">As <see cref="OfDeclared"/> takes it.</param>
  /// <param name="declared">As <see cref="OfDeclared"/> takes it.</param>
  /// <param name="domain">The mod whose golden folder is read.</param>
  public static void AssertGolden(
    Type type,
    TestWorld declared,
    string domain
  ) =>
    Compare(
      type.Name,
      OfDeclared(type, declared),
      domain,
      DefinitionGoldens.WriteRequested
    );

  // write: rewrite the golden from the current keys and return without comparing.
  internal static void AssertGolden(
    BlockEntity be,
    string domain,
    bool write
  ) => Compare(be.GetType().Name, Of(be), domain, write);

  private static void Compare(
    string className,
    IReadOnlyList<string> actual,
    string domain,
    bool write
  ) {
    string file = DefinitionGoldens.SolutionRelative(
      $"mods/{domain}/tests/goldens/{domain}/treekeys/{className}.txt"
    );

    if (write) {
      Directory.CreateDirectory(Path.GetDirectoryName(file)!);
      File.WriteAllLines(file, actual);
      return;
    }

    if (!File.Exists(file))
      throw new InvalidOperationException($"missing tree-key golden: {file}");
    string[] expected = File.ReadAllLines(file);
    if (!expected.SequenceEqual(actual))
      throw new InvalidOperationException(
        $"{className} tree keys diverged from its golden {file}:\n"
          + $"expected: {string.Join(", ", expected)}\n"
          + $"actual:   {string.Join(", ", actual)}"
      );
  }

  /// <summary>Guards the "call <c>base.DeclareState</c> first" convention: for each type in
  /// <paramref name="be"/>'s hierarchy that overrides <c>DeclareState</c>, asserts every key that
  /// level declares also shows up in the instance's real, built <c>Persisted</c> state.</summary>
  public static void AssertDeclaresBaseKeys(BlockEntity be) {
    ExBlockState real = RealStateOf(be);
    var realKeys = new HashSet<string>(real.Keys, StringComparer.Ordinal);

    for (
      Type? level = be.GetType();
      level != null && level != typeof(object);
      level = level.BaseType
    ) {
      MethodInfo? method = level.GetMethod(
        "DeclareState",
        BindingFlags.Instance
          | BindingFlags.Public
          | BindingFlags.NonPublic
          | BindingFlags.DeclaredOnly,
        null,
        [typeof(ExBlockState)],
        null
      );
      if (method == null || method.IsAbstract)
        continue;

      var isolated = new ExBlockState();
      InvokeNonVirtual(method, be, isolated);

      string[] missing = [.. isolated.Keys.Where(k => !realKeys.Contains(k))];
      if (missing.Length > 0)
        throw new InvalidOperationException(
          $"{level.Name}.DeclareState declares key(s) {string.Join(", ", missing)} that "
            + $"{be.GetType().Name}'s built state does not have - an override between {level.Name} "
            + $"and {be.GetType().Name} skipped its base.DeclareState(state) call."
        );
    }
  }

  // The real, built Persisted state, found by name: each Persisted base declares its own property.
  private static ExBlockState RealStateOf(BlockEntity be) {
    PropertyInfo? prop = be.GetType()
      .GetProperty(
        "Persisted",
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
      );
    if (prop?.GetValue(be) is not ExBlockState state)
      throw new InvalidOperationException(
        $"{be.GetType().Name} has no accessible \"Persisted\" property to check against."
      );
    return state;
  }

  // Calls method on instance without virtual dispatch, via an IL trampoline emitting `call`
  // (not `callvirt`); MethodInfo.Invoke always dispatches to the most-derived override.
  private static void InvokeNonVirtual(
    MethodInfo method,
    object instance,
    ExBlockState state
  ) {
    var trampoline = new DynamicMethod(
      "NonVirtual_" + method.DeclaringType!.Name + "_DeclareState",
      null,
      [typeof(object), typeof(ExBlockState)],
      method.DeclaringType,
      skipVisibility: true
    );
    ILGenerator il = trampoline.GetILGenerator();
    il.Emit(OpCodes.Ldarg_0);
    il.Emit(OpCodes.Castclass, method.DeclaringType);
    il.Emit(OpCodes.Ldarg_1);
    il.Emit(OpCodes.Call, method);
    il.Emit(OpCodes.Ret);
    var call =
      (Action<object, ExBlockState>)
        trampoline.CreateDelegate(typeof(Action<object, ExBlockState>));
    call(instance, state);
  }
}
