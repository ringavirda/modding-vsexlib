using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace ExpandedLib.Config;

/// <summary>The record a config section keeps under <see cref="Key"/>: for each value, the default it
/// was written with. A value still equal to its record is untouched.</summary>
internal static class ExConfigDefaults {
  public const string Key = "$defaults";

  /// <summary>A serializer under which a stored list replaces a property's initialised one instead
  /// of being appended to it.</summary>
  public static JsonSerializer Serializer() =>
    JsonSerializer.CreateDefault(
      new JsonSerializerSettings { ContractResolver = _listsReplaced }
    );

  private static readonly ListsReplaced _listsReplaced = new();

  private sealed class ListsReplaced : DefaultContractResolver {
    protected override JsonProperty CreateProperty(
      MemberInfo member,
      MemberSerialization memberSerialization
    ) {
      var property = base.CreateProperty(member, memberSerialization);
      if (typeof(IList).IsAssignableFrom(property.PropertyType))
        property.ObjectCreationHandling = ObjectCreationHandling.Replace;
      return property;
    }
  }

  /// <summary>Gives every untouched value of <paramref name="stored"/> its value in
  /// <paramref name="coded"/>, or removes it where <paramref name="coded"/> has none, and drops it
  /// from <paramref name="record"/>.</summary>
  public static void Follow(JObject stored, JObject record, JObject? coded) {
    foreach (var property in stored.Properties().ToList()) {
      if (record[property.Name] is not { } kept)
        continue;
      var now = coded?[property.Name];
      if (property.Value is JObject child && kept is JObject keptChild)
        Follow(child, keptChild, now as JObject);
      else if (Same(property.Value, kept)) {
        record.Remove(property.Name);
        if (now != null)
          property.Value = now.DeepClone();
        else
          property.Remove();
      }
    }
  }

  /// <summary>The record to write beside <paramref name="current"/>: the coded default of each value;
  /// for a value <paramref name="coded"/> lacks, its entry in <paramref name="record"/>, else the
  /// value itself unless <paramref name="stored"/> already held one with no record.</summary>
  public static JObject Record(
    JObject current,
    JObject? record,
    JObject? coded,
    JObject? stored
  ) {
    var result = new JObject();
    foreach (var property in current.Properties()) {
      string name = property.Name;
      if (property.Value is JObject child)
        result[name] = Record(
          child,
          record?[name] as JObject,
          coded?[name] as JObject,
          stored?[name] as JObject
        );
      else if ((coded?[name] ?? record?[name]) is { } known)
        result[name] = known.DeepClone();
      else if (stored?[name] == null)
        result[name] = property.Value.DeepClone();
    }
    return result;
  }

  private static bool Same(JToken a, JToken b) =>
    IsNumber(a) && IsNumber(b)
      ? a.Value<double>() == b.Value<double>()
      : JToken.DeepEquals(a, b);

  private static bool IsNumber(JToken token) =>
    token.Type is JTokenType.Integer or JTokenType.Float;
}
