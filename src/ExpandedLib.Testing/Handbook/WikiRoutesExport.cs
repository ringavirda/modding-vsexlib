#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Bills;
using ExpandedLib.Blocks;
using ExpandedLib.Catalogues;
using ExpandedLib.Machines;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Testing;

/// <summary>
/// The wiki's <c>routes.json</c>: a step for each edge <see cref="Bill.Edges"/> reads that makes or takes a code of
/// one domain, the ways <see cref="Bill.Routes"/> ranks behind another included.
/// </summary>
public static class WikiRoutesExport
{
  private const string AnvilBlock = "game:anvil-*";

  /// <summary>True when <c>EXLIB_EXPORT_WIKI_ROUTES=1</c>.</summary>
  public static bool ExportRequested =>
    Environment.GetEnvironmentVariable("EXLIB_EXPORT_WIKI_ROUTES") == "1";

  /// <summary>The steps of every way <paramref name="domain"/>'s codes are made or used in, and the smithing
  /// recipes of the game codes they take.</summary>
  /// <param name="world">A world with its recipes loaded and the bill sources of the mod registered.</param>
  /// <param name="domain">The asset domain.</param>
  /// <param name="skip">True for a code that is left out as a made code; null skips none.</param>
  /// <param name="heatOf">The degrees Celsius a step needs, or null for none.</param>
  /// <param name="nameOf">The English lang name of a full code, or null for none; null exports no names.</param>
  /// <returns>An object of <c>domain</c>, <c>steps</c> and <c>names</c>. A step has <c>id</c>, <c>makes</c>,
  /// <c>takes</c> (<c>kept</c> for an input given back, <c>unit</c> <c>u</c> for molten metal, <c>l</c> for a
  /// liquid), <c>byproducts</c>, <c>station</c> (a block code; absent for the hand and clay forming),
  /// <c>mode</c>, <c>work</c> and <c>heat</c>. Codes that differ only by facing are one. An edge that takes
  /// nothing is left out, and so is a declared product of a code another edge works.</returns>
  public static JObject Build(
    IWorldAccessor world,
    string domain,
    System.Func<string, bool>? skip = null,
    System.Func<BillEdge, int?>? heatOf = null,
    System.Func<string, string?>? nameOf = null
  )
  {
    skip ??= _ => false;
    string prefix = domain + ":";
    bool Own(string code) =>
      code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    string Plain(string code) => Held(world, code);
    string Placed(string code) => Faced(world, code);

    BillEdge[] all = [.. Bill.Edges(world)];
    HashSet<string> worked =
    [
      .. all.Where(e => e.Department != BillDepartment.Stores)
        .Select(e => Plain(e.Output)),
    ];
    var steps = new List<JObject>();
    var seen = new HashSet<string>(StringComparer.Ordinal);
    var forged = new HashSet<string>(StringComparer.Ordinal);
    var queue = new Queue<BillEdge>(
      all.Where(e =>
      {
        string made = Plain(e.Output);
        return !skip(made)
          && !(e.Department == BillDepartment.Stores && worked.Contains(made))
          && (Own(made) || e.Inputs.Any(i => Own(Plain(i.Code))));
      })
    );
    while (queue.Count > 0)
    {
      JObject? step = Step(world, queue.Dequeue(), Plain, Placed, heatOf);
      if (step == null || !seen.Add(Key(step)))
        continue;
      steps.Add(step);
      foreach (JToken take in (JArray)step["takes"]!)
      {
        string taken = (string)take["code"]!;
        if (
          taken.StartsWith("game:", StringComparison.Ordinal)
          && !taken.Contains('*')
          && forged.Add(taken)
        )
          foreach (BillEdge forging in Bill.Forgings(world, taken))
            queue.Enqueue(forging);
      }
    }

    steps = [.. Ided(steps)];
    var names = new JObject();
    if (nameOf != null)
      foreach (
        string code in steps
          .SelectMany(Codes)
          .Distinct(StringComparer.Ordinal)
          .Where(c => !c.Contains('*'))
          .OrderBy(c => c, StringComparer.Ordinal)
      )
        if (nameOf(code) is { } name)
          names[code] = name;
    return new JObject
    {
      ["domain"] = domain,
      ["steps"] = new JArray(steps),
      ["names"] = names,
    };
  }

