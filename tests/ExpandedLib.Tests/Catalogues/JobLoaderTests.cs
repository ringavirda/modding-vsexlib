using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Bills;
using ExpandedLib.Catalogues;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The shared job envelope read from the files of a foreign mod, <c>fanblower</c>: a job for another mod's
/// vice, a machine of its own with a job, and each fault an author can make in them.</summary>
public sealed class JobLoaderTests {
  private const string Vice = """
    { "schema": 1, "machine": "iiex:workbench-vice", "name": "iiex:vice", "action": "iiex:vice-action",
      "blocks": ["iiex:crafting-workbench-*"], "work": "craftsteps", "seats": { "vice": {}, "top": {} } }
    """;

  private const string Press = """
    { "schema": 1, "machine": "fanblower:press", "name": "fanblower:press-name", "action": "fanblower:press-action",
      "blocks": ["fanblower:press-*"], "department": "machineshop", "work": "craftsteps", "parts": ["Ram"],
      "seats": { "bed": { "origin": [8, 16, 8], "rotation": [0, 90, 0], "clamp": "Ram", "boxes": [[0, 16, 0, 16, 18, 16]] } },
      "data": { "power": 40 } }
    """;

  private const string Boss = """
    { "schema": 1, "id": "fanblower:workbench-vice/fanboss", "machine": "iiex:workbench-vice",
      "aliases": ["fanblower:fan boss (at the vice)"],
      "inputs": [{ "type": "item", "code": "fanblower:castfanboss" }],
      "outputs": [{ "type": "item", "code": "fanblower:fanboss" }],
      "byproducts": [{ "type": "item", "code": "fanblower:chips", "quantity": 1 }],
      "show": { "seat": "vice", "pose": { "origin": [2.75, 20.5, 23.5], "rotation": [90, 0, 0], "output": [90, 0, 0] } },
      "work": { "steps": [
        { "tool": "game:chisel-*", "offhand": "game:hammer-*", "hits": 3, "cuts": true, "help": "fanblower:craftstep-fanboss-1" },
        { "tool": "fanblower:file-*", "hits": 2, "cuts": true }] } }
    """;

  private const string Disc = """
    { "schema": 1, "id": "fanblower:press/disc", "machine": "fanblower:press",
      "inputs": [{ "type": "item", "code": "game:metalplate-*", "name": "metal", "allowedVariants": ["iron", "steel"] }],
      "outputs": [{ "type": "block", "code": "fanblower:disc", "quantity": 2 }],
      "show": { "seat": "bed" },
      "work": { "steps": [{ "seconds": 2 }] } }
    """;

  private const string BossFile =
    "fanblower:config/jobs/workbench-vice/fanboss.json";
  private const string PressFile = "fanblower:config/jobmachines/press.json";

  private static (
    JobRegistry Jobs,
    CraftSequenceRegistry Sequences,
    List<string> Errors
  ) Load(
    string boss = Boss,
    string press = Press,
    System.Func<string, bool>? hasMod = null
  ) {
    var sequences = new CraftSequenceRegistry();
    var registry = new JobRegistry();
    registry.DefineSchema(new CraftStepsWork(sequences));
    List<string> errors = JobLoader.Load(
      [
        ("iiex:config/jobmachines/workbench-vice.json", Vice),
        (PressFile, press),
      ],
      [("fanblower:config/jobs/press/disc.json", Disc), (BossFile, boss)],
      out int accepted,
      registry,
      hasMod
    );
    Assert.Equal(registry.Jobs.Count, accepted);
    return (registry, sequences, errors);
  }

