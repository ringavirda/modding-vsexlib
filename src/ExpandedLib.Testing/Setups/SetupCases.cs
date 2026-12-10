#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Scenarios;
using Vintagestory.API.Config;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace ExpandedLib.Testing;

/// <summary>
/// One harness case of a setup file, as an xunit row: the main case, a variant, or either in one
/// tick order. <see cref="SetupCases.Run"/> runs it.
/// </summary>
public sealed class SetupCaseRow : IXunitSerializable
{
  /// <summary>Reads a row back from xunit's discovery cache; use <see cref="SetupCases.In"/>.</summary>
  public SetupCaseRow() { }

  internal SetupCaseRow(
    string file,
    string setup,
    string? variant,
    string? order,
    string? skip
  )
  {
    File = file;
    Setup = setup;
    Variant = variant;
    Order = order;
    Skip = skip;
  }

  /// <summary>The path of the setup file.</summary>
  public string File { get; private set; } = "";

  /// <summary>The file's <c>setup</c> id.</summary>
  public string Setup { get; private set; } = "";

  /// <summary>The variant the row runs, or null for the main case.</summary>
  public string? Variant { get; private set; }

  /// <summary>The tick order the row runs, its ids and <c>network</c> joined by commas, or null
  /// for the build's order.</summary>
  public string? Order { get; private set; }

  /// <summary>Why the row is skipped, or null when it runs.</summary>
  public string? Skip { get; private set; }

  /// <summary>The case's name: <c>&lt;setup&gt;</c>, then <c>/&lt;variant&gt;</c> and
  /// <c>@&lt;order&gt;</c> when it has them.</summary>
  public override string ToString() =>
    Setup
    + (Variant == null ? "" : "/" + Variant)
    + (Order == null ? "" : "@" + Order);

  /// <inheritdoc/>
  public void Serialize(IXunitSerializationInfo info)
  {
    info.AddValue("file", File);
    info.AddValue("setup", Setup);
    info.AddValue("variant", Variant);
    info.AddValue("order", Order);
    info.AddValue("skip", Skip);
  }

  /// <inheritdoc/>
  public void Deserialize(IXunitSerializationInfo info)
  {
    File = info.GetValue<string>("file");
    Setup = info.GetValue<string>("setup");
    Variant = info.GetValue<string?>("variant");
    Order = info.GetValue<string?>("order");
    Skip = info.GetValue<string?>("skip");
  }
}

/// <summary>What <see cref="SetupCases.Run"/> loads a case with and where it writes its recording.</summary>
public sealed class SetupRunOptions
{
  /// <summary>The folder of the mod with the given id, holding its <c>modinfo.json</c> or a
  /// <c>src</c> folder that does.</summary>
  public required Func<string, string> ModFolder { get; init; }

  /// <summary>The <c>Recordings</c> folder; a recording goes under the game series that ran it,
  /// <c>Recordings/1.22/&lt;setup&gt;.json</c>.</summary>
  public required string Recordings { get; init; }

  /// <summary>The exlib version a recording names when no loaded mod's <c>modinfo.json</c> requires one.</summary>
  public required string ExlibVersion { get; init; }

  /// <summary>Runs after the mods load and before the file's <c>config</c> applies, as
  /// <see cref="SetupScene.Build"/> takes it.</summary>
  public Action<TestWorld>? AfterLoad { get; init; }

  /// <summary>Runs before the mods load, as <see cref="SetupScene.Build"/> takes it.</summary>
  public Action<TestWorld>? BeforeLoad { get; init; }

  /// <summary>The environment variable that is <c>1</c> or names the setups to write; default
  /// <c>EX_WRITE_SETUPS</c>.</summary>
  public string WriteVariable { get; init; } = SetupScene.DefaultWriteVariable;

  /// <summary>The environment variable that is <c>1</c> or names the setups (<c>&lt;setup&gt;</c> or a
  /// variant's <c>record</c> name, comma separated) whose recording difference fails the row. Unset,
  /// a difference writes <c>&lt;record&gt;.received.json</c> and <c>&lt;record&gt;.moved.txt</c> beside the
  /// committed file and the row passes on its checks; an equal recording deletes both. Default
  /// <c>EX_GATE_RECORDINGS</c>.</summary>
  public string GateVariable { get; init; } = SetupScene.DefaultGateVariable;