  /// <summary>The file the wiki reads for <paramref name="modId"/>: <paramref name="file"/> in
  /// <c>wiki/_generated</c> under the mod's docs folder.</summary>
  /// <param name="modId">The mod id.</param>
  /// <param name="file">A file name such as <c>routes.json</c>.</param>
  public static string PathOf(string modId, string file) =>
    System.IO.Path.Combine(RepoPaths.Docs(modId), "wiki", "_generated", file);

  /// <summary>Writes <paramref name="built"/> to <paramref name="path"/> when <see cref="ExportRequested"/>,
  /// else compares it with the file.</summary>
  /// <returns>Null when the file was written or matches; otherwise the problem.</returns>
  public static string? Check(string path, JObject built)
  {
    string text = Render(built);
    if (ExportRequested)
    {
      Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
      File.WriteAllText(path, text);
      return null;
    }
    if (!File.Exists(path))
      return $"{path} is missing; run with EXLIB_EXPORT_WIKI_ROUTES=1 to write it.";
    return File.ReadAllText(path).ReplaceLineEndings("\n") == text
      ? null
      : $"{path} differs from what the export writes; run with EXLIB_EXPORT_WIKI_ROUTES=1 to write it.";
  }

  private static string Render(JObject built) =>
    built.ToString(Formatting.Indented) + "\n";

  private static IEnumerable<string> Codes(JObject step) =>
    new[] { (string)step["makes"]!["code"]! }
      .Concat(((JArray)step["takes"]!).Select(t => (string)t["code"]!))
      .Concat(
        ((JArray?)step["byproducts"] ?? []).Select(b => (string)b["code"]!)
      )
      .Concat(step["station"] is { } s ? [(string)s!] : Array.Empty<string>())
      .Concat(
        ((JArray?)step["work"] ?? [])
          .Select(w => (string?)w["tool"]!)
          .Where(t => t != null)
          .Select(t => t!)
      );

  private static string Key(JObject step) =>
    string.Join(
      "|",
      (string)step["makes"]!["code"]!,
      (string?)step["station"] ?? "",
      string.Join(
        ",",
        ((JArray)step["takes"]!).Select(t =>
          (string)t["code"]! + ((bool?)t["kept"] == true ? "!" : "")
        )
      ),
      step["work"]?.ToString(Formatting.None) ?? ""
    );

  private static IEnumerable<JObject> Ided(List<JObject> steps)
  {
    var used = new Dictionary<string, int>(StringComparer.Ordinal);
    foreach (
      JObject step in steps.OrderBy(
        s => (string)s["makes"]!["code"]!,
        StringComparer.Ordinal
      )
    )
    {
      string baseId = Slug((string)step["makes"]!["code"]!);
      if ((string?)step["station"] is { } station)
        baseId += "@" + Slug(station);
      int n = used.GetValueOrDefault(baseId) + 1;
      used[baseId] = n;
      var ided = new JObject { ["id"] = n == 1 ? baseId : $"{baseId}-{n}" };
      foreach (JProperty p in step.Properties())
        ided[p.Name] = p.Value;
      yield return ided;
    }
  }

  private static string Slug(string code) =>
    new AssetLocation(code).Path.Replace('*', 'x').Replace('/', '-');