  // Fails when a valid file of another mod is refused, or a field is lost on the way into the registry.
  [Fact]
  public void A_foreign_mods_machine_and_jobs_load() {
    var (jobs, sequences, errors) = Load();

    Assert.Empty(errors);
    Assert.Equal(
      ["fanblower:press/disc", "fanblower:workbench-vice/fanboss"],
      jobs.Jobs.Select(j => j.Id)
    );
    JobMachine press = jobs.Machine("fanblower:press")!;
    Assert.Equal(
      (
        "fanblower:press-name",
        "fanblower:press-action",
        "machineshop",
        "Ram",
        40
      ),
      (
        press.Name,
        press.Action,
        press.Department,
        Assert.Single(press.Parts),
        press.Data!["power"].AsInt()
      )
    );
    JobSeat bed = press.Seats["bed"];
    Assert.Equal([8f, 16f, 8f], bed.Origin!);
    Assert.Equal([0f, 90f, 0f], bed.Rotation!);
    Assert.Equal("Ram", bed.Clamp);
    Assert.Equal([0f, 16f, 0f, 16f, 18f, 16f], Assert.Single(bed.Boxes!));

    Job boss = jobs.Find("fanblower:fan boss (at the vice)")!;
    Assert.Same(jobs.Jobs[1], boss);
    Assert.Equal([2.75f, 20.5f, 23.5f], boss.Show.Pose!.Origin);
    Assert.Equal([90f, 0f, 0f], boss.Show.Pose.Output!);
    foreach (string key in new[] { boss.Id, boss.Aliases[0] })
      Assert.Equal(
        [3, 2],
        sequences
          .Sequence("iiex:workbench-vice", key)!
          .Steps.Select(s => s.Hits)
      );
  }

  private static JobShow ShowOf(string json) {
    Assert.True(
      JobLoader.TryParseJob(
        new(JToken.Parse(json)),
        "fanblower",
        out Job? job,
        out string? error
      ),
      error
    );
    return job!.Show;
  }

  // Fails when a show field no vice reads is lost by the parser, or a metal's units are.
  [Fact]
  public void The_envelope_holds_the_fields_and_the_metal_of_other_machines() {
    JobShow show = ShowOf(
      Boss.Replace(
        "\"seat\": \"vice\"",
        "\"carrier\": \"a:c\", \"clip\": \"feed\", \"stroke\": 4.5, \"tooling\": \"a:t\", \"filling\": \"a:f\""
      )
    );
    Assert.Equal(
      ("a:c", "feed", 4.5f, "a:t", "a:f"),
      (show.Carrier, show.Clip, show.Stroke, show.Tooling, show.Filling)
    );

    JobLoader.TryParseJob(
      new(
        JToken.Parse(
          Boss.Replace(
            "\"type\": \"item\", \"code\": \"fanblower:castfanboss\"",
            "\"type\": \"metal\", \"code\": \"castiron\", \"quantity\": 310"
          )
        )
      ),
      "fanblower",
      out Job? cast,
      out _
    );
    Assert.Equal(
      (true, "castiron", 310),
      (cast!.Piece.IsMetal, cast.Piece.Code, cast.Piece.Quantity)
    );
  }

