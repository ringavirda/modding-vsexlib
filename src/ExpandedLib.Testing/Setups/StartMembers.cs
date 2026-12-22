#if GAME_GE_1_22
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExpandedLib.Scenarios;
using ExpandedLib.Testing;
using Vintagestory.API.Common;

namespace ExpandedLib.Testing;

/// <summary>Whether the member paths and methods a setup names exist, read off the declared types: a
/// value typed as a base class or interface answers for every loaded type under it.</summary>
internal static class StartMembers
{
  private static readonly ConcurrentDictionary<Type, Type[]> Under = new();

  private static readonly ConcurrentDictionary<string, bool> Any = new();

  private static readonly Lazy<Type[]> Types = new(() =>
    [
      .. AppDomain
        .CurrentDomain.GetAssemblies()
        .Where(a => !a.IsDynamic)
        .SelectMany(Loadable)
        .Where(t => !t.ContainsGenericParameters),
    ]
  );

  private static readonly Lazy<Type[]> Entities = new(() =>
    [
      .. Types.Value.Where(t =>
        typeof(BlockEntity).IsAssignableFrom(t)
        || typeof(BlockEntityBehavior).IsAssignableFrom(t)
      ),
    ]
  );

  private static IEnumerable<Type> Loadable(Assembly assembly)
  {
    try
    {
      return assembly.GetTypes();
    }
    catch (ReflectionTypeLoadException e)
    {
      return e.Types.OfType<Type>();
    }
  }

  /// <summary>Whether <paramref name="path"/> can be read from <paramref name="be"/>, its first segment a
  /// behaviour of the entity or a member.</summary>
  public static bool Reach(BlockEntity be, string[] path)
  {
    if (
      path.Length > 1
      && be.Behaviors?.FirstOrDefault(b => b.GetType().Name == path[0])
        is { } behaviour
    )
      return Walk(behaviour.GetType(), path[1..]);
    return Walk(be.GetType(), path);
  }

  /// <summary>Whether some loaded block entity or behaviour can read <paramref name="path"/>.</summary>
  public static bool ReachAny(string[] path) =>
    Any.GetOrAdd(
      string.Join('.', path),
      _ =>
        Entities.Value.Any(t =>
          Walk(t, path)
          || (path.Length > 1 && t.Name == path[0] && Walk(t, path[1..]))
        )
    );

  /// <summary>Whether <paramref name="type"/> has a public method <paramref name="name"/> taking
  /// <paramref name="args"/> arguments.</summary>
  public static bool Calls(Type type, string name, int args) =>
    type.GetMethods(BindingFlags.Instance | BindingFlags.Public)
      .Any(m => m.Name == name && m.GetParameters().Length == args);

  /// <summary><see cref="Calls"/> of some loaded block entity or behaviour, one named
  /// <paramref name="type"/> when it is not null.</summary>
  public static bool CallsAny(string? type, string name, int args) =>
    Any.GetOrAdd(
      $"{type}.{name}({args})",
      _ =>
        Entities.Value.Any(t =>
          (type == null || t.Name == type) && Calls(t, name, args)
        )
    );

  /// <summary>The whole-number constants <paramref name="type"/> and its bases name as packet ids.</summary>
  public static IReadOnlySet<int> Packets(Type type)
  {
    var ids = new HashSet<int>();
    for (Type? t = type; t != null; t = t.BaseType)
      foreach (
        FieldInfo field in t.GetFields(
          BindingFlags.Static
            | BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.DeclaredOnly
        )
      )
        if (
          field.IsLiteral
          && field.FieldType == typeof(int)
          && field.Name.Contains("Packet", StringComparison.Ordinal)
        )
          ids.Add((int)field.GetRawConstantValue()!);
    return ids;
  }

  private static bool Walk(Type type, string[] path)
  {
    if (
      path.Length == 0
      || type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true
    )
      return true;
    return Of(type)
      .Any(t =>
        SetupMembers.Declared(t, path[0]) is { } next && Walk(next, path[1..])
      );
  }

  private static Type[] Of(Type type) =>
    Under.GetOrAdd(
      type,
      t =>
        t.IsSealed || t.IsValueType
          ? [t]
          : [t, .. Types.Value.Where(u => u != t && t.IsAssignableFrom(u))]
    );
}
#endif
