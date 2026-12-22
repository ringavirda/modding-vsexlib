using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Catalogues;

/// <summary>
/// Reads every domain's <c>config/jobmachines/*.json</c> and <c>config/jobs/**/*.json</c> into
/// <see cref="JobRegistry"/>. A job file holds one job, or <c>{ "schema": 1, "jobs": [...] }</c> for several; inside a
/// domain the files load in path order. Runs after the craft sequences, which the hand-step schema files its jobs among.
/// </summary>
public static class JobLoader {
  /// <summary>The asset path every domain's machines are read from.</summary>
  public const string MachinePath = "config/jobmachines/";

  /// <summary>The asset path every domain's jobs are read from.</summary>
  public const string JobPath = "config/jobs/";

  private static readonly HashSet<string> MachineKeys = ["schema", "machine", "blocks", "work", "seats"];
  private static readonly HashSet<string> JobKeys =
  [
    "schema",
    "id",
    "name",
    "aliases",
    "machine",
    "inputs",
    "outputs",
    "byproducts",
    "needs",
    "show",
    "work",
  ];
  private static readonly HashSet<string> StackKeys = ["type", "code", "quantity", "name", "allowedVariants"];
  private static readonly HashSet<string> NeedsKeys = ["tool", "tier", "torque", "temperature"];
  private static readonly HashSet<string> ShowKeys = ["seat", "pose", "turned", "boxes", "help"];
  private static readonly HashSet<string> PoseKeys = ["origin", "rotation", "output"];
  private static readonly HashSet<string> BoxesKeys = ["blank", "output"];

  /// <summary>Reads both catalogues out of the asset manager and refills the shared registry.</summary>
  public static CatalogueLoadReport Load(ICoreAPI api) {
    List<(string, string)> machines = Read(api, MachinePath);
    List<(string, string)> jobs = Read(api, JobPath);
    List<string> errors = Load(machines, jobs, out int count, JobRegistry.Shared);
    // Must run after the refill above, which clears the registry.
    JobRegistry.Contributors.Invoke(api, api.Logger);
    return new CatalogueLoadReport("jobs", machines.Count + jobs.Count, count, errors);
  }

  /// <summary>Parses already-read files and refills <paramref name="registry"/> with them. Asset-free.</summary>
  /// <param name="machineFiles">The <c>(source, json)</c> pairs of the machine declarations.</param>
  /// <param name="jobFiles">The pairs of the job files.</param>
  /// <param name="accepted">How many jobs the registry accepted.</param>
  /// <param name="registry">The registry; the shared one when null.</param>
  /// <returns>One message per refused file, machine or job.</returns>
  public static List<string> Load(
    IEnumerable<(string Source, string Json)> machineFiles,
    IEnumerable<(string Source, string Json)> jobFiles,
    out int accepted,
    JobRegistry? registry = null
  ) {
    registry ??= JobRegistry.Shared;
    var errors = new List<string>();
    registry.Clear();
    foreach ((string source, JsonObject root) in Roots(machineFiles, errors)) {
      if (!TryParseMachine(root, out JobMachine? machine, out string? error)) {
        errors.Add($"{source}: {error}");
        continue;
      }
      if (registry.DefineMachine(machine!) is { } conflict)
        errors.Add($"{source}: {conflict}");
    }
    var jobs = new List<(string Source, Job Job)>();
    foreach ((string source, JsonObject root) in Roots(jobFiles, errors))
      foreach (JsonObject node in root["jobs"].Exists ? root["jobs"].AsArray() ?? [] : [root]) {
        if (!TryParseJob(node, root, out Job? job, out string? error))
          errors.Add($"{source}: {error}");
        else
          jobs.Add((source, job!));
      }
    int before = registry.Jobs.Count;
    errors.AddRange(registry.Contribute(jobs.Select(j => j.Job)));
    accepted = registry.Jobs.Count - before;
    return errors;
  }

  // Each domain keeps the place the asset manager gives it; inside a domain the files go by path, so a mod orders its
  // jobs by their file names.
  private static List<(string, string)> Read(ICoreAPI api, string path) =>
    [
      .. api
        .Assets.GetMany(path)
        .GroupBy(a => a.Location.Domain)
        .SelectMany(d => d.OrderBy(a => a.Location.Path, StringComparer.Ordinal))
        .Select(a => (a.Location.ToString(), a.ToText())),
    ];