  // Fails when a fault in a job file is let through, or its line stops naming the file, the field and the remedy.
  [Theory]
  [InlineData(
    "\"machine\": \"iiex:workbench-vice\"",
    "\"machine\": \"workbench-vice\"",
    "machine: 'workbench-vice' names no domain; did you mean 'iiex:workbench-vice'?"
  )]
  [InlineData(
    "\"machine\": \"iiex:workbench-vice\"",
    "\"machine\": \"iiex:lathe\"",
    "machine: no config/jobmachines file declares 'iiex:lathe'"
  )]
  [InlineData(
    "\"machine\": \"iiex:workbench-vice\"",
    "\"machine\": \"iiex:workbench-vise\"",
    "machine: no config/jobmachines file declares 'iiex:workbench-vise'; did you mean 'iiex:workbench-vice'?"
  )]
  [InlineData(
    "\"id\": \"fanblower:",
    "\"id\": \"",
    "id: 'workbench-vice/fanboss' names no domain; write 'fanblower:workbench-vice/fanboss'"
  )]
  [InlineData(
    "\"id\": \"fanblower:",
    "\"id\": \"iiex:",
    "id: 'iiex:workbench-vice/fanboss' is not of the file's domain, 'fanblower'"
  )]
  [InlineData(
    "workbench-vice/fanboss",
    "press/disc",
    "id: 'fanblower:press/disc' already names job fanblower:press/disc; the first declaration stands"
  )]
  [InlineData(
    "fan boss (at the vice)",
    "press/disc",
    "aliases: 'fanblower:press/disc' already names job fanblower:press/disc; the first declaration stands"
  )]
  [InlineData(
    "\"seat\": \"vice\"",
    "\"seat\": \"jaws\"",
    "show.seat: 'jaws' is not one iiex:workbench-vice offers (vice, top)"
  )]
  [InlineData(
    "\"seat\": \"vice\"",
    "\"clip\": \"feed-l1\"",
    "show.clip: iiex:workbench-vice does not read it; it reads show.seat, show.pose, show.turned, show.boxes, show.help"
  )]
  [InlineData(
    "\"seat\": \"vice\"",
    "\"stroke\": 2",
    "show.stroke: iiex:workbench-vice does not read it; it reads show.seat, show.pose, show.turned, show.boxes, show.help"
  )]
  [InlineData(
    "\"show\"",
    "\"needs\": { \"tier\": 1 }, \"show\"",
    "needs.tier: iiex:workbench-vice does not read it; it reads show.seat, show.pose, show.turned, show.boxes, show.help"
  )]
  [InlineData(
    "\"show\"",
    "\"needs\": { \"torque\": -1 }, \"show\"",
    "needs.torque: -1 is below 0"
  )]
  [InlineData(
    "\"show\"",
    "\"needs\": { \"tier\": \"iron\" }, \"show\"",
    "needs.tier: is not a whole number"
  )]
  [InlineData(
    "\"seat\"",
    "\"seet\"",
    "show.seet: is not a key here (seat, pose, turned, boxes, help, carrier, clip, stroke, tooling, filling); did you mean 'seat'?"
  )]
  [InlineData(
    "[90, 0, 0], \"output\"",
    "[90, 0], \"output\"",
    "show.pose.rotation: is not three numbers"
  )]
  [InlineData(
    "\"seat\": \"vice\"",
    "\"boxes\": { \"blank\": [[1, 2, 3]] }",
    "show.boxes.blank[0]: is not six numbers: min x, y, z, then max x, y, z"
  )]
  [InlineData(
    "\"code\": \"fanblower:fanboss\"",
    "\"code\": \"fanblower:*\"",
    "outputs[0].code: 'fanblower:*' is a wildcard, which only an input may be"
  )]
  [InlineData(
    "\"code\": \"fanblower:castfanboss\"",
    "\"code\": \"castfanboss\"",
    "inputs[0].code: 'castfanboss' names no domain"
  )]
  [InlineData(
    "\"code\": \"fanblower:castfanboss\"",
    "\"code\": \"fanblower:castfanboss\", \"quantity\": 2",
    "inputs: hand steps work one item or block, a quantity of 1"
  )]
  [InlineData(
    "\"quantity\": 1",
    "\"quantity\": 0",
    "byproducts[0].quantity: 0 is below 1"
  )]
  [InlineData(
    "\"type\": \"item\", \"code\": \"fanblower:chips\"",
    "\"type\": \"tool\", \"code\": \"fanblower:chips\"",
    "byproducts[0].type: 'tool' is not one of item, block, metal"
  )]
  [InlineData(
    "\"type\": \"item\", \"code\": \"fanblower:chips\", \"quantity\": 1",
    "\"type\": \"metal\", \"code\": \"castiron\"",
    "byproducts[0].quantity: a metal needs its units, at least 1"
  )]
  [InlineData(
    "\"type\": \"item\", \"code\": \"fanblower:chips\"",
    "\"type\": \"metal\", \"code\": \"game:iron\"",
    "byproducts[0].code: 'game:iron' is no metal key, such as castiron"
  )]
  [InlineData(
    "\"type\": \"item\", \"code\": \"fanblower:chips\"",
    "\"type\": \"metal\", \"code\": \"castiron\"",
    "byproducts[0].type: hand steps shed no molten metal"
  )]
  [InlineData(
    "\"steps\": [",
    "\"stops\": [",
    "work.stops: is not a key of 'work' (steps, chips, teeth)"
  )]
  [InlineData(
    "\"hits\": 2, \"cuts\"",
    "\"hits\": 2, \"seconds\": 1, \"cuts\"",
    "work.steps[1]: a step of 'fanblower:workbench-vice/fanboss' names both 'seconds' and 'hits'"
  )]
  [InlineData(
    "\"hits\": 2",
    "\"hit\": 2",
    "work.steps[1].hit: is not a key of a step (tool, offhand, hits, seconds, at, help, animation, sound, uses, draws, cuts, shape)"
  )]
  [InlineData(
    "\"schema\": 1",
    "\"schema\": 1, \"dependsOn\": \"iiex\"",
    "dependsOn: is not a list of { \"modid\": ... }"
  )]
  [InlineData(
    "\"schema\": 1",
    "\"schema\": 1, \"dependsOn\": [{ \"mod\": \"iiex\" }]",
    "dependsOn[0]: needs a 'modid' and may hold an 'invert' of true or false"
  )]
  public void A_fault_in_a_job_names_its_file_and_field(
    string right,
    string wrong,
    string says
  ) {
    Assert.Contains(right, Boss);
    var (jobs, _, errors) = Load(boss: Boss.Replace(right, wrong));

    Assert.Equal($"{BossFile}: {says}", Assert.Single(errors));
    Assert.Equal("fanblower:press/disc", Assert.Single(jobs.Jobs).Id);
  }

