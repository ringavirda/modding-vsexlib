using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Machines;
using ExpandedLib.Scenarios;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing.Live;

/// <summary>The stage part of <c>complete</c>: before each stage the hotbar is filled with a supply the
/// walk generates, then the scenario player right-clicks the block in survival, so exlib's own
/// consumption takes the stacks and stores the variants.</summary>
internal static class ConstructionWalk {
  /// <summary>The last stage index <paramref name="to"/> asks for.</summary>
  /// <param name="to">A stage index, or "all", true or null for the last.</param>
  /// <param name="stages">The number of stages the construction has.</param>
  /// <exception cref="StepFailure">The stage is not an index of the construction.</exception>
  public static int Target(JToken? to, int stages) {
    try {
      return SetupConstruction.Target(to, stages);
    } catch (SetupFileException e) {
      throw new StepFailure(e.Message, Suspect.Scenario, e);
    }
  }

  /// <summary>The variant each stored wildcard key is supplied in.</summary>
  /// <exception cref="StepFailure">The token is not an object of strings.</exception>
  public static Dictionary<string, string> Materials(JToken? token) {
    try {
      return SetupConstruction.Materials(token);
    } catch (SetupFileException e) {
      throw new StepFailure(e.Message, Suspect.Scenario, e);
    }
  }

  /// <summary>As <see cref="SetupConstruction.Allows"/>.</summary>
  public static bool Allows(
    string? key,
    string? variant,
    IReadOnlyDictionary<string, string> wanted
  ) => SetupConstruction.Allows(key, variant, wanted);

  /// <summary>As <see cref="SetupConstruction.Supply"/>.</summary>
  /// <exception cref="StepFailure">An ingredient is satisfied by no registered collectible.</exception>
  public static List<ItemStack> Supply(
    IWorldAccessor world,
    ExRightClickConstruction rcc,
    int stage,
    IReadOnlyDictionary<string, string> materials
  ) {
    try {
      return SetupConstruction.Supply(world, rcc, stage, materials);
    } catch (SetupFileException e) {
      throw new StepFailure(e.Message, Suspect.Scenario, e);
    }
  }

  private static string HandText(ItemStack? tool) =>
    tool == null
      ? "tool broke"
      : $"{ScenarioPlayer.StackText(tool)}, {tool.Collectible.GetRemainingDurability(tool)} left";

  /// <summary>What one click on a construction left behind.</summary>
  /// <param name="Answered">What the block's interaction start answered.</param>
  /// <param name="Left">The hotbar after the click.</param>
  /// <param name="ToolLeft">The main hand after the click; null when the tool broke or none was held.</param>
  internal sealed record StageClick(
    bool Answered,
    string Left,
    ItemStack? ToolLeft
  );

  /// <summary>The last click paying a stage and the tool it held.</summary>
  internal sealed record StagePayment(
    bool Answered,
    string Left,
    ItemStack? Tool,
    ItemStack? ToolLeft,
    ItemStack? OffHand
  );

  /// <summary>Pays stage <paramref name="stage"/> of <paramref name="rcc"/> with one click, the stage's
  /// tool in the main hand when it names one and its off-hand tool, or a hammer for a chisel, in the
  /// off hand.</summary>
  /// <param name="label">Names the stage for the pack when a tool cannot be had.</param>
  /// <param name="supply">The stage's materials, put in the hotbar for every click.</param>
  /// <param name="click">Makes one click with the supply, the main-hand tool and the off-hand tool.</param>
  /// <returns>The last click made.</returns>
  /// <exception cref="StepFailure">The stage's tool is not in the pack and not loaded.</exception>
  internal static StagePayment Pay(
    ScenarioContext ctx,
    ExRightClickConstruction rcc,
    int stage,
    string label,
    List<ItemStack> supply,
    System.Func<List<ItemStack>, ItemStack?, ItemStack?, StageClick> click
  ) {
    ItemStack? tool = PackLedger.Tool(ctx, label, rcc.Stages[stage].Tool);
    ItemStack? offHand = PackLedger.OffHand(
      ctx,
      label,
      rcc.Stages[stage],
      tool
    );
    StageClick last = click(supply, tool, offHand);
    PackLedger.Give(ctx, last.ToolLeft);
    PackLedger.Give(ctx, offHand);
    return new StagePayment(
      last.Answered,
      last.Left,
      tool,
      last.ToolLeft,
      offHand
    );
  }