  private static IEnumerable<(string Source, JsonObject Root)> Roots(
    IEnumerable<(string Source, string Json)> files,
    List<string> errors
  ) {
    foreach ((string source, string json) in files) {
      JToken token;
      try {
        token = JToken.Parse(json);
      } catch (Exception e) {
        errors.Add($"{source}: not readable as JSON - {e.Message}");
        continue;
      }
      var root = new JsonObject(token);
      if (!SpecSchema.TryRead(root, Job.CurrentSchema, out _, out string? error)) {
        errors.Add($"{source}: {error}");
        continue;
      }
      yield return (source, root);
    }
  }

  /// <summary>Parses one machine declaration.</summary>
  public static bool TryParseMachine(JsonObject node, out JobMachine? machine, out string? error) {
    machine = null;
    if (Unknown(node, MachineKeys, "machine", out error))
      return false;
    string key = node["machine"].AsString("");
    if (string.IsNullOrWhiteSpace(key)) {
      error = "a machine declaration names no 'machine'";
      return false;
    }
    string[] blocks = Strings(node["blocks"]);
    if (blocks.Length == 0) {
      error = $"{key}: names no 'blocks' that work it";
      return false;
    }
    string work = node["work"].AsString("");
    if (string.IsNullOrWhiteSpace(work)) {
      error = $"{key}: names no 'work' schema";
      return false;
    }
    machine = new JobMachine(key, blocks, work, Strings(node["seats"]));
    return true;
  }

  /// <summary>Parses one job's envelope; its work block is checked later, by its machine's schema.</summary>
  /// <param name="node">The job.</param>
  /// <param name="file">The file it is in, whose <c>machine</c> a job that names none takes.</param>
  /// <param name="job">The job; null on failure.</param>
  /// <param name="error">Why it is refused; null on success.</param>
  public static bool TryParseJob(JsonObject node, JsonObject? file, out Job? job, out string? error) {
    job = null;
    if (Unknown(node, JobKeys, "job", out error))
      return false;
    string id = node["id"].AsString("");
    if (string.IsNullOrWhiteSpace(id) || !id.Contains(':')) {
      error = "a job names no domain-qualified 'id'";
      return false;
    }
    string machine = node["machine"].AsString(file?["machine"].AsString("") ?? "");
    if (string.IsNullOrWhiteSpace(machine)) {
      error = $"{id}: names no 'machine'";
      return false;
    }
    if (!Stacks(node["inputs"], id, "inputs", false, out JobStack[] inputs, out error))
      return false;
    if (!Stacks(node["outputs"], id, "outputs", true, out JobStack[] outputs, out error))
      return false;
    if (inputs.Length == 0 || outputs.Length == 0) {
      error = $"{id}: needs at least one of 'inputs' and of 'outputs'";
      return false;
    }
    if (!Stacks(node["byproducts"], id, "byproducts", true, out JobStack[] byproducts, out error))
      return false;
    if (!TryNeeds(node["needs"], id, out JobNeeds needs, out error))
      return false;
    if (!TryShow(node["show"], id, out JobShow show, out error))
      return false;
    JsonObject? work = node["work"].Exists ? node["work"] : null;
    if (work != null && work.Token is not JObject) {
      error = $"{id}: 'work' is not an object";
      return false;
    }
    job = new Job(
      id,
      machine,
      inputs,
      outputs,
      byproducts,
      needs,
      show,
      work,
      Strings(node["aliases"]),
      Blank(node["name"].AsString(""))
    );
    return true;
  }

  private static bool Stacks(
    JsonObject node,
    string id,
    string field,
    bool exact,
    out JobStack[] stacks,
    out string? error
  ) {
    stacks = [];
    error = null;
    if (!node.Exists)
      return true;
    if (!node.IsArray()) {
      error = $"{id}: '{field}' is not a list";
      return false;
    }
    var read = new List<JobStack>();
    foreach (JsonObject stack in node.AsArray()) {
      if (Unknown(stack, StackKeys, $"{id} {field}", out error))
        return false;
      string type = stack["type"].AsString("item");
      string code = stack["code"].AsString("");
      int quantity = stack["quantity"].AsInt(1);
      if (type is not ("item" or "block") || string.IsNullOrWhiteSpace(code) || quantity < 1) {
        error = $"{id}: a stack of '{field}' needs type item or block, a code and a quantity of at least 1";
        return false;
      }
      if (exact && code.Contains('*')) {
        error = $"{id}: '{code}' in '{field}' is a wildcard, which only an input may be";
        return false;
      }
      string[] variants = Strings(stack["allowedVariants"]);
      read.Add(
        new JobStack(type, code, quantity, Blank(stack["name"].AsString("")), variants.Length > 0 ? variants : null)
      );
    }
    stacks = [.. read];
    return true;
  }