  /// <summary>The environment variable that names the folder <see cref="SetupCases.Run"/> writes
  /// each row's scene dump to, as <c>&lt;setup&gt;.scene.json</c> or <c>&lt;setup&gt;@&lt;variant&gt;.scene.json</c>;
  /// unset or empty writes none. Default <c>EX_SETUP_SCENES</c>.</summary>
  public string ScenesVariable { get; init; } =
    SetupScene.DefaultScenesVariable;

  /// <summary>The environment variable that names the file <see cref="SetupCases.Run"/> appends the
  /// openings census to: one line per open face of a <c>pipe</c> or <c>pipeflow</c> node, with the
  /// class of its neighbour. Unset or empty writes none. Default <c>EXLIB_OPENINGS_CENSUS</c>.</summary>
  public string OpeningsCensusVariable { get; init; } =
    SetupScene.DefaultOpeningsCensusVariable;

  /// <summary>The setup file an <c>after</c> id of a <c>pack</c> names, as <c>&lt;mod&gt;/setups/&lt;setup&gt;</c>;
  /// returns its path, or null when the id names none. Default: <c>&lt;setup&gt;.json</c> beside
  /// the file that runs.</summary>
  public Func<string, string?>? StageFile { get; init; }

  /// <summary>Whether each case judges <see cref="StatusLaw"/> over every block entity after each step
  /// and each second of its run, and fails on a finding. Default false.</summary>
  public bool Status { get; init; }

  /// <summary>Findings of the status law that a case does not fail on, each
  /// <c>&lt;setup&gt;: &lt;finding&gt;</c> (the setup id without variant) to the lane that empties it. Read
  /// only with <see cref="Status"/>. Default none.</summary>
  public IReadOnlyDictionary<string, string>? StatusKnown { get; init; }

  /// <summary>The folder of info-key goldens, <c>tests/goldens/&lt;mod&gt;/infokeys</c>: with
  /// <see cref="Status"/> on, a case writes the sorted lang keys each block code printed to
  /// <c>&lt;setup&gt;[.&lt;variant&gt;].json</c> there when <c>EXLIB_WRITE_GOLDENS</c> is <c>1</c>, and
  /// otherwise fails when they differ from that file; a case with no file there checks nothing. A case
  /// in a tick order is not written or compared. Default null, no goldens.</summary>
  public string? InfoKeys { get; init; }

  /// <summary>Receives each <c>stand-in</c> line the case's placers print, or null to drop them.</summary>
  public Action<string>? Output { get; init; }
}

/// <summary>
/// The harness cases of the setup files under a folder, as xunit rows for a
/// <see cref="SetupTheoryAttribute"/> test (setups.md, Where it lives).
/// </summary>
public static class SetupCases
{
  /// <summary>Every case of every <c>*.json</c> file directly in <paramref name="folder"/>, in file
  /// name order: the main case, each variant, then, when the file names <c>tickOrders</c>, the main
  /// case and each variant that sets <c>tickOrders</c> in each tick order. A row for a file whose
  /// <c>game</c> is above the running game, or whose steps use a verb the fake world lacks, carries the
  /// reason in <see cref="SetupCaseRow.Skip"/>: <c>live only: &lt;verb&gt;</c> for the verb.</summary>
  /// <param name="folder">A folder of setup files; recordings in a folder below it are not read.</param>
  /// <returns>One argument array per row, holding the <see cref="SetupCaseRow"/>.</returns>
  /// <exception cref="InvalidOperationException">A file is malformed or breaks a rule of setups.md.</exception>
  /// <exception cref="DirectoryNotFoundException"><paramref name="folder"/> does not exist.</exception>
  public static IEnumerable<object[]> In(string folder)
  {
    foreach (
      string path in Directory
        .GetFiles(folder, "*.json")
        .OrderBy(p => p, StringComparer.Ordinal)
    )
    {
      SetupFile file = SetupFile.Load(path);
      string? skip = GameVersion.IsAtLeastVersion(
        GameVersion.ShortGameVersion,
        file.Game
      )
        ? SetupScene.LackedVerb(file) is { } verb
          ? $"live only: {verb}"
          : null
        : $"{file.Name} needs game {file.Game}, this is {GameVersion.ShortGameVersion}.";
      SetupCaseRow Row(string? variant, string[]? order = null) =>
        new(
          path,
          file.Setup,
          variant,
          order == null ? null : SetupTickOrders.Name(order),
          skip
        );
      yield return [Row(null)];
      foreach (string variant in file.VariantNames)
        yield return [Row(variant)];
      if (file.TickOrderIds.Count == 0)
        continue;
      IReadOnlyList<string[]> orders = SetupTickOrders.Of(file.TickOrderIds);
      foreach (string[] order in orders)
        yield return [Row(null, order)];
      foreach (string variant in file.OrderedVariantNames)
      foreach (string[] order in orders)
        yield return [Row(variant, order)];
    }
  }