  // Fails when a fault in a machine file is let through, or its line stops naming the file and the field.
  [Theory]
  [InlineData(
    "\"machine\": \"fanblower:press\"",
    "\"machine\": \"press\"",
    "machine: 'press' names no domain; write 'fanblower:press'"
  )]
  [InlineData(
    "\"machine\": \"fanblower:press\"",
    "\"machine\": \"iiex:press\"",
    "machine: 'iiex:press' is not of the file's domain, 'fanblower'"
  )]
  [InlineData(
    "\"name\": \"fanblower:press-name\"",
    "\"name\": \"press-name\"",
    "name: 'press-name' names no domain"
  )]
  [InlineData(
    "\"action\": \"fanblower:press-action\",",
    "",
    "action: names no lang key"
  )]
  [InlineData(
    "[\"fanblower:press-*\"]",
    "[]",
    "blocks: names no block that works the machine's jobs"
  )]
  [InlineData(
    "[\"fanblower:press-*\"]",
    "[\"press-*\"]",
    "blocks[0]: 'press-*' names no domain"
  )]
  [InlineData(
    "\"machineshop\"",
    "\"shop\"",
    "department: 'shop' is not one of erecting, bench, machineshop, mill, smithy, bloomery, puddling, foundry, cupola, blastfurnace"
  )]
  [InlineData(
    "\"origin\": [8, 16, 8], ",
    "",
    "seats.bed.origin: is missing beside a 'rotation'"
  )]
  [InlineData("{ \"power\": 40 }", "40", "data: is not an object")]
  public void A_fault_in_a_machine_names_its_file_and_field(
    string right,
    string wrong,
    string says
  ) {
    Assert.Contains(right, Press);
    Assert.Equal(
      $"{PressFile}: {says}",
      Load(press: Press.Replace(right, wrong)).Errors[0]
    );
  }

  // Fails when a machine's 'pieces' is not read, or no longer bounds what a job takes.
  [Theory]
  [InlineData(2, null)]
  [InlineData(
    3,
    "inputs: hand steps work one item or block, a quantity of 1 to 2"
  )]
  public void A_machine_says_how_many_pieces_a_job_may_take(
    int quantity,
    string? says
  ) {
    var registry = new JobRegistry();
    List<string> errors = JobLoader.Load(
      [(PressFile, Press.Replace("\"power\": 40", "\"pieces\": 2"))],
      [
        (
          "fanblower:config/jobs/press/disc.json",
          Disc.Replace(
            "\"code\": \"game:metalplate-*\"",
            $"\"code\": \"game:metalplate-*\", \"quantity\": {quantity}"
          )
        ),
      ],
      out _,
      registry
    );

    Assert.Equal(
      says == null ? [] : [$"fanblower:config/jobs/press/disc.json: {says}"],
      errors
    );
  }

  // Fails when a pose, a turn or boxes on a machine that seats nothing are taken without a word.
  [Theory]
  [InlineData("\"turned\": true", "turned")]
  [InlineData("\"boxes\": { \"blank\": [[0, 0, 0, 1, 1, 1]] }", "boxes")]
  [InlineData(
    "\"pose\": { \"origin\": [0, 0, 0], \"rotation\": [0, 0, 0] }",
    "pose"
  )]
  public void A_machine_without_seats_refuses_what_draws_the_piece(
    string show,
    string field
  ) {
    string bare = Press.Replace(
      "\"bed\": { \"origin\": [8, 16, 8], \"rotation\": [0, 90, 0], \"clamp\": \"Ram\", \"boxes\": [[0, 16, 0, 16, 18, 16]] }",
      ""
    );
    List<string> errors = JobLoader.Load(
      [(PressFile, bare)],
      [
        (
          "fanblower:config/jobs/press/disc.json",
          Disc.Replace("\"seat\": \"bed\"", show)
        ),
      ],
      out _,
      new JobRegistry()
    );

    Assert.Equal(
      [
        $"fanblower:config/jobs/press/disc.json: show.{field}: fanblower:press has no seats, so it does not read it",
      ],
      errors
    );
  }

