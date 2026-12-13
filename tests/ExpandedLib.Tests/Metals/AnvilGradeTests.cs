#if GAME_GE_1_22
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Registries;
using ExpandedLib.Testing;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The grade through the game's anvil: what a put leaves on the work item, what a finished recipe's
/// output takes from it, and the transpiler's anchor in the game's own <c>CheckIfFinished</c>.</summary>
[Collection("Setups")]
public class AnvilGradeTests : System.IDisposable
{
  private const string PatchId = "exlibtest.anvilgrade";

  private static void Patch() =>
    new Harmony(PatchId)
      .CreateClassProcessor(typeof(AnvilGradePatches))
      .Patch();

  public void Dispose() => new Harmony(PatchId).UnpatchAll(PatchId);

  private const string Anvil =
    "{\"fill\": {\"code\": \"game:rock-granite\", \"from\": [0, 0, 0], \"to\": [3, 0, 3]}},"
    + "{\"place\": {\"id\": \"anvil\", \"code\": \"game:anvil-iron\", \"at\": [1, 1, 1]}},";

  private static string Lay(string metal, int grade = 1, bool returns = true) =>
    "{\"interact\": {\"at\": {\"of\": \"anvil\"}, \"with\": {\"stack\": \"game:ingot-"
    + metal
    + "\", \"temperature\": 1100"
    + (grade > 1 ? ", \"grade\": " + grade : "")
    + "}, \"keys\": [\"sneak\"], \"returns\": "
    + (returns ? "true" : "false")
    + "}},";

  private static string Smith(string output) =>
    "{\"call\": {\"at\": {\"of\": \"anvil\"}, \"method\": \"Smith\", \"args\": [\"setupgrade:"
    + output
    + "\"]}}";

  private static SetupScene Build(string steps) =>
    SetupScene.Build(
      SetupFile.Parse(
        "{\"setup\": \"t\", \"description\": \"d\", \"mods\": [\"setupgrade\"], \"recipes\": true, \"load\": [\"game:workitem-iron\", \"game:workitem-copper\", \"game:ingot-copper\"], \"steps\": ["
          + steps.TrimEnd(',')
          + "], \"seconds\": 10, \"record\": {}}",
        "t.json"
      ),
      [
        Path.Combine(
          RepoPaths.Root,
          "tests",
          "ExpandedLib.Tests",
          "Setups",
          "Fixtures",
          "SetupGrade"
        ),
      ],
      _ => Patch(),
      _ => { }
    );

  private static BlockEntityAnvil AnvilOf(SetupScene scene) =>
    Assert.IsType<BlockEntityAnvil>(
      scene.World.GetBlockEntity(scene.PositionOf("anvil"))
    );

  // Fails when the put postfix is skipped: the work item of a No. 3 ingot carries no grade.
  [Fact]
  public void First_piece_sets_the_work_item()
  {
    using SetupScene scene = Build(Anvil + Lay("iron", 3));

    Assert.Equal(3, Grades.Of(AnvilOf(scene).WorkItemStack));
  }

  // Fails when an added piece leaves the first piece's grade: the No. 3 work item stays No. 3.
  [Fact]
  public void Added_piece_lowers_the_work_item()
  {
    using SetupScene scene = Build(Anvil + Lay("iron", 3) + Lay("iron"));

    ItemStack work = AnvilOf(scene).WorkItemStack!;
    Assert.Equal(1, Grades.Of(work));
    Assert.False(work.Attributes.HasAttribute(Grades.Attribute));
  }

  // Fails when an added piece raises the work item to its own grade instead of taking the lower.
  [Fact]
  public void Added_higher_piece_keeps_the_lower_grade()
  {
    using SetupScene scene = Build(Anvil + Lay("iron", 2) + Lay("iron", 3));

    Assert.Equal(2, Grades.Of(AnvilOf(scene).WorkItemStack));
  }

  // Fails when the postfix ignores a refused put: a copper ingot, grade 1, drags the No. 3 work item down.
  [Fact]
  public void Refused_put_changes_nothing()
  {
    using SetupScene scene = Build(
      Anvil + Lay("iron", 3) + Lay("copper", 1, returns: false)
    );

    Assert.Equal(3, Grades.Of(AnvilOf(scene).WorkItemStack));
  }

  // Fails when the inserted call is removed from the transpiled method: the smithed head has no grade.
  [Fact]
  public void Finished_head_carries_the_grade()
  {
    using SetupScene scene = Build(Anvil + Lay("iron", 3) + Smith("plug"));

    var (stack, _) = Assert.Single(scene.World.Spawns);
    Assert.Equal("setupgrade:plug", stack.Collectible.Code.ToString());
    Assert.Equal(3, Grades.Of(stack));
  }

  // Fails when Carry is replaced by a plain copy of the attribute: an output off the ladder takes the grade.
  [Fact]
  public void Non_member_output_has_no_grade()
  {
    using SetupScene scene = Build(Anvil + Lay("iron", 3) + Smith("slug"));

    var (stack, _) = Assert.Single(scene.World.Spawns);
    Assert.Equal("setupgrade:slug", stack.Collectible.Code.ToString());
    Assert.False(stack.Attributes.HasAttribute(Grades.Attribute));
  }

  private static List<CodeInstruction> GameMethod() =>
    PatchProcessor
      .GetOriginalInstructions(
        AccessTools.Method(typeof(BlockEntityAnvil), "CheckIfFinished")
      )
      .ToList();

  // Fails when the anchor names another method than SetTemperature: the game's own method then has none.
  [Fact]
  public void Anchor_found_in_the_game_method()
  {
    List<CodeInstruction> code = GameMethod();

    Assert.True(AnvilGradePatches.Anchor(code, out int after, out int output));

    Assert.Equal("SetTemperature", ((MethodInfo)code[after].operand).Name);
    Assert.True(output >= 0);
    var patched = AnvilGradePatches.FinishTranspiler(code).ToList();
    Assert.Equal(code.Count + 3, patched.Count);
    Assert.Equal("Finish", ((MethodInfo)patched[after + 3].operand).Name);
  }

  // Fails when a missing anchor still inserts the call, or logs nothing: the method is changed or the loss silent.
  [Fact]
  public void A_missing_anchor_leaves_the_method_unchanged_and_warns_once()
  {
    var logger = new RecordingLogger();
    logger.Expect(EnumLogType.Warning, "CheckIfFinished");
    RegistryLog.Logger = logger;
    try
    {
      List<CodeInstruction> code = GameMethod()
        .Where(i => !(i.operand is MethodInfo { Name: "SetTemperature" }))
        .ToList();

      var patched = AnvilGradePatches.FinishTranspiler(code).ToList();

      Assert.Equal(code.Count, patched.Count);
      Assert.Single(logger.Warnings);
    }
    finally
    {
      RegistryLog.Logger = null;
    }
  }
}
#endif
