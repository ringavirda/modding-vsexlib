using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Bills;
using ExpandedLib.Definitions;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Catalogues;

/// <summary>
/// Reads every domain's <c>config/jobmachines/*.json</c>, one machine a file, and <c>config/jobs/**/*.json</c>, one job
/// a file, into <see cref="JobRegistry"/>, in path order inside a domain. A job that names a code the shipped release
/// withholds is left out without an error. Runs after the craft sequences.
/// </summary>
public static class JobLoader {
  /// <summary>The asset path every domain's machines are read from.</summary>
  public const string MachinePath = "config/jobmachines/";

  /// <summary>The asset path every domain's jobs are read from.</summary>
  public const string JobPath = "config/jobs/";

  internal static readonly string[] MachineKeys =
  [
    "schema",
    "machine",
    "name",
    "action",
    "blocks",
    "department",
    "work",
    "seats",
    "parts",
    "data",
  ];
  internal static readonly string[] SeatKeys =
  [
    "origin",
    "rotation",
    "clamp",
    "boxes",
  ];
  internal static readonly string[] JobKeys =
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
  internal static readonly string[] StackKeys =
  [
    "type",
    "code",
    "quantity",
    "name",
    "allowedVariants",
  ];
  internal static readonly string[] NeedsKeys =
  [
    "tool",
    "tier",
    "torque",
    "temperature",
  ];
  internal static readonly string[] ShowKeys =
  [
    "seat",
    "pose",
    "turned",
    "boxes",
    "help",
    "carrier",
    "clip",
    "stroke",
    "tooling",
    "filling",
  ];
  internal static readonly string[] PoseKeys = ["origin", "rotation", "output"];
  internal static readonly string[] BoxesKeys = ["blank", "output"];
  private static readonly string[] StackTypes =
  [
    "item",
    "block",
    JobStack.Metal,
  ];

  /// <summary>The departments a machine's work may stand under in a bill.</summary>
  internal static readonly string[] Departments =
  [
    .. Enum.GetValues<BillDepartment>()
      .Where(d => d is not (BillDepartment.Stores or BillDepartment.Kept))
      .Select(d => d.ToString().ToLowerInvariant()),
  ];

  private sealed class Fault(string field, string text)
    : Exception($"{field}: {text}");

  /// <summary>Reads both catalogues out of the asset manager and refills the shared registry. The report's errors also
  /// name what a job asks for that no loaded collectible is.</summary>
  public static CatalogueLoadReport Load(ICoreAPI api) {
    List<(string, string)> machines = Read(api, MachinePath);
    List<(string, string)> jobs = Read(api, JobPath);
    var sources = new Dictionary<Job, string>(
      ReferenceEqualityComparer.Instance
    );
    List<string> errors = Load(
      machines,
      jobs,
      out int count,
      JobRegistry.Shared,
      id => api.ModLoader.IsModEnabled(id),
      sources
    );
    if (api.World is { } world)
      foreach ((Job job, string source) in sources)
        errors.AddRange(
          JobAudit
            .Of(job, JobRegistry.Shared, world)
            .Select(e => $"{source}: {e}")
        );
    // Must run after the refill above, which clears the registry.
    JobRegistry.Contributors.Invoke(api, api.Logger);
    return new CatalogueLoadReport(
      "jobs",
      machines.Count + jobs.Count,
      count,
      errors
    );
  }

  /// <summary>Parses already-read files and refills <paramref name="registry"/> with them. Asset-free.</summary>
  /// <param name="machineFiles">The <c>(source, json)</c> pairs of the machine declarations; a source is the asset's
  /// location, whose domain the machine's key must carry.</param>
  /// <param name="jobFiles">The pairs of the job files, likewise.</param>
  /// <param name="accepted">How many jobs the registry accepted.</param>
  /// <param name="registry">The registry; the shared one when null.</param>
  /// <param name="hasMod">Whether a mod id is loaded, for <c>dependsOn</c>; null counts every mod as loaded.</param>
  /// <returns>One message per refused file, naming the file and the field.</returns>
  public static List<string> Load(
    IEnumerable<(string Source, string Json)> machineFiles,
    IEnumerable<(string Source, string Json)> jobFiles,
    out int accepted,
    JobRegistry? registry = null,
    System.Func<string, bool>? hasMod = null
  ) =>
    Load(
      machineFiles,
      jobFiles,
      out accepted,
      registry ?? JobRegistry.Shared,
      hasMod,
      new(ReferenceEqualityComparer.Instance)
    );