  private static JObject? Step(
    IWorldAccessor world,
    BillEdge edge,
    System.Func<string, string> plain,
    System.Func<string, string> placed,
    System.Func<BillEdge, int?>? heatOf
  )
  {
    string liquid =
      edge.Grid != null
        ? CraftBills.Liquid(edge.Grid)?.Content.ToString() ?? ""
        : "";
    var takes = new JArray();
    foreach (BillInput input in edge.Inputs)
    {
      if (input.Quantity <= 0)
        continue;
      var take = new JObject
      {
        ["code"] = plain(input.Code),
        ["count"] = Number(input.Quantity),
      };
      if (BillSources.MeltOf(input.Code) != null)
        take["unit"] = "u";
      else if (input.Code == liquid)
        take["unit"] = "l";
      if (input.Use == BillUse.Kept)
        take["kept"] = true;
      takes.Add(take);
    }
    if (takes.Count == 0)
      return null;

    var step = new JObject
    {
      ["makes"] = new JObject
      {
        ["code"] = plain(edge.Output),
        ["count"] = Math.Max(1, edge.Yield),
      },
      ["takes"] = takes,
    };
    if (edge.Byproducts.Count > 0)
      step["byproducts"] = new JArray(
        edge.Byproducts.Where(b => b.Quantity > 0)
          .Select(b => new JObject
          {
            ["code"] = plain(b.Code),
            ["count"] = Number(b.Quantity),
          })
      );
    if (StationOf(edge.Station, placed) is { } station)
      step["station"] = station;
    step["mode"] = Machine(edge.Department) ? "machine" : "hand";

    var work = new JArray();
    foreach (CraftStep s in edge.Sequence?.Steps ?? [])
    {
      var w = new JObject();
      if (!string.IsNullOrEmpty(s.Tool))
        w["tool"] = s.Tool;
      if (s.Hits > 0)
        w["hits"] = s.Hits;
      else if (s.Seconds > 0)
        w["seconds"] = Math.Round(s.Seconds, 2);
      if (w.Count > 0)
        work.Add(w);
    }
    if (work.Count == 0 && edge.Seconds > 0)
      work.Add(new JObject { ["seconds"] = Math.Round(edge.Seconds, 2) });
    if (work.Count > 0)
      step["work"] = work;
    if (heatOf?.Invoke(edge) is { } heat)
      step["heat"] = heat;
    return step;
  }

  private static string? StationOf(
    string station,
    System.Func<string, string> plain
  )
  {
    string block = BillSources.BlockOf(station);
    if (block == GridBillSource.AnvilStation)
      return AnvilBlock;
    return block.Contains(':') ? plain(block) : null;
  }

  private static bool Machine(BillDepartment department) =>
    department
      is BillDepartment.MachineShop
        or BillDepartment.Mill
        or BillDepartment.Bloomery
        or BillDepartment.Puddling
        or BillDepartment.Cupola
        or BillDepartment.BlastFurnace;

  private static JToken Number(double value) =>
    value == Math.Floor(value)
      ? new JValue((long)value)
      : new JValue(Math.Round(value, 3));

  /// <summary>The code the player holds for <paramref name="code"/>. A block turned to a compass side is its north
  /// variant; any other block is what it drops when broken, or itself when it drops nothing; any other code is
  /// returned as it is.</summary>
  /// <param name="world">A world with its blocks loaded.</param>
  /// <param name="code">A full code, or a pattern, which is returned as it is.</param>
  public static string Held(IWorldAccessor world, string code)
  {
    if (
      code.Contains('*')
      || code.Contains('{')
      || world.GetBlock(new AssetLocation(code)) is not { Id: not 0 } block
    )
      return code;
    string? turn = block.Variant?["side"] ?? block.Variant?["orientation"];
    if (turn is "n" or "e" or "s" or "w")
      return Faced(world, code);
    return block
        .Drops?.FirstOrDefault(d => d.ResolvedItemstack != null)
        ?.ResolvedItemstack?.Collectible?.Code?.ToString()
      ?? code;
  }

  private static string Faced(IWorldAccessor world, string code) =>
    !code.Contains('*')
    && !code.Contains('{')
    && world.GetBlock(new AssetLocation(code)) is { } block
    && block.Id != 0
    && ConstructionSides.North(block)?.ToString() is { } north
      ? north
      : code;
}
#endif