  /// <summary>The mod's <c>modinfo.json</c>, at the folder root or under <c>src</c>.</summary>
  private static string ModInfoPath(string modFolder)
  {
    string root = Path.Combine(modFolder, "modinfo.json");
    return System.IO.File.Exists(root)
      ? root
      : Path.Combine(modFolder, "src", "modinfo.json");
  }

  /// <summary>Builds and runs the case <paramref name="row"/> names, judges its checks, and for a
  /// case that records writes or compares its recording (<c>EX_WRITE_SETUPS</c> names the setups to
  /// write). A case with no tick order also writes its built scene to <c>&lt;setup&gt;[@&lt;variant&gt;].scene.json</c> in the
  /// folder named by the environment variable <see cref="SetupRunOptions.ScenesVariable"/>, when that is set. It also appends its openings census to the file named by <see cref="SetupRunOptions.OpeningsCensusVariable"/>, when that is set. A tick-order case judges
  /// only the checks that hold in every order and records nothing. With <see cref="SetupRunOptions.Status"/> a
  /// <see cref="StatusLaw"/> finding that <see cref="SetupRunOptions.StatusKnown"/> does not name fails the case,
  /// and with <see cref="SetupRunOptions.InfoKeys"/> the keys the blocks printed are written to or compared with
  /// their golden.</summary>
  /// <param name="row">A row from <see cref="In"/>.</param>
  /// <param name="options">The mod folders, recordings folder and hooks the case runs with.</param>
  /// <exception cref="InvalidOperationException">A check fails, the message naming the case (so an
  /// order case names its order) and the check; or the file cannot be built; or a tick-order
  /// machine registered no listener.</exception>
  /// <exception cref="SetupRecordingMismatchException">The recording differs from the committed file and <see cref="SetupRunOptions.GateVariable"/> names the row.</exception>
  /// <exception cref="IOException">The scenes folder cannot be created or the scene file written, or the census file cannot be appended to.</exception>
  /// <exception cref="UnauthorizedAccessException">The scenes folder or file is not writable.</exception>
  public static void Run(SetupCaseRow row, SetupRunOptions options)
  {
    ArgumentNullException.ThrowIfNull(row);
    ArgumentNullException.ThrowIfNull(options);
    SetupFile file = SetupFile.Load(row.File);
    IReadOnlyList<(string Mod, string Version)> mods = SetupMods.Map(
      file.Mods,
      id =>
        SetupMods.FromModInfo(
          System.IO.File.ReadAllText(ModInfoPath(options.ModFolder(id)))
        ),
      options.ExlibVersion
    );
    var status = new SortedSet<string>(StringComparer.Ordinal);
    var printed = new SortedDictionary<string, SortedSet<string>>(
      StringComparer.Ordinal
    );
    using SetupScene scene = SetupScene.Build(
      row.Variant == null ? file : file.ForVariant(row.Variant),
      [.. file.Mods.Select(options.ModFolder)],
      options.AfterLoad,
      options.BeforeLoad,
      id => StageOf(id, row.File, options),
      options.Status
        ? built =>
          status.UnionWith(
            StatusLaw.Read(built.World, built.Player.Player, printed)
          )
        : null
    );
    foreach (string line in scene.StandIns)
      options.Output?.Invoke(line);
    if (
      row.Order == null
      && Environment.GetEnvironmentVariable(options.ScenesVariable)
        is { Length: > 0 } scenes
    )
    {
      Directory.CreateDirectory(scenes);
      File.WriteAllText(
        Path.Combine(scenes, SceneFile(row)),
        SetupSceneDump.Of(scene, row.Setup, row.Variant)
      );
    }
    if (row.Order != null)
      scene.Order(row.Order.Split(','));
    SetupRecording recording = scene.Run(mods, Series());
    IReadOnlyList<string> unknown = SetupInfoKeys.Unknown(
      status,
      row.Setup,
      options.StatusKnown
    );
    if (unknown.Count > 0)
      throw new InvalidOperationException(
        $"{row}: status law: {string.Join("; ", unknown)}"
      );
    if (options.Status && options.InfoKeys != null && row.Order == null)
      SetupInfoKeys.Settle(
        options.InfoKeys,
        row,
        printed,
        SetupInfoKeys.Writing
      );
    if (scene.Judge(recording, row.Order != null) is { } verdict)
      throw new InvalidOperationException($"{row}: {verdict}");
    if (
      row.Order == null
      && Environment.GetEnvironmentVariable(options.OpeningsCensusVariable)
        is { Length: > 0 } census
    )
      SetupOpeningsCensus.Append(scene, row.Setup, row.Variant, census);
    if (row.Order == null && scene.RecordsOwn)
    {
      scene.Record(
        recording,
        Path.Combine(options.Recordings, Series()),
        options.WriteVariable,
        options.GateVariable
      );
      if (recording.Moved is { } moved)
        options.Output?.Invoke("recording moved: " + moved);
    }
  }