  // Fills sources with the file of each accepted job.
  private static List<string> Load(
    IEnumerable<(string Source, string Json)> machineFiles,
    IEnumerable<(string Source, string Json)> jobFiles,
    out int accepted,
    JobRegistry registry,
    System.Func<string, bool>? hasMod,
    Dictionary<Job, string> sources
  ) {
    var errors = new List<string>();
    registry.Clear();
    foreach (
      (string source, JsonObject root) in Roots(machineFiles, hasMod, errors)
    ) {
      if (
        !TryParseMachine(
          root,
          Domain(source),
          out JobMachine? machine,
          out string? error
        )
      )
        errors.Add($"{source}: {error}");
      else if (registry.DefineMachine(machine!) is { } conflict)
        errors.Add($"{source}: {conflict}");
    }
    foreach (
      (string source, JsonObject root) in Roots(jobFiles, hasMod, errors)
    ) {
      if (!TryParseJob(root, Domain(source), out Job? job, out string? error))
        errors.Add($"{source}: {error}");
      else if (!NamesWithheld(job!))
        sources[job!] = source;
    }
    foreach (JobProblem problem in registry.Contribute([.. sources.Keys])) {
      errors.Add($"{sources[problem.Job]}: {problem.Field}: {problem.Text}");
      sources.Remove(problem.Job);
    }
    accepted = sources.Count;
    return errors;
  }

  private static bool NamesWithheld(Job job) =>
    job.Inputs.Concat(job.Outputs)
      .Concat(job.Byproducts)
      .Any(s => !s.IsMetal && ExDefinitions.NamesOnlyWithheld(s.Code))
    || (job.Needs.Tool is { } tool && ExDefinitions.NamesOnlyWithheld(tool));

  // Each domain keeps the place the asset manager gives it; inside a domain the files go by path without the extension,
  // so boss.json stands before boss-eye.json.
  private static List<(string, string)> Read(ICoreAPI api, string path) =>
    [
      .. api
        .Assets.GetMany(path)
        .GroupBy(a => a.Location.Domain)
        .SelectMany(d =>
          d.OrderBy(
            a => a.Location.Path[..a.Location.Path.LastIndexOf('.')],
            StringComparer.Ordinal
          )
        )
        .Select(a => (a.Location.ToString(), a.ToText())),
    ];

  private static string Domain(string source) =>
    source.IndexOf(':') is > 0 and var at ? source[..at] : "";