  private static bool TryNeeds(JsonObject node, string id, out JobNeeds needs, out string? error) {
    needs = JobNeeds.None;
    if (!node.Exists) {
      error = null;
      return true;
    }
    if (Unknown(node, NeedsKeys, $"{id} needs", out error))
      return false;
    needs = new JobNeeds(
      Blank(node["tool"].AsString("")),
      node["tier"].AsInt(0),
      node["torque"].AsFloat(0f),
      node["temperature"].AsFloat(0f)
    );
    if (needs.Tier < 0 || needs.Torque < 0f || needs.Temperature < 0f) {
      error = $"{id}: 'needs' holds a value below 0";
      return false;
    }
    return true;
  }

  private static bool TryShow(JsonObject node, string id, out JobShow show, out string? error) {
    show = JobShow.None;
    if (!node.Exists) {
      error = null;
      return true;
    }
    if (Unknown(node, ShowKeys, $"{id} show", out error))
      return false;
    JobPose? pose = null;
    JsonObject poseNode = node["pose"];
    if (poseNode.Exists) {
      if (Unknown(poseNode, PoseKeys, $"{id} pose", out error))
        return false;
      float[]? origin = Triple(poseNode["origin"]);
      float[]? rotation = Triple(poseNode["rotation"]);
      float[]? output = Triple(poseNode["output"]);
      if (origin == null || rotation == null || (poseNode["output"].Exists && output == null)) {
        error = $"{id}: a pose needs an 'origin' and a 'rotation' of three numbers each, and an 'output' of three if any";
        return false;
      }
      pose = new JobPose(origin, rotation, output);
    }
    float[][]? blank = null;
    float[][]? output2 = null;
    JsonObject boxes = node["boxes"];
    if (boxes.Exists) {
      if (Unknown(boxes, BoxesKeys, $"{id} boxes", out error))
        return false;
      if (!Boxes(boxes["blank"], out blank) || !Boxes(boxes["output"], out output2)) {
        error = $"{id}: a box is six numbers: min x, y, z, then max x, y, z";
        return false;
      }
    }
    show = new JobShow(
      Blank(node["seat"].AsString("")),
      pose,
      node["turned"].AsBool(false),
      blank,
      output2,
      Blank(node["help"].AsString(""))
    );
    return true;
  }

  private static bool Boxes(JsonObject node, out float[][]? boxes) {
    boxes = null;
    if (!node.Exists)
      return true;
    if (node.AsArray() is not { } list)
      return false;
    var read = new List<float[]>();
    foreach (JsonObject box in list) {
      if (box.AsArray() is not { Length: 6 } v || v.Any(n => n.Token?.Type is not (JTokenType.Integer or JTokenType.Float)))
        return false;
      read.Add([.. v.Select(n => n.AsFloat())]);
    }
    boxes = [.. read];
    return true;
  }

  private static float[]? Triple(JsonObject node) =>
    node.AsArray() is { Length: 3 } v && v.All(n => n.Token?.Type is JTokenType.Integer or JTokenType.Float)
      ? [.. v.Select(n => n.AsFloat())]
      : null;

  private static string[] Strings(JsonObject node) =>
    node.AsArray()?.Select(n => n.AsString("")).Where(s => !string.IsNullOrWhiteSpace(s)).ToArray() ?? [];

  private static bool Unknown(JsonObject node, HashSet<string> keys, string what, out string? error) {
    IReadOnlyList<string> unknown = JsonKeyAudit.UnknownKeys(node, keys);
    error = unknown.Count > 0 ? $"{what}: unknown key(s) {string.Join(", ", unknown)}" : null;
    return error != null;
  }

  private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