  internal static SetupFileModel? StageOf(
    string id,
    string running,
    SetupRunOptions options
  )
  {
    string name = id[(id.LastIndexOf('/') + 1)..];
    string? path =
      options.StageFile != null
        ? options.StageFile(id)
        : Path.Combine(Path.GetDirectoryName(running)!, name + ".json");
    if (path == null || !System.IO.File.Exists(path))
      return null;
    SetupFileModel model = SetupFile.Load(path).Model;
    return model.Setup == name ? model : null;
  }

  private static string SceneFile(SetupCaseRow row) =>
    row.Setup + (row.Variant == null ? "" : "@" + row.Variant) + ".scene.json";

  private static string Series() =>
    string.Join('.', GameVersion.ShortGameVersion.Split('.').Take(2));
}

/// <summary>Marks a test method that takes a <see cref="SetupCaseRow"/> from
/// <c>[MemberData]</c> over <see cref="SetupCases.In"/>; a row with a skip reason is reported
/// skipped.</summary>
[XunitTestCaseDiscoverer(
  "ExpandedLib.Testing.SetupTheoryDiscoverer",
  "ExpandedLib.Testing"
)]
public sealed class SetupTheoryAttribute : Xunit.TheoryAttribute { }

/// <summary>Finds the rows of a <see cref="SetupTheoryAttribute"/> test and skips those whose
/// <see cref="SetupCaseRow.Skip"/> names a reason.</summary>
/// <param name="diagnosticMessageSink">Receives xunit's diagnostics.</param>
public sealed class SetupTheoryDiscoverer(IMessageSink diagnosticMessageSink)
  : Xunit.Sdk.TheoryDiscoverer(diagnosticMessageSink)
{
  /// <inheritdoc/>
  protected override IEnumerable<IXunitTestCase> CreateTestCasesForDataRow(
    ITestFrameworkDiscoveryOptions discoveryOptions,
    ITestMethod testMethod,
    IAttributeInfo theoryAttribute,
    object[] dataRow
  ) =>
    dataRow.OfType<SetupCaseRow>().FirstOrDefault()?.Skip is { } reason
      ?
      [
        new XunitSkippedDataRowTestCase(
          DiagnosticMessageSink,
          discoveryOptions.MethodDisplayOrDefault(),
          discoveryOptions.MethodDisplayOptionsOrDefault(),
          testMethod,
          reason,
          dataRow
        ),
      ]
      : base.CreateTestCasesForDataRow(
        discoveryOptions,
        testMethod,
        theoryAttribute,
        dataRow
      );
}
#endif
