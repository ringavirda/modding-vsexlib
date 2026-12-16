#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using ExpandedLib.Blocks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests.Setups;

// A megablock whose own cell has no selection box, so only its footprint cells can be clicked.
internal sealed class SetupBareBlock
  : BlockFilledMegastructure,
    IFillerInteractionTarget
{
  public List<BlockPos> Clicked { get; } = [];

  public override Cuboidf[] GetSelectionBoxes(
    IBlockAccessor blockAccessor,
    BlockPos pos
  ) => [];

  public bool OnFillerInteractStart(
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection principalSel,
    BlockPos clickedCell
  )
  {
    Clicked.Add(clickedCell.Copy());
    return base.OnBlockInteractStart(world, byPlayer, principalSel);
  }

  public bool OnFillerInteractStep(
    float secondsUsed,
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection principalSel,
    BlockPos clickedCell
  ) => false;

  public void OnFillerInteractStop(
    float secondsUsed,
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection principalSel,
    BlockPos clickedCell
  ) { }

  public WorldInteraction[] GetFillerInteractionHelp(
    IWorldAccessor world,
    BlockSelection principalSel,
    IPlayer forPlayer,
    BlockPos clickedCell
  ) => [];
}

/// <summary>How a <c>complete</c> reaches the construction of a structure whose own cell cannot be
/// clicked: through the first footprint cell that can.</summary>
[Collection("Setups")]
public class SetupCompleteFillerTests
{
  private static SetupScene Build(string code) =>
    SetupScene.Build(
      SetupFile.Parse(
        "{\"setup\": \"t\", \"description\": \"d\", \"mods\": [\"setupbare\"], \"steps\": ["
          + "{\"place\": {\"id\": \"host\", \"code\": \"setupbare:"
          + code
          + "\", \"at\": [0, 0, 0]}}, {\"complete\": {\"of\": \"host\"}}"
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
          "SetupBare"
        ),
      ],
      w => w.RegisterItem("game:stick"),
      w =>
        w.RegisterClass(
            "ExRightClickConstructable",
            typeof(ExRightClickConstructable)
          )
          .RegisterClass(
            "BlockEntityInteract",
            typeof(Vintagestory.GameContent.BlockBehaviorBlockEntityInteract)
          )
          .RegisterClass("SetupBareBlock", typeof(SetupBareBlock))
          .RegisterClass("SetupFitFrame", typeof(SetupFitFrame))
    );

  // Fails when ClickStage clicks the principal (ClickCell passed over for pos), so the recorded
  // click is not the footprint cell.
  [Fact]
  public void CompleteConstruction_pays_through_a_selectable_filler()
  {
    using SetupScene scene = Build("barehost");

    BlockPos host = scene.PositionOf("host");
    var block = (SetupBareBlock)scene.World.GetBlock(host);
    Assert.True(
      scene
        .World.GetBlockEntity(host)!
        .GetBehavior<ExRightClickConstructable>()!
        .IsComplete
    );
    Assert.Equal([host.AddCopy(1, 0, 0)], block.Clicked);
  }

  // Fails when the null of ClickCell is not refused, so a structure no cell of which selects is
  // clicked on its principal and built.
  [Fact]
  public void CompleteConstruction_fails_when_no_cell_selects()
  {
    var e = Assert.Throws<InvalidOperationException>(() =>
      Build("bareclosed").Dispose()
    );

    Assert.Equal(
      "t.json: steps[1]: stage 1 of (0, 0, 0) cannot be paid: no cell of it has a selection box at stage 0.",
      e.Message
    );
  }
}
#endif