  /// <summary>Clicks <paramref name="at"/> with the stage's supply, tool and off-hand tool laid out, as
  /// <see cref="ScenarioPlayer.Construct(BlockPos, BlockFacing, IReadOnlyList{ItemStack}, ItemStack?, ItemStack?, out string, out ItemStack?)"/>.</summary>
  internal delegate bool ConstructAt(
    BlockPos at,
    IReadOnlyList<ItemStack> supply,
    ItemStack? tool,
    ItemStack? offHand,
    out string left,
    out ItemStack? toolLeft
  );

  /// <summary>Builds the construction of the block at plot-local <paramref name="cell"/> up to the stage
  /// <paramref name="to"/> names, one right-click per stage, yielding once after each. A stage is clicked on
  /// the principal when it has a selection box, else on the first footprint cell that has one.</summary>
  /// <exception cref="StepFailure">There is no scenario player, no cell of the structure has a selection
  /// box at the stage it stands at, a stage cannot be supplied, or a click does not build its stage.</exception>
  public static IEnumerable<bool> Walk(
    ScenarioContext ctx,
    BlockPos cell,
    ExRightClickConstructable behavior,
    JToken? to,
    JToken? materials,
    StepReport report
  ) {
    ScenarioPlayer player =
      ctx.Player
      ?? throw new StepFailure(
        "\"complete\" of a construction needs the scenario player.",
        Suspect.Scenario
      );
    return Walk(
      ctx,
      cell,
      behavior,
      to,
      materials,
      report,
      (
        BlockPos at,
        IReadOnlyList<ItemStack> supply,
        ItemStack? tool,
        ItemStack? offHand,
        out string left,
        out ItemStack? toolLeft
      ) =>
        player.Construct(
          at,
          BlockFacing.SOUTH,
          supply,
          tool,
          offHand,
          out left,
          out toolLeft
        )
    );
  }

  internal static IEnumerable<bool> Walk(
    ScenarioContext ctx,
    BlockPos cell,
    ExRightClickConstructable behavior,
    JToken? to,
    JToken? materials,
    StepReport report,
    ConstructAt construct
  ) {
    ExRightClickConstruction rcc = behavior.Construction;
    int target = Target(to, rcc.Stages.Length);
    Dictionary<string, string> wanted = Materials(materials);
    BlockPos at = ctx.Setup.Absolute(cell);
    ctx.Touched.Add(cell.Copy());
    var built = new List<string>();
    while (rcc.CurrentCompletedStage < target) {
      int stage = rcc.CurrentCompletedStage + 1;
      BlockPos click =
        SetupConstruction.ClickCell(ctx.World.BlockAccessor, at)
        ?? throw new StepFailure(
          $"stage {stage} of {FailureDetail.Cell(cell)} cannot be paid: no cell of it has a selection box at stage {rcc.CurrentCompletedStage}.",
          Suspect.Scenario
        );
      List<ItemStack> supply = Supply(ctx.World, rcc, stage, wanted);
      string given = string.Join(
        ", ",
        supply.Select(s => $"{s.Collectible.Code} x {s.StackSize}")
      );
      StagePayment paid = Pay(
        ctx,
        rcc,
        stage,
        $"stage {stage} of {FailureDetail.Cell(cell)}",
        supply,
        (stacks, tool, offHand) => {
          bool answered = construct(
            click,
            stacks,
            tool,
            offHand,
            out string left,
            out ItemStack? toolLeft
          );
          return new StageClick(answered, left, toolLeft);
        }
      );
      if (rcc.CurrentCompletedStage != stage)
        throw new StepFailure(
          $"stage {stage} was not built: OnBlockInteractStart answered {paid.Answered} with {given} in the hotbar"
            + (
              paid.Tool == null
                ? ""
                : $" and {paid.Tool.Collectible.Code} in the main hand"
            )
            + (
              paid.OffHand == null
                ? ""
                : $" and {paid.OffHand.Collectible.Code} in the off hand"
            )
            + "."
        );
      built.Add(
        $"stage {stage} (hotbar after: {paid.Left}"
          + (paid.Tool == null ? ")" : $"; {HandText(paid.ToolLeft)})")
      );
      yield return true;
    }
    string text =
      built.Count == 0 ? "no stage to build" : string.Join("; ", built);
    report.Value = report.Value == null ? text : report.Value + "; " + text;
  }
}