  private static IEnumerable<(string Source, JsonObject Root)> Roots(
    IEnumerable<(string Source, string Json)> files,
    System.Func<string, bool>? hasMod,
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
      if (token is not JObject) {
        errors.Add(
          $"{source}: holds no JSON object; one file declares one machine or one job"
        );
        continue;
      }
      if (!FileDependency.Met(token, hasMod, out string? depends)) {
        if (depends != null)
          errors.Add($"{source}: {depends}");
        continue;
      }
      var root = new JsonObject(token);
      if (
        !SpecSchema.TryRead(root, Job.CurrentSchema, out _, out string? error)
      ) {
        errors.Add($"{source}: schema: {error}");
        continue;
      }
      yield return (source, root);
    }
  }

  /// <summary>Parses one machine declaration.</summary>
  /// <param name="node">The file's root, its <c>dependsOn</c> already taken off.</param>
  /// <param name="domain">The file's domain, which the machine's key must carry.</param>
  /// <param name="machine">The machine; null on failure.</param>
  /// <param name="error">The field at fault and why; null on success.</param>
  public static bool TryParseMachine(
    JsonObject node,
    string domain,
    out JobMachine? machine,
    out string? error
  ) => Try(() => Machine(Root(node), domain), out machine, out error);

  /// <summary>Parses one job's envelope; its work block is checked later, by its machine's schema.</summary>
  /// <param name="node">The file's root, its <c>dependsOn</c> already taken off.</param>
  /// <param name="domain">The file's domain, which the job's id must carry.</param>
  /// <param name="job">The job; null on failure.</param>
  /// <param name="error">The field at fault and why; null on success.</param>
  public static bool TryParseJob(
    JsonObject node,
    string domain,
    out Job? job,
    out string? error
  ) => Try(() => Envelope(Root(node), domain), out job, out error);

  private static JObject Root(JsonObject node) =>
    node.Token as JObject ?? throw new Fault("root", "is not an object");

  private static bool Try<T>(
    System.Func<T> parse,
    out T? made,
    out string? error
  )
    where T : class {
    try {
      made = parse();
      error = null;
      return true;
    } catch (Fault fault) {
      made = null;
      error = fault.Message;
      return false;
    }
  }

  private static JobMachine Machine(JObject node, string domain) {
    Audit(node, "", MachineKeys);
    string key = Owned(node, "machine", domain);
    string department = Text(node, "", "department") ?? "bench";
    if (!Departments.Contains(department))
      throw new Fault(
        "department",
        $"'{department}' is not one of {string.Join(", ", Departments)}"
      );
    string[] blocks = Texts(node, "", "blocks");
    if (blocks.Length == 0)
      throw new Fault("blocks", "names no block that works the machine's jobs");
    if (Array.FindIndex(blocks, b => !b.Contains(':')) is >= 0 and var bare)
      throw new Fault($"blocks[{bare}]", $"'{blocks[bare]}' names no domain");
    var seats = new Dictionary<string, JobSeat>(StringComparer.Ordinal);
    foreach (JProperty seat in Object(node, "", "seats")?.Properties() ?? []) {
      string at = $"seats.{seat.Name}";
      if (seat.Value is not JObject held)
        throw new Fault(at, "is not an object");
      Audit(held, at, SeatKeys);
      float[]? origin = Triple(held, at, "origin");
      float[]? rotation = Triple(held, at, "rotation");
      if (rotation != null && origin == null)
        throw new Fault($"{at}.origin", "is missing beside a 'rotation'");
      seats[seat.Name] = new JobSeat(
        origin,
        rotation,
        Text(held, at, "clamp"),
        Boxes(held, at, "boxes")
      );
    }
    return new JobMachine(
      key,
      LangKey(node, "name"),
      LangKey(node, "action"),
      blocks,
      Text(node, "", "work") ?? throw new Fault("work", "names no work schema"),
      department,
      seats,
      Texts(node, "", "parts"),
      Object(node, "", "data") is { } data ? new JsonObject(data) : null
    );
  }

  private static Job Envelope(JObject node, string domain) {
    Audit(node, "", JobKeys);
    string id = Owned(node, "id", domain);
    string machine =
      Text(node, "", "machine")
      ?? throw new Fault("machine", "names no machine");
    JobStack[] inputs = Stacks(node, "inputs", exact: false);
    JobStack[] outputs = Stacks(node, "outputs", exact: true);
    if (inputs.Length == 0)
      throw new Fault("inputs", "needs at least one stack");
    if (outputs.Length == 0)
      throw new Fault("outputs", "needs at least one stack");
    return new Job(
      id,
      machine,
      inputs,
      outputs,
      Stacks(node, "byproducts", exact: true),
      Needs(node),
      Show(node),
      Object(node, "", "work") is { } work ? new JsonObject(work) : null,
      Texts(node, "", "aliases"),
      Text(node, "", "name")
    );
  }

  private static JobStack[] Stacks(JObject node, string field, bool exact) {
    var read = new List<JobStack>();
    JArray list = List(node, "", field) ?? [];
    for (int i = 0; i < list.Count; i++) {
      string at = $"{field}[{i}]";
      if (list[i] is not JObject stack)
        throw new Fault(at, "is not an object");
      Audit(stack, at, StackKeys);
      string type = Text(stack, at, "type") ?? "item";
      if (!StackTypes.Contains(type))
        throw new Fault(
          $"{at}.type",
          $"'{type}' is not one of {string.Join(", ", StackTypes)}"
        );
      string code =
        Text(stack, at, "code") ?? throw new Fault($"{at}.code", "is missing");
      bool metal = type == JobStack.Metal;
      if (metal && (code.Contains(':') || code.Contains('*')))
        throw new Fault(
          $"{at}.code",
          $"'{code}' is no metal key, such as castiron"
        );
      if (!metal && !code.Contains(':'))
        throw new Fault($"{at}.code", $"'{code}' names no domain");
      if (exact && code.Contains('*'))
        throw new Fault(
          $"{at}.code",
          $"'{code}' is a wildcard, which only an input may be"
        );
      int quantity = Whole(stack, at, "quantity", metal ? 0 : 1);
      if (quantity < 1)
        throw new Fault(
          $"{at}.quantity",
          metal
            ? "a metal needs its units, at least 1"
            : $"{quantity} is below 1"
        );
      string[] variants = Texts(stack, at, "allowedVariants");
      read.Add(
        new JobStack(
          type,
          code,
          quantity,
          Text(stack, at, "name"),
          variants.Length > 0 ? variants : null
        )
      );
    }
    return [.. read];
  }

  private static JobNeeds Needs(JObject node) {
    if (Object(node, "", "needs") is not { } needs)
      return JobNeeds.None;
    Audit(needs, "needs", NeedsKeys);
    int tier = Whole(needs, "needs", "tier", 0);
    if (tier < 0)
      throw new Fault("needs.tier", $"{tier} is below 0");
    return new JobNeeds(
      Text(needs, "needs", "tool"),
      tier,
      Least(needs, "needs", "torque"),
      Least(needs, "needs", "temperature")
    );
  }

  private static JobShow Show(JObject node) {
    if (Object(node, "", "show") is not { } show)
      return JobShow.None;
    Audit(show, "show", ShowKeys);
    JobPose? pose = null;
    if (Object(show, "show", "pose") is { } held) {
      Audit(held, "show.pose", PoseKeys);
      pose = new JobPose(
        Triple(held, "show.pose", "origin")
          ?? throw new Fault("show.pose.origin", "is missing"),
        Triple(held, "show.pose", "rotation")
          ?? throw new Fault("show.pose.rotation", "is missing"),
        Triple(held, "show.pose", "output")
      );
    }
    JObject? boxes = Object(show, "show", "boxes");
    if (boxes != null)
      Audit(boxes, "show.boxes", BoxesKeys);
    return new JobShow(
      Text(show, "show", "seat"),
      pose,
      Flag(show, "show", "turned"),
      boxes == null ? null : Boxes(boxes, "show.boxes", "blank"),
      boxes == null ? null : Boxes(boxes, "show.boxes", "output"),
      Text(show, "show", "help"),
      Text(show, "show", "carrier"),
      Text(show, "show", "clip"),
      Least(show, "show", "stroke"),
      Text(show, "show", "tooling"),
      Text(show, "show", "filling")
    );
  }

  private static void Audit(JObject node, string at, string[] keys) {
    if (
      node.Properties().FirstOrDefault(p => !keys.Contains(p.Name)) is { } unknown
    )
      throw new Fault(
        Path(at, unknown.Name),
        $"is not a key here ({string.Join(", ", keys)}){NameHints.DidYouMean(unknown.Name, keys)}"
      );
  }

  private static string Path(string at, string field) =>
    at.Length == 0 ? field : $"{at}.{field}";

  private static string Owned(JObject node, string field, string domain) {
    string key = Text(node, "", field) ?? throw new Fault(field, "is missing");
    if (!key.Contains(':'))
      throw new Fault(
        field,
        $"'{key}' names no domain; write '{domain}:{key}'"
      );
    if (key[..key.IndexOf(':')] != domain)
      throw new Fault(
        field,
        $"'{key}' is not of the file's domain, '{domain}'"
      );
    return key;
  }

  private static string LangKey(JObject node, string field) {
    string key =
      Text(node, "", field) ?? throw new Fault(field, "names no lang key");
    return key.Contains(':')
      ? key
      : throw new Fault(field, $"'{key}' names no domain");
  }

  private static string? Text(JObject node, string at, string field) =>
    node[field] switch {
      null => null,
      JValue { Type: JTokenType.String } text
        when !string.IsNullOrWhiteSpace((string?)text) => (string?)text,
      _ => throw new Fault(Path(at, field), "is not a text"),
    };

  private static string[] Texts(JObject node, string at, string field) {
    JArray list = List(node, at, field) ?? [];
    for (int i = 0; i < list.Count; i++)
      if (
        list[i].Type != JTokenType.String
        || string.IsNullOrWhiteSpace((string?)list[i])
      )
        throw new Fault($"{Path(at, field)}[{i}]", "is not a text");
    return [.. list.Select(t => (string)t!)];
  }

  private static int Whole(
    JObject node,
    string at,
    string field,
    int missing
  ) =>
    node[field] switch {
      null => missing,
      { Type: JTokenType.Integer } number => (int)number,
      _ => throw new Fault(Path(at, field), "is not a whole number"),
    };

  private static float Least(JObject node, string at, string field) {
    if (node[field] is not { } token)
      return 0f;
    if (!Number(token))
      throw new Fault(Path(at, field), "is not a number");
    return (float)token is >= 0f and var value
      ? value
      : throw new Fault(Path(at, field), $"{(float)token} is below 0");
  }

  private static bool Flag(JObject node, string at, string field) =>
    node[field] switch {
      null => false,
      { Type: JTokenType.Boolean } flag => (bool)flag,
      _ => throw new Fault(Path(at, field), "is not true or false"),
    };

  private static JObject? Object(JObject node, string at, string field) =>
    node[field] is not { } token
      ? null
      : token as JObject
        ?? throw new Fault(Path(at, field), "is not an object");

  private static JArray? List(JObject node, string at, string field) =>
    node[field] is not { } token
      ? null
      : token as JArray ?? throw new Fault(Path(at, field), "is not a list");

  private static bool Number(JToken token) =>
    token.Type is JTokenType.Integer or JTokenType.Float;

  private static float[]? Triple(JObject node, string at, string field) =>
    List(node, at, field) is not { } list ? null
    : list.Count == 3 && list.All(Number) ? [.. list.Select(n => (float)n)]
    : throw new Fault(Path(at, field), "is not three numbers");

  private static float[][]? Boxes(JObject node, string at, string field) {
    if (List(node, at, field) is not { } list)
      return null;
    for (int i = 0; i < list.Count; i++)
      if (list[i] is not JArray { Count: 6 } box || !box.All(Number))
        throw new Fault(
          $"{Path(at, field)}[{i}]",
          "is not six numbers: min x, y, z, then max x, y, z"
        );
    return [.. list.Select(b => b.Select(n => (float)n).ToArray())];
  }
}