  // Fails when a saved ledger pick by the bare station of the old grid recipe no longer matches the job's way.
  [Fact]
  public void A_saved_pick_by_the_old_station_key_still_names_the_way() {
    BillEdge edge = new(
      "fanblower:fanboss",
      1,
      BillDepartment.Bench,
      [new BillInput("fanblower:castfanboss", 1)],
      [],
      "iiex:workbench-vice",
      JobBillSource.Source,
      Job: "fanblower:workbench-vice/fanboss"
    );

    Assert.Equal("workbench-vice|fanblower:castfanboss", edge.Way);
  }

  // Fails when a bill's ways to one part follow the job files' names, or a domain loses the place it was loaded in.
  [Fact]
  public void A_bill_takes_the_ways_of_a_domain_in_id_order() {
    using var world = new TestWorld();
    foreach (
      string code in new[]
      {
        "fanblower:fanboss",
        "fanblower:castfanboss",
        "fanblower:chips",
      }
    )
      world.RegisterItem(code);
    var registry = new JobRegistry();
    registry.DefineSchema(new CraftStepsWork(new CraftSequenceRegistry()));
    string Named(string id) =>
      Boss.Replace("\"fanblower:workbench-vice/fanboss\"", $"\"{id}\"")
        .Replace("\"aliases\": [\"fanblower:fan boss (at the vice)\"],", "");
    List<string> errors = JobLoader.Load(
      [("iiex:config/jobmachines/workbench-vice.json", Vice)],
      [
        ("zmod:config/jobs/a.json", Named("zmod:a")),
        ("fanblower:config/jobs/a.json", Named("fanblower:boss-from-bored")),
        ("fanblower:config/jobs/b.json", Named("fanblower:boss")),
        ("amod:config/jobs/a.json", Named("amod:a")),
      ],
      out _,
      registry
    );

    Assert.Empty(errors);
    Assert.Equal(
      ["zmod:a", "fanblower:boss", "fanblower:boss-from-bored", "amod:a"],
      new JobBillSource(registry, new CraftSequenceRegistry())
        .Edges(world.World)
        .Select(e => e.Job)
    );
  }

  // Fails when a machine that names an undefined work schema takes jobs without a word.
  [Fact]
  public void An_undefined_work_schema_is_named_on_the_job() {
    Assert.Equal(
      "fanblower:config/jobs/press/disc.json: machine: fanblower:press names work schema 'strokes', which is not defined (craftsteps)",
      Assert.Single(Load(press: Press.Replace("craftsteps", "strokes")).Errors)
    );
  }

  // Fails when a file for an absent mod is read or complained of, or invert stops asking for absence.
  [Theory]
  [InlineData("""[{ "modid": "iiex" }]""", true)]
  [InlineData("""[{ "modid": "iiex" }, { "modid": "gone" }]""", false)]
  [InlineData("""[{ "modid": "gone", "invert": true }]""", true)]
  [InlineData("""[{ "modid": "iiex", "invert": true }]""", false)]
  public void DependsOn_skips_a_file_without_a_word(string depends, bool read) {
    var (jobs, _, errors) = Load(
      boss: Boss.Replace(
        "\"schema\": 1",
        $"\"schema\": 1, \"dependsOn\": {depends}"
      ),
      hasMod: id => id == "iiex"
    );

    Assert.Empty(errors);
    Assert.Equal(read, jobs.Find("fanblower:workbench-vice/fanboss") != null);
  }

  // Fails when a job's line stops taking its machine's own words.
  [Fact]
  public void A_jobs_process_line_takes_the_machines_words() {
    var (jobs, _, _) = Load();

    ProcessEdge[] edges = [.. new JobTextSource(jobs).Edges(null!)];

    Assert.Equal(
      [
        "game:metalplate-iron",
        "game:metalplate-steel",
        "fanblower:castfanboss",
      ],
      edges.Select(e => e.Input)
    );
    Assert.Equal(
      ("fanblower:press-name", "fanblower:press-action"),
      (edges[0].Station, edges[0].Action)
    );
    Assert.Equal(
      ("iiex:vice", "iiex:vice-action"),
      (edges[2].Station, edges[2].Action)
    );
    Assert.Equal([2], edges[2].ActionArgs!);
  }

  // Fails when a job names something the world lacks and nothing says so.
  [Theory]
  [InlineData(
    "fanblower:castfanboss",
    "fanblower:castfanbos",
    "inputs[0].code: no item matches 'fanblower:castfanbos'"
  )]
  [InlineData(
    "fanblower:castfanboss",
    "fanblower:cast*",
    "inputs[0].allowedVariants: 'fanblower:cast*' names no variants, so no page lists the job"
  )]
  [InlineData(
    "fanblower:file-*",
    "fanblower:rasp-*",
    "work.steps[1].tool: no item matches 'fanblower:rasp-*'"
  )]
  [InlineData(
    "game:hammer-*",
    "game:mallet-*",
    "work.steps[0].offhand: no item matches 'game:mallet-*'"
  )]
  [InlineData(
    "\"pose\": { \"origin\": [2.75, 20.5, 23.5], \"rotation\": [90, 0, 0], \"output\": [90, 0, 0] }",
    "\"turned\": true",
    "show.pose: is missing, seat 'vice' has none and 'fanblower:castfanboss' has no shape, so the piece is not drawn"
  )]
  public void What_the_world_lacks_is_named(
    string right,
    string wrong,
    string says
  ) {
    var world = new TestWorld();
    foreach (
      string code in new[]
      {
        "fanblower:castfanboss",
        "fanblower:fanboss",
        "fanblower:chips",
        "game:chisel-iron",
        "game:hammer-iron",
        "fanblower:file-iron",
      }
    )
      world.Register(new Item { Code = new AssetLocation(code) });
    string Audit(string boss) {
      JobRegistry jobs = Load(boss: boss).Jobs;
      return string.Join(
        "\n",
        JobAudit.Of(
          jobs.Find("fanblower:workbench-vice/fanboss")!,
          jobs,
          world.World
        )
      );
    }

    Assert.Equal("", Audit(Boss));
    Assert.Contains(right, Boss);
    Assert.Equal(says, Audit(Boss.Replace(right, wrong)));
  }

  private static JObject SchemaFile(string name) {
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (
      dir != null && !File.Exists(Path.Combine(dir.FullName, "ExpandedLib.sln"))
    )
      dir = dir.Parent;
    return JObject.Parse(
      File.ReadAllText(Path.Combine(dir!.FullName, "build", "schemas", name))
    );
  }

  private static void SameKeys(
    IEnumerable<string> loader,
    JToken node,
    params string[] more
  ) =>
    Assert.Equal(
      loader.Concat(more).Order(),
      ((JObject)node["properties"]!).Properties().Select(p => p.Name).Order()
    );

  // Fails when the loader accepts a key the schema files lack, or the other way round.
  [Fact]
  public void The_schema_files_hold_the_keys_the_loader_accepts() {
    JObject job = SchemaFile("jobs.1.json");
    SameKeys(JobLoader.JobKeys, job, "dependsOn");
    SameKeys(JobLoader.StackKeys, job["$defs"]!["stack"]!);
    SameKeys(JobLoader.NeedsKeys, job["$defs"]!["needs"]!);
    SameKeys(JobLoader.ShowKeys, job["$defs"]!["show"]!);
    SameKeys(JobLoader.PoseKeys, job["$defs"]!["pose"]!);
    SameKeys(
      JobLoader.BoxesKeys,
      job["$defs"]!["show"]!["properties"]!["boxes"]!
    );
    JObject machine = SchemaFile("jobmachines.1.json");
    SameKeys(JobLoader.MachineKeys, machine, "dependsOn");
    SameKeys(JobLoader.SeatKeys, machine["$defs"]!["seat"]!);
    Assert.Equal(
      JobLoader.Departments,
      machine["properties"]!["department"]!["enum"]!.Values<string>()
    );
  }
}
