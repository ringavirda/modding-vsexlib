using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using ExpandedLib.Networks;
using ExpandedLib.Registries;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The block laws against small blocks that each break one law: placements that land
/// amiss; megablocks that keep or misplace their fillers; multiblocks read in another frame or
/// naming an unregistered block; a construction that drops itself; info that throws or logs;
/// entities that forget a count or change class over a reload; blocks that change or throw when a
/// neighbour comes and goes; and a network member whose answer changes when asked again.</summary>
public class BlockLawsTests {
  private static readonly FillerCellSpec[] TwoCells =
  [
    new(-1, 0, 0),
    new(1, 0, 0),
  ];

  private static readonly System.Reflection.Assembly[] Exlib =
  [
    typeof(BlockStructureFiller).Assembly,
  ];

  private static void Prepare(TestWorld world) {
    world.RegisterClass("test-breakonly", typeof(BreakOnlyCleanup));
#if GAME_GE_1_22
    world.RegisterClass("test-controlboxes", typeof(ControlBoxes));
    world.RegisterClass("test-controlcount", typeof(ControlCount));
#endif
    world.RegisterClass("test-dropsfiller", typeof(DropsAFiller));
    world.RegisterClass("test-sideframe", typeof(SideFrame));
    world.RegisterClass("test-turnedframe", typeof(TurnedFrame));
    world.RegisterClass("test-fixedframe", typeof(FixedFrame));
    world.RegisterClass("test-northfillers", typeof(NorthFillers));
    world.RegisterClass("test-placesnorth", typeof(PlacesNorth));
    world.RegisterClass("test-shortfillers", typeof(ShortFillers));
    world.RegisterClass("test-plain", typeof(PlainBe));
    world.RegisterClass("test-placeswall", typeof(PlacesAWall));
    world.RegisterClass("test-placeskindb", typeof(PlacesKindB));
    world.RegisterClass("test-placesbare", typeof(PlacesTheBareTurner));
    world.RegisterClass("test-neverplaces", typeof(NeverPlaces));
    world.RegisterClass("test-tickthrows", typeof(ThrowsOnceTicked));
    world.RegisterClass("test-tickbreaks", typeof(TickBreaks));
    world.RegisterClass("test-infologs", typeof(LogsItsInfo));
    world.RegisterClass("test-statuspos", typeof(PrintsItsPosition));
    world.RegisterClass("test-statustext", typeof(PrintsItsText));
    world.RegisterClass("test-statusrammed", typeof(PrintsWhenRammed));
    world.RegisterClass("test-statuslines6", typeof(PrintsLines6));
    world.RegisterClass("test-statuslines7", typeof(PrintsLines7));
    world.RegisterClass("test-statusset", typeof(PrintsWhatIsSet));
    world.RegisterClass("test-forgets", typeof(ForgetsItsCount));
    world.RegisterClass("test-keeps", typeof(KeepsItsCount));
    world.RegisterClass("test-swaps", typeof(SwapsOnPlacement));
    world.RegisterClass("test-other", typeof(OtherBe));
    world.RegisterClass("test-swapsblock", typeof(ExchangesToSwapped));
    world.RegisterClass("test-dropsentity", typeof(DropsItsEntity));
    world.RegisterClass("test-mega", typeof(BlockFilledMegastructure));
    world.RegisterClass("test-turner", typeof(TurnsOnANeighbour));
    world.RegisterClass("test-counter", typeof(CountsNeighbours));
    world.RegisterClass("test-counted", typeof(NeighbourCount));
    world.RegisterClass("test-notifythrows", typeof(ThrowsOnANeighbour));
    world.RegisterClass("test-accepter", typeof(Accepter));
    world.RegisterClass("test-refuser", typeof(RefusesTheAccepter));
    world.RegisterClass("test-asksagain", typeof(RefusesWhenFirstAsked));
    world.RegisterClass(
      "test-forgetsentity",
      typeof(DropsItsEntityOnANeighbour)
    );
    world.RegisterClass("test-askthrows", typeof(ThrowsWhenAsked));
    world.RegisterClass("test-readssupport", typeof(ReadsItsSupport));
    world.RegisterClass("test-support", typeof(Support));
    world.RegisterClass("test-askedonce", typeof(AcceptsWhenFirstAsked));
    world.RegisterClass("test-port", typeof(Port));
    world.RegisterClass("test-refusesports", typeof(RefusesPorts));
    world.RegisterClass("test-portedmega", typeof(PortedMega));
    world.RegisterClass("test-initthrows", typeof(ThrowsOnInitialize));
    world.RegisterClass("test-namesanitem", typeof(NamesAnItem));
    world.RegisterClass("test-places", typeof(PlacesAnywhere));
    world.RegisterClass("test-namestwo", typeof(NamesTwoTogether));
    world.RegisterClass("test-clickthrows", typeof(ThrowsOnAClick));
    world.RegisterClass("test-cachedhelp", typeof(CachesItsHelp));
    world.RegisterClass("test-slowload", typeof(LoadsSlowly));
    world.RegisterClass(
      "WrenchOrientable",
      typeof(BlockBehaviorWrenchOrientable)
    );
    world.RegisterClass("test-readsstack", typeof(ReadsItsStack));
    world.RegisterClass("test-keepscell", typeof(ReadsItsStackInPlace));
    world.RegisterClass("test-lights", typeof(Lights));
    world.RegisterClass("test-spent", typeof(SpentOnTheStart));
    world.RegisterClass("test-holder", typeof(Holder));
    world.RegisterClass("test-holderblock", typeof(DropsWhatItHolds));
    world.RegisterClass("test-forgetsheld", typeof(ForgetsWhatItHolds));
    world.RegisterClass("test-shelf", typeof(Shelf));
    world.RegisterClass("test-shedsnothing", typeof(ShedsNothing));
    world.RegisterClass("test-pair", typeof(TakesAMatchingPair));
    world.RegisterClass("test-loadmoves", typeof(MovesOnTheLoad));
    world.RegisterClass("test-feeder", typeof(FeedsWhenFormed));
    world.RegisterClass("test-placethrows", typeof(ThrowsWhenPlaced));
  }

  private static readonly ExItemDef Token = ExItemDef.Create("test", "token");

  private static readonly ExItemDef Nail = ExItemDef.Create("test", "nail");

  private static ExBlockDef Holds(string code, string entity, string cls) =>
    Names(code, "test:token", takes: true).Class(cls).EntityClass(entity);

  private static TestWorld Hands(ExItemDef[] items, params ExBlockDef[] defs) =>
    BlockLaws.Stand(defs, Exlib, Prepare, items);

  private static ExBlockDef Names(
    string code,
    string item,
    bool takes,
    bool spends = false
  ) =>
    ExBlockDef
      .Create("test", code)
      .Class("test-namesanitem")
      .Attribute("names", item)
      .Attribute("takes", takes)
      .Attribute("spends", spends);

  private static TestWorld Stand(params ExBlockDef[] defs) =>
    BlockLaws.Stand(defs, Exlib, Prepare);

  private static ExBlockDef Turns(string code, params string[] sides) =>
    ExBlockDef
      .Create("test", code)
      .VariantGroup("side", sides)
      .Behavior("HorizontalOrientable");

  private static ExBlockDef Mega(string code, string cls) =>
    ExBlockDef
      .Create("test", code)
      .Class(cls)
      .SideVariant()
      .FillerOffsets(TwoCells);

  private static ExBlockDef Structure(
    string code,
    string entity,
    string wall = "test:wall"
  ) =>
    ExBlockDef
      .Create("test", code)
      .SideVariant()
      .EntityClass(entity)
      .Multiblock(m =>
        m.Number($"test:{code}-*", 1)
          .Number(wall, 2)
          .Number("game:rock-granite", 3)
          .At(0, 0, 0, 1)
          .At(1, 0, 0, 2)
          .At(0, 0, 1, 3)
          .At(-1, 1, 2, 2)
      );

  private static readonly ExBlockDef Wall = ExBlockDef.Create("test", "wall");

  private static ExBlockDef Feeds(
    string code,
    string entity,
    bool dead = false
  ) =>
    ExBlockDef
      .Create("test", code)
      .Class("test-feeder")
      .EntityClass(entity)
      .Attribute("dead", dead);

  private static ExBlockDef Entity(string code, string entity) =>
    ExBlockDef.Create("test", code).EntityClass(entity);

  private static FillerBehaviorSpec Member(string face) =>
    FillerBehaviorSpec.Of<BEBehaviorNetworkMember>(
      face,
      new { networkType = "test" }
    );

  private static ExBlockDef Node(string code, string cls) =>
    ExBlockDef
      .Create("test", code)
      .Class(cls)
      .VariantGroup("orientation", "ns", "nsew");

  private static ExBlockDef Ported(string code, string faces) =>
    ExBlockDef
      .Create("test", code)
      .Class("test-port")
      .Attribute("faces", faces);

  private static ExBlockDef Oriented(string code, string cls) =>
    ExBlockDef
      .Create("test", code)
      .Class(cls)
      .SideVariant()
      .Behavior("ExOrientable");

  #region Placement

  // Fails when the law stops comparing the tokens placements landed with those the held stack's
  // variants declare.
  [Fact]
  [PlantedDefect(typeof(PlacementLaw), nameof(PlacementLaw.Run))]
  public void A_blocktype_that_always_lands_its_first_side_is_named() {
    BlockLaws.Law law = PlacementLaw.Run(
      Stand(Oriented("northonly", "test-placesnorth")),
      "test"
    );

    Assert.Equal(
      ["test:northonly-n lands no side 'e', 's', 'w' from any stand or face"],
      law.Findings
    );
  }

  // Fails when a throwing TryPlaceBlock is not recorded, or a stand or face is skipped.
  [Fact]
  [PlantedDefect(typeof(PlacementLaw), nameof(PlacementLaw.Run))]
  public void A_side_the_blocktype_does_not_declare_is_named_from_where_it_was_placed() {
    BlockLaws.Law law = PlacementLaw.Run(
      Stand(
        Turns("halfturn", "north", "east"),
        Turns("turns", "north", "east", "south", "west")
      ),
      "test"
    );

    Assert.Equal(2, law.Blocks);
    Assert.Equal(2 * 36, law.Cases);
    Assert.All(
      law.Findings,
      f =>
        Assert.Matches(
          "^test:halfturn-north placed from .* face threw NullReferenceException: "
            + "Unable to to find a rotated block with code test:halfturn-(south|west),",
          f
        )
    );
    Assert.Equal(
      6,
      law.Findings.Count(f =>
        f.StartsWith(
          "test:halfturn-north placed from the north",
          StringComparison.Ordinal
        ) && f.Contains("code test:halfturn-south,", StringComparison.Ordinal)
      )
    );
    Assert.Equal(
      6,
      law.Findings.Count(f =>
        f.StartsWith(
          "test:halfturn-north placed from the east",
          StringComparison.Ordinal
        ) && f.Contains("code test:halfturn-west,", StringComparison.Ordinal)
      )
    );
  }

  // Fails when a placement landing a block of another blocktype passes as a landing.
  [Fact]
  [PlantedDefect(typeof(PlacementLaw), nameof(PlacementLaw.Run))]
  public void A_placement_that_lands_another_blocktype_is_named() {
    BlockLaws.Law law = PlacementLaw.Run(
      Stand(Wall, Oriented("walls", "test-placeswall")),
      "test"
    );

    Assert.Equal(1, law.Blocks);
    Assert.Equal(36, law.Findings.Count);
    Assert.Equal(
      "test:walls-n placed from the north against its north face landed test:wall",
      law.Findings[0]
    );
  }

  // Fails when a placement that changes a group placement does not write passes as a landing.
  [Fact]
  [PlantedDefect(typeof(PlacementLaw), nameof(PlacementLaw.Run))]
  public void A_placement_that_lands_another_state_of_a_kept_group_is_named() {
    BlockLaws.Law law = PlacementLaw.Run(
      Stand(
        ExBlockDef
          .Create("test", "kinds")
          .Class("test-placeskindb")
          .VariantGroup("kind", "a", "b")
          .SideVariant()
          .Behavior("ExOrientable")
      ),
      "test"
    );

    Assert.Equal(37, law.Findings.Count);
    Assert.Equal(
      "test:kinds-a-n placed from the north against its north face landed test:kinds-b-n",
      law.Findings[0]
    );
    Assert.Equal(
      "test:kinds-b-n lands no side 'e', 's', 'w' from any stand or face",
      law.Findings[^1]
    );
  }

  // Fails when a landed block missing a group placement writes passes the token check.
  [Fact]
  [PlantedDefect(typeof(PlacementLaw), nameof(PlacementLaw.Run))]
  public void A_landed_block_without_the_placed_group_is_named() {
    BlockLaws.Law law = PlacementLaw.Run(
      Stand(
        ExBlockDef
          .Create("test", "turner")
          .Class("test-placesbare")
          .VariantGroup("kind", "a")
          .SideVariant()
          .Behavior("ExOrientable"),
        ExBlockDef
          .Create("test", "turner", "turner/bare")
          .VariantGroup("kind", "a")
      ),
      "test"
    );

    Assert.Equal(1, law.Blocks);
    Assert.Equal(36, law.Findings.Count);
    Assert.Equal(
      "test:turner-a-n placed from the north against its north face landed test:turner-a, "
        + "whose side '' its blocktype does not declare",
      law.Findings[0]
    );
  }

  // Fails when a stack that every stand and face refuses is not named, or its refusals are not.
  [Fact]
  [PlantedDefect(typeof(PlacementLaw), nameof(PlacementLaw.Run))]
  public void A_stack_that_lands_from_no_stand_is_named_with_its_refusals() {
    BlockLaws.Law law = PlacementLaw.Run(
      Stand(Oriented("never", "test-neverplaces")),
      "test"
    );

    Assert.Equal(36, law.Cases);
    Assert.Equal(
      [
        "test:never-n lands from no stand against no face (refused: test-never)",
      ],
      law.Findings
    );
  }

  // Fails when blocks sharing a code are judged as one blocktype whatever their variant groups.
  [Fact]
  [PlantedDefect(typeof(PlacementLaw), nameof(PlacementLaw.Run))]
  public void Definitions_sharing_a_code_are_judged_by_their_own_groups() {
    BlockLaws.Law law = PlacementLaw.Run(
      Stand(
        ExBlockDef
          .Create("test", "machine", "machine/press")
          .VariantGroup("type", "press")
          .SideVariant()
          .Behavior("ExOrientable"),
        ExBlockDef
          .Create("test", "machine", "machine/lathe")
          .VariantGroup("type", "lathe")
          .VariantGroup("axis", "ns", "we")
      ),
      "test"
    );

    Assert.Equal(1, law.Blocks);
    Assert.Equal(36, law.Cases);
    Assert.Empty(law.Findings);
  }

  #endregion

  #region Megablock

  // Fails when the law removes the principal by a player break instead of the accessor's SetBlock.
  [Fact]
  [PlantedDefect(typeof(MegablockLaw), nameof(MegablockLaw.Run))]
  public void A_megablock_clearing_its_fillers_only_on_a_break_leaves_them_on_removal() {
    BlockLaws.Law law = MegablockLaw.Run(
      Stand(
        Mega("breakonly", "test-breakonly"),
        Mega("whole", "ExFilledMegastructure")
      ),
      "test"
    );

    Assert.Equal(2, law.Blocks);
    Assert.Equal(8, law.Cases);
    Assert.Equal(
      [
        .. new[] { "e", "n", "s", "w" }.Select(side =>
          $"test:breakonly-{side} removed by the world left 2 filler cells standing"
        ),
      ],
      law.Findings.Order(StringComparer.Ordinal)
    );
  }

  // Fails when the law accepts fillers turned to any facing instead of the variant's own
  // StructureAngle.
  [Fact]
  [PlantedDefect(typeof(MegablockLaw), nameof(MegablockLaw.Run))]
  public void A_megablock_raising_its_north_footprint_on_every_side_is_named() {
    BlockLaws.Law law = MegablockLaw.Run(
      Stand(Mega("northern", "test-northfillers")),
      "test"
    );

    Assert.Equal(4, law.Cases);
    Assert.Equal(
      ["e", "w"],
      law.Findings.Select(f => f.Split(' ')[0][^1..])
        .Order(StringComparer.Ordinal)
    );
    Assert.All(
      law.Findings,
      f =>
        Assert.Matches(
          @"^test:northern-[ew] placed raised fillers elsewhere than its footprint turned to "
            + @"(90|270) puts them: ",
          f
        )
    );
  }

  // Fails when the law stops comparing the filler count with the footprint's.
  [Fact]
  [PlantedDefect(typeof(MegablockLaw), nameof(MegablockLaw.Run))]
  public void A_megablock_raising_part_of_its_footprint_is_named() {
    BlockLaws.Law law = MegablockLaw.Run(
      Stand(Mega("short", "test-shortfillers")),
      "test"
    );

    Assert.Equal(
      [
        .. new[] { "e", "n", "s", "w" }.Select(side =>
          $"test:short-{side} placed raised 1 of its 2 filler cells"
        ),
      ],
      law.Findings.Order(StringComparer.Ordinal)
    );
  }

  #endregion

  #region Multiblock

  // Fails when PeripheralCell stops reading GetGlobalPos, or the law stops comparing it with the
  // cell the completion check reads.
  [Fact]
  [PlantedDefect(typeof(MultiblockLaw), nameof(MultiblockLaw.Run))]
  public void A_multiblock_read_in_another_frame_than_it_completes_in_is_named() {
    BlockLaws.Law law = MultiblockLaw.Run(
      Stand(
        Wall,
        Structure("turned", "test-turnedframe"),
        Structure("framed", "test-sideframe")
      ),
      "test"
    );

    Assert.Equal(2, law.Blocks);
    Assert.Equal(8, law.Cases);
    Assert.Equal(4, law.Findings.Count);
    Assert.All(
      law.Findings,
      f =>
        Assert.Matches(
          @"^test:turned-[nesw] reads 3 layout cell\(s\) as peripherals elsewhere than it "
            + @"completes them: \(1, 0, 0\) at ",
          f
        )
    );
  }

  // Fails when the law rigs each variant at the angle its anchor turns to instead of the one its
  // side gives.
  [Fact]
  [PlantedDefect(typeof(MultiblockLaw), nameof(MultiblockLaw.Run))]
  public void A_multiblock_turning_every_facing_to_one_angle_is_named() {
    BlockLaws.Law law = MultiblockLaw.Run(
      Stand(Wall, Structure("fixed", "test-fixedframe")),
      "test"
    );

    Assert.Equal(4, law.Cases);
    Assert.Equal(3, law.Findings.Count);
    Assert.All(
      law.Findings,
      f =>
        Assert.Matches(
          @"^test:fixed-[nesw] turns its layout to 0, not the (90|180|270) its side '[nesw]' "
            + @"gives at the offset test:fixed-[nesw] turns by$",
          f
        )
    );
  }

  // Fails when FillReal places a stand-in, or any block, for a cell no registered block matches.
  [Fact]
  [PlantedDefect(typeof(MultiblockLaw), nameof(MultiblockLaw.Run))]
  public void A_layout_cell_no_registered_block_satisfies_is_named() {
    BlockLaws.Law law = MultiblockLaw.Run(
      Stand(Wall, Structure("unmade", "test-sideframe", "test:nosuchwall")),
      "test"
    );

    Assert.Contains(
      "test:unmade-n wants test:nosuchwall at (1, 0, 0), which no registered block satisfies",
      law.Findings
    );
    Assert.Contains(
      "test:unmade-n does not complete at angle 0: 2 cell(s) unsatisfied",
      law.Findings
    );
  }

  // Fails when the law fills a family cell with a stand-in: the wall cells would then not hold
  // test:wall, or when the monitor tick is not driven.
  [Fact]
  public void A_multiblock_completes_on_registered_family_blocks_in_every_facing() {
    TestWorld world = Stand(Wall, Structure("framed", "test-sideframe"));

    BlockLaws.Law law = MultiblockLaw.Run(world, "test");

    Assert.Empty(law.Findings);
    Assert.Equal(4, law.Cases);
    SideFrame[] frames =
    [
      .. world.BlockEntities.Select(e => e.Value).OfType<SideFrame>(),
    ];
    Assert.Equal(4, frames.Length);
    Assert.All(
      frames,
      frame => {
        Assert.True(frame.StructureComplete);
        Assert.Equal(
          ["test:wall", "test:wall"],
          frame
            .LayoutCells.Where(c => c.Wanted.Path == "wall")
            .Select(c => world.GetBlock(c.At).Code.ToString())
        );
      }
    );
  }

  // Fails when the law ticks the monitor without finishing the anchor's own staged construction.
  [Fact]
  public void A_multiblock_with_a_staged_anchor_completes_in_every_facing() {
    TestWorld world = Stand(
      Wall,
      Structure("framed", "test-sideframe")
        .Behavior("BlockEntityInteract")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Require("game:stick", 2))
        )
    );

    BlockLaws.Law law = MultiblockLaw.Run(world, "test");

    Assert.Empty(law.Findings);
    Assert.Equal(4, law.Cases);
  }

  // Fails when the fill checks the layout after each cell it places, or scans the registered
  // blocks for each cell, instead of placing one representative in each and scanning once.
  [Fact]
  public void The_fill_of_a_wide_layout_scans_the_layout_a_fixed_number_of_times() {
    const int cells = 12;
    ExBlockDef wide = ExBlockDef
      .Create("test", "wide")
      .SideVariant()
      .EntityClass("test-sideframe")
      .Multiblock(m => {
        m.Number("test:wide-*", 1).Number("test:wall*", 2).At(0, 0, 0, 1);
        for (int i = 1; i <= cells; i++)
          m.At(i, 0, 0, 2);
      });
    TestWorld world = Stand(
      Wall,
      ExBlockDef.Create("test", "wallbanded"),
      ExBlockDef.Create("test", "wallhooped"),
      wide
    );
    Block block = world.World.GetBlock(new AssetLocation("test:wide-n"));
    var at = new BlockPos(64, 64, 64);
    world.Accessor.SetBlock(block.BlockId, at);
    block.OnBlockPlaced(world.World, at, new ItemStack(block));
    var anchor = (BlockEntityMultiblockStructure)world.GetBlockEntity(at)!;
    Block[] registered = MultiblockLaw.Registered(world);
    world.Accessor.ClearReceivedCalls();

    var (filled, unmade) = MultiblockLaw.Fill(world, anchor, registered);

    int reads = world
      .Accessor.ReceivedCalls()
      .Count(c => c.GetMethodInfo().Name == nameof(IBlockAccessor.GetBlockRaw));
    Assert.Equal(cells, filled.Count);
    Assert.Empty(unmade);
    Assert.True(
      reads <= 4 * (cells + 1),
      $"{reads} block reads to fill {cells} cells"
    );
  }

  // Fails when a cell a megablock's own fillers took is placed again with a plain filler, which
  // unlinks it from the megablock.
  [Fact]
  public void The_fillers_of_a_megablock_in_a_formed_layout_stay_linked_to_it() {
    ExBlockDef house = ExBlockDef
      .Create("test", "house")
      .SideVariant()
      .EntityClass("test-sideframe")
      .Multiblock(m =>
        m.Number("test:house-*", 1)
          .Number("test:mega-*", 2)
          .Number(ExCodes.Filler, 3)
          .At(0, 0, 0, 1)
          .At(2, 0, 0, 3)
          .At(3, 0, 0, 2)
          .At(4, 0, 0, 3)
      );
    TestWorld world = Stand(Mega("mega", "test-mega"), house);
    Block block = world.World.GetBlock(new AssetLocation("test:house-n"));
    var at = new BlockPos(64, 64, 64);

    BlockLaws.EntityCase? formed = MultiblockLaw.Formed(
      world,
      block,
      at,
      MultiblockLaw.Registered(world),
      null
    );

    Assert.NotNull(formed);
    BlockPos mega = at.AddCopy(3, 0, 0);
    Assert.Equal("mega-n", world.GetBlock(mega).Code.Path);
    foreach (int x in new[] { 2, 4 })
      Assert.Equal(
        mega,
        (
          (BlockEntityStructureFiller)world.GetBlockEntity(at.AddCopy(x, 0, 0))!
        ).Principal
      );
  }

#if GAME_GE_1_22
  // Fails when Formed leaves a staged part unfinished: the monitor then counts the part missing
  // and no case is returned.
  [Fact]
  public void A_formed_structure_holds_its_staged_part_finished()
  {
    ExBlockDef staged = ExBlockDef
      .Create("test", "staged")
      .EntityClass("test-plain")
      .Behavior("BlockEntityInteract")
      .Construction(c =>
        c.Stage(s => s.Require("game:stick", 1))
          .Stage(s => s.Require("game:stick", 2))
      );
    TestWorld world = Stand(
      staged,
      Structure("framed", "test-sideframe", "test:staged")
    );
    Block block = world.World.GetBlock(new AssetLocation("test:framed-n"));
    var at = new BlockPos(64, 64, 64);

    BlockLaws.EntityCase? formed = MultiblockLaw.Formed(
      world,
      block,
      at,
      MultiblockLaw.Registered(world),
      null
    );

    Assert.NotNull(formed);
    BlockPos part = MultiblockLaw
      .FormedCells(world, formed)
      .First(c => world.GetBlock(c).Code.Path == "staged");
    Assert.True(
      world
        .GetBlockEntity(part)!
        .GetBehavior<ExpandedLib.Blocks.ExRightClickConstructable>()
        .IsComplete
    );
  }
#endif
  #endregion

#if GAME_GE_1_22
  #region Break

  // Fails when the law skips a stage-paid break's own-code check.
  [Fact]
  [PlantedDefect(typeof(BreakLaw), nameof(BreakLaw.Run))]
  public void A_construction_that_refunds_its_stages_and_drops_itself_is_named()
  {
    BlockLaws.Law law = BreakLaw.Run(
      [
        ExBlockDef
          .Create("test", "selfdrop")
          .Class("ExFilledMegastructure")
          .FillerOffsets(TwoCells)
          .EntityClass("test-plain")
          .Behavior("BlockEntityInteract")
          .Construction(c =>
            c.Stage(s => s.Require("game:stick", 1))
              .Stage(s => s.Require("game:plank-oak", 3))
          ),
      ],
      Exlib,
      Prepare
    );

    Assert.Contains(
      "test:selfdrop broken at stage 1 refunds its paid stages and also drops its own code",
      law.Findings
    );
  }

  // Fails when the law skips the filler-drop check.
  [Fact]
  [PlantedDefect(typeof(BreakLaw), nameof(BreakLaw.Run))]
  public void A_break_that_drops_a_structure_filler_is_named()
  {
    BlockLaws.Law law = BreakLaw.Run(
      [Mega("fillerdrop", "test-dropsfiller")],
      Exlib,
      Prepare
    );

    Assert.Contains(
      "test:fillerdrop-n broken from the principal drops a structure filler",
      law.Findings
    );
  }

  #endregion
#endif

  #region Info

  // Fails when the law skips the tick, ticks every listener instead of the case's, or stops
  // reading the info after it.
  [Fact]
  [PlantedDefect(typeof(InfoLaw), nameof(InfoLaw.Run))]
  public void Info_that_throws_only_once_ticked_is_named() {
    BlockLaws.Law law = InfoLaw.Run(
      Stand(Wall, Entity("tickthrows", "test-tickthrows")),
      "test"
    );

    Assert.Equal(1, law.Blocks);
    Assert.Equal(1, law.Cases);
    Assert.Equal(
      "test:tickthrows info ticked threw InvalidOperationException: ticked 5 time(s)",
      Assert.Single(law.Findings).Split(" (")[0]
    );
  }

  // Fails when the law ticks every listener instead of those the case registered, so the
  // reloaded block's throwing listener is charged to the block placed after it.
  [Fact]
  [PlantedDefect(typeof(InfoLaw), nameof(InfoLaw.Run))]
  public void A_throwing_tick_is_named_on_its_own_block_only() {
    BlockLaws.Law law = InfoLaw.Run(
      Stand(
        Entity("tickbreaks", "test-tickbreaks"),
        Entity("unticked", "test-plain")
      ),
      "test"
    );

    Assert.Equal(2, law.Cases);
    Assert.Equal(
      [
        "test:tickbreaks ticked threw InvalidOperationException: the tick broke",
      ],
      law.Findings.Select(f => f.Split(" (")[0])
    );
  }

  // Fails when the law stops reading log entries around a step, or leaves them to the log rule,
  // which then fails this test on the Warning.
  [Fact]
  [PlantedDefect(typeof(InfoLaw), nameof(InfoLaw.Run))]
  public void Info_that_logs_is_named_fresh_ticked_and_reloaded() {
    BlockLaws.Law law = InfoLaw.Run(
      Stand(Entity("logs", "test-infologs")),
      "test"
    );

    Assert.Equal(
      [
        "test:logs info fresh logged Warning: read the info",
        "test:logs info ticked logged Warning: read the info",
        "test:logs info reloaded logged Warning: read the info",
      ],
      law.Findings
    );
  }

  // Fails when the case's listener mark is one id too high, which skips the first listener
  // registered after the case starts.
  [Fact]
  public void A_case_ticks_the_listener_registered_after_it_starts_and_not_one_before() {
    TestWorld world = Stand(Wall, Entity("plain", "test-plain"));
    Block block = world.World.GetBlock(new AssetLocation("test:plain"));
    int before = 0;
    int after = 0;
    world.World.RegisterGameTickListener(_ => before++, 1000);

    var started = new BlockLaws.EntityCase(
      world,
      block,
      new BlockPos(64, 64, 64),
      null
    );
    world.World.RegisterGameTickListener(_ => after++, 1000);
    started.Tick(false);

    Assert.Equal(0, before);
    Assert.Equal(BlockLaws.EntityCase.TickMs / 1000, after);
  }

  // Fails when a placement that leaves no block entity passes unread.
  [Fact]
  [PlantedDefect(typeof(InfoLaw), nameof(InfoLaw.Run))]
  public void A_placement_that_leaves_no_entity_is_named() {
    BlockLaws.Law law = InfoLaw.Run(
      Stand(Entity("orphan", "test-other").Class("test-dropsentity")),
      "test"
    );

    Assert.Equal(
      ["test:orphan placed raised no test-other block entity"],
      law.Findings
    );
  }

  #endregion

  #region Status

  // Fails when the position pattern never matches.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void A_line_that_prints_a_position_is_named() {
    BlockLaws.Law law = StatusLaw.Run(
      Stand(Entity("showspos", "test-statuspos")),
      "test"
    );

    Assert.Equal(1, law.Blocks);
    Assert.Equal(
      [
        "test:showspos fresh prints a position: at 64, 64, 64",
        "test:showspos ticked prints a position: at 64, 64, 64",
        "test:showspos reloaded prints a position: at 64, 64, 64",
      ],
      law.Findings
    );
  }

  // Fails when the law skips the description check.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void A_block_that_prints_its_description_is_named() {
    const string key = "test:blockdesc-described";
    TestLang.Init();
    TestLang
      .Service.GetMatching(key, Arg.Any<object[]>())
      .Returns("A long description.");
    BlockLaws.Law law = StatusLaw.Run(
      Stand(
        ExBlockDef.Create("test", "described"),
        ExBlockDef.Create("test", "plain")
      ),
      "test"
    );

    Assert.Equal(2, law.Blocks);
    Assert.Equal(["test:described fresh prints its description"], law.Findings);
  }

  private const string SevenLines =
    "status 0 | status 1 | status 2 | status 3 | status 4 | status 5 | status 6";

  // Fails when the line limit is raised above 6.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void An_entity_that_prints_seven_lines_is_named_and_six_pass() {
    BlockLaws.Law law = StatusLaw.Run(
      Stand(
        Entity("lines6", "test-statuslines6"),
        Entity("lines7", "test-statuslines7")
      ),
      "test"
    );

    Assert.Equal(
      [
        $"test:lines7 fresh prints 7 status lines, over 6: {SevenLines}",
        $"test:lines7 ticked prints 7 status lines, over 6: {SevenLines}",
        $"test:lines7 reloaded prints 7 status lines, over 6: {SevenLines}",
      ],
      law.Findings
    );
  }

  // Fails when the construction lines are counted among the status lines.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void A_constructable_block_does_not_count_its_stage_lines() {
    BlockLaws.Law law = StatusLaw.Run(
      Stand(
        Entity("building", "test-statuslines6")
          .Behavior("BlockEntityInteract")
          .Construction(c =>
            c.Stage(s => s.Require("game:stick", 1))
              .Stage(s => s.Require("game:stick", 2))
          )
      ),
      "test"
    );

    Assert.Equal(1, law.Blocks);
    Assert.Empty(law.Findings);
  }

  private static BlockLaws.Law Reads(string text) =>
    StatusLaw.Run(
      Stand(Entity("reads", "test-statustext").Attribute("info", text)),
      "test"
    );

  private static string[] Fresh(BlockLaws.Law law) =>
    [.. law.Findings.Where(f => f.Contains(" fresh "))];

  private static string Tagged(int visible) =>
    "<font color=\"#ff8080\">" + new string('a', visible) + "</font>";

  // Fails when the width check is removed.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void A_sixty_one_character_line_is_named_and_sixty_pass() {
    Assert.Empty(Reads(new string('a', 60)).Findings);
    Assert.Equal(
      [
        $"test:reads fresh prints a line over 60 characters: {new string('a', 61)}",
      ],
      Fresh(Reads(new string('a', 61)))
    );
  }

  // Fails when tags are counted in the width.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void A_tagged_line_is_measured_without_its_tags() {
    Assert.Empty(Reads(Tagged(55)).Findings);
    Assert.Single(Fresh(Reads(Tagged(61))));
  }

  // Fails when a construction line is left out of the width check.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void A_construction_line_over_sixty_characters_is_named() {
    BlockLaws.Law law = StatusLaw.Run(
      Stand(
        Entity("building", "test-plain")
          .Behavior("BlockEntityInteract")
          .Construction(c =>
            c.Stage(s => s.Require("game:stick", 1))
              .Stage(s => s.Require("game:stick", 2))
          )
      ),
      "test"
    );
    TestLang.Init();
    Assert.Empty(law.Findings);

    TestLang
      .Service.Get(Arg.Any<string>(), Arg.Any<object[]>())
      .Returns(ci => new string('x', 61));
    try {
      law = StatusLaw.Run(
        Stand(
          Entity("building", "test-plain")
            .Behavior("BlockEntityInteract")
            .Construction(c =>
              c.Stage(s => s.Require("game:stick", 1))
                .Stage(s => s.Require("game:stick", 2))
            )
        ),
        "test"
      );
    } finally {
      TestLang
        .Service.Get(Arg.Any<string>(), Arg.Any<object[]>())
        .Returns(ci => ci.Arg<string>());
    }

    Assert.NotEmpty(law.Findings);
    Assert.All(law.Findings, f => Assert.Contains("over 60 characters", f));
  }

  // Fails when "takes" and "accepts" are no longer found, or when the allowed keys are ignored.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void A_line_that_says_what_the_block_takes_is_named_unless_its_key_is_allowed() {
    TestLang.Init();
    TestLang
      .Service.GetUnformatted("iiex:bench-takes")
      .Returns("Takes {0} on the die");
    try {
      Assert.Equal(
        ["test:reads fresh prints what it takes: Takes coke and ore"],
        Fresh(Reads("Takes coke and ore"))
      );
      Assert.Equal(
        ["test:reads fresh prints what it takes: Accepts coke"],
        Fresh(Reads("Accepts coke"))
      );
      Assert.Empty(Reads("Takes 3 plates on the die").Findings);
    } finally {
      TestLang
        .Service.GetUnformatted("iiex:bench-takes")
        .Returns(ci => ci.Arg<string>());
    }
  }

  // Fails when the first word of a line, or of its part after " - " or ": ", is no longer judged,
  // or the key words are no longer found.
  [Theory]
  [InlineData("Too cold to shingle - reheat it", true)]
  [InlineData("Charged: light it", true)]
  [InlineData("- add more fuel", true)]
  [InlineData("Use the tongs", true)]
  [InlineData("Ram sand into the station", true)]
  [InlineData("Sand rammed", false)]
  [InlineData("Click the face", true)]
  [InlineData("Press sneak to fit", true)]
  [InlineData("Feed it (hold)", false)]
  [InlineData("Keep holding it", false)]
  [InlineData("Hold to feed", true)]
  [InlineData("Too cold to shingle", false)]
  [InlineData("Charge melts: settles at 1200 C", false)]
  [InlineData("Door holds: 4/8 units", false)]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void An_instruction_line_is_named(string text, bool named) {
    Assert.Equal(
      named ? [$"test:reads fresh prints an instruction: {text}"] : [],
      Fresh(Reads(text))
    );
  }

  private static BlockLaws.Law ReadsDeclaring(
    string text,
    params string[] lines
  ) =>
    StatusLaw.Run(
      Stand(
        Entity("reads", "test-statustext")
          .Attribute("info", text)
          .Attribute("infoLines", new JArray(lines))
      ),
      "test"
    );

  // Fails when an instruction after a colon with no space is judged by the first word of the line only.
  [Theory]
  [InlineData("Charged:light it", true)]
  [InlineData("Charged: light it", true)]
  [InlineData("Heat: charge: add coke", true)]
  [InlineData("Charge melts:settles at 1200 C", false)]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void Instruction_after_a_colon_is_a_finding(string text, bool named) =>
    Assert.Equal(
      named ? [$"test:reads fresh prints an instruction: {text}"] : [],
      Fresh(Reads(text))
    );

  // Fails when the declared set is not read: a line outside it passes.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void Undeclared_key_is_a_finding() {
    Assert.Empty(ReadsDeclaring("test:a\ntest:b", "test:a", "test:b").Findings);
    Assert.Equal(
      ["test:reads fresh prints a line outside its infoLines: test:b"],
      Fresh(ReadsDeclaring("test:a\ntest:b", "test:a"))
    );
  }

  // Fails when a block with no infoLines is judged against an empty set.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void A_block_with_no_infoLines_prints_any_key() =>
    Assert.Empty(Reads("test:a\ntest:b").Findings);

  // Fails when the law skips blocks with entities, or counts a block that declares.
  [Fact]
  [PlantedDefect(typeof(DeclaredLineLaw), nameof(DeclaredLineLaw.Run))]
  public void Block_without_infoLines_is_named() {
    BlockLaws.Law law = DeclaredLineLaw.Run(
      Stand(
        Entity("writes", "test-statustext"),
        Entity("quiet", "test-plain"),
        Entity("declared", "test-statustext")
          .Attribute("infoLines", new JArray("test:a")),
        ExBlockDef.Create("test", "inert")
      ),
      "test"
    );

    Assert.Equal(3, law.Blocks);
    Assert.Equal(
      ["test:writes writes block info and declares no infoLines"],
      law.Findings
    );
  }

  // Fails when the law never reads an entity with its sand rammed, or the rammed read is not judged.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void A_station_that_instructs_once_its_sand_is_rammed_is_named() {
    BlockLaws.Law law = StatusLaw.Run(
      Stand(Entity("rammed", "test-statusrammed")),
      "test"
    );

    Assert.Equal(
      ["test:rammed rammed prints an instruction: Press the pattern in"],
      law.Findings
    );
  }

  // Fails when Read never judges the entity's line count (the limit raised) or skips placed entities.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Read))]
  public void A_placed_entity_that_prints_seven_lines_is_named_and_six_pass() {
    TestWorld world = Stand(
      Entity("lines6", "test-statuslines6"),
      Entity("lines7", "test-statuslines7")
    );
    var findings = new List<string>();
    int x = 64;
    foreach (string code in new[] { "lines6", "lines7" }) {
      Block block = world.World.GetBlock(new AssetLocation("test", code));
      new BlockLaws.EntityCase(
        world,
        block,
        new BlockPos(x++, 64, 64),
        findings
      ).Place(judged: false);
    }

    Assert.Equal(
      [$"test:lines7 in setup prints 7 status lines, over 6: {SevenLines}"],
      StatusLaw.Read(world, world.Player("reader").Player)
    );
  }

  // Fails when a filler's lines are judged without its principal: its stage lines are counted, or the finding names the
  // filler alone.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Read))]
  public void A_filler_is_judged_as_its_principal_and_named_with_it() {
    ExBlockDef Building(string code, string entity) =>
      Mega(code, "test-mega")
        .EntityClass(entity)
        .Behavior("BlockEntityInteract")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Require("game:stick", 2))
        );
    TestWorld world = Stand(
      Building("six", "test-statuslines6"),
      Building("seven", "test-statuslines7")
    );
    int x = 64;
    foreach (string code in new[] { "six-n", "seven-n" })
      new BlockLaws.EntityCase(
        world,
        world.World.GetBlock(new AssetLocation("test", code)),
        new BlockPos(x += 8, 64, 64),
        []
      ).Place(judged: false);

    IPlayer reader = world.Player("reader").Player;
    Assert.Contains(
      "construction-info-unfinished",
      world
        .GetBlock(new BlockPos(73, 64, 64))
        .GetPlacedBlockInfo(world.World, new BlockPos(73, 64, 64), reader)
    );
    Assert.Equal(
      [
        $"exlib:structurefiller of test:seven-n in setup prints 7 status lines, over 6: {SevenLines}",
        $"exlib:structurefiller of test:seven-n in setup prints 7 status lines, over 6: {SevenLines}",
        $"test:seven-n in setup prints 7 status lines, over 6: {SevenLines}",
      ],
      StatusLaw.Read(world, reader).Order(StringComparer.Ordinal)
    );
  }

  // Fails when a state judged before is judged again, when a changed text is not (a state that stands for one read
  // then passes), or when the memo leaves out who wrote the text.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Read))]
  public void A_state_is_judged_again_only_when_its_text_or_writer_changes() {
    TestWorld world = Stand(
      Mega("one", "test-mega").EntityClass("test-statusset"),
      Mega("two", "test-mega").EntityClass("test-statusset")
    );
    var at = new BlockPos(72, 64, 64);
    new BlockLaws.EntityCase(
      world,
      world.World.GetBlock(new AssetLocation("test", "one-n")),
      at,
      []
    ).Place(judged: false);
    var entity = (PrintsWhatIsSet)world.GetBlockEntity(at)!;
    IPlayer reader = world.Player("reader").Player;
    var judged = new StatusLaw.Judged();
    string[] Read() =>
      [
        .. StatusLaw
          .Read(world, reader, null, judged)
          .Order(StringComparer.Ordinal),
      ];
    string[] Of(string block) =>
      [
        $"exlib:structurefiller of test:{block} in setup prints a position: 1, 2, 3",
        $"test:{block} in setup prints a position: 1, 2, 3",
      ];

    Assert.Empty(Read());
    entity.Text = "1, 2, 3";
    Assert.Equal(Of("one-n"), Read());
    Assert.Empty(Read());
    entity.Text = "";
    Assert.Empty(Read());
    entity.Text = "1, 2, 3";
    Assert.Equal(Of("one-n"), Read());
    world.Accessor.ExchangeBlock(
      world.World.GetBlock(new AssetLocation("test", "two-n")).Id,
      at
    );
    Assert.Equal(Of("two-n"), Read());
  }

  // Fails when any filler's text is taken for its principal's: the line this one adds is never read.
  [Fact]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Read))]
  public void A_filler_that_adds_its_own_line_is_read_itself() {
    TestWorld world = Stand(
      Mega("one", "test-mega").EntityClass("test-statusset")
    );
    var at = new BlockPos(72, 64, 64);
    new BlockLaws.EntityCase(
      world,
      world.World.GetBlock(new AssetLocation("test", "one-n")),
      at,
      []
    ).Place(judged: false);
    BlockPos cell = world
      .BlockEntities.First(e => e.Value is BlockEntityStructureFiller)
      .Key;
    world.Place(
      cell,
      TestBlocks.Configure(new AddsALine(), "test:addsaline", 7001),
      world.GetBlockEntity(cell)
    );

    Assert.Equal(
      ["test:addsaline of test:one-n in setup prints a position: 4, 5, 6"],
      StatusLaw.Read(
        world,
        world.Player("reader").Player,
        null,
        new StatusLaw.Judged()
      )
    );
  }

  private sealed class PrintsWhatIsSet : BlockEntity {
    public string Text = "";

    public override void GetBlockInfo(
      IPlayer forPlayer,
      System.Text.StringBuilder dsc
    ) => dsc.AppendLine(Text);
  }

  private sealed class AddsALine : BlockStructureFiller {
    public override string GetPlacedBlockInfo(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer forPlayer
    ) => base.GetPlacedBlockInfo(world, pos, forPlayer) + "\n4, 5, 6";
  }

  // Fails when an allowed key is known by its text only: the harness language, which echoes keys, then names it.
  [Theory]
  [InlineData("iiex:bench-takes", false)]
  [InlineData("iiex:bench-takes-nothing", false)]
  [InlineData("test:door-takes", true)]
  [PlantedDefect(typeof(StatusLaw), nameof(StatusLaw.Run))]
  public void An_echoed_takes_key_passes_when_allowed(
    string text,
    bool named
  ) =>
    Assert.Equal(
      named ? [$"test:reads fresh prints what it takes: {text}"] : [],
      Fresh(Reads(text))
    );

  [Fact]
  public void A_clean_block_passes_the_status_law() {
    BlockLaws.Law law = StatusLaw.Run(
      Stand(Entity("clean", "test-plain")),
      "test"
    );

    Assert.Equal(1, law.Cases);
    Assert.Empty(law.Findings);
  }

  #endregion

  #region Reload

  // Fails when the law skips the tree or info comparison or the tick, takes the fresh tree from the
  // ticked entity, or counts two blocks without variant groups as one blocktype.
  [Fact]
  [PlantedDefect(typeof(ReloadLaw), nameof(ReloadLaw.Run))]
  public void A_count_written_and_never_read_back_is_named_by_its_tree_and_its_info() {
    BlockLaws.Law law = ReloadLaw.Run(
      Stand(Entity("forgets", "test-forgets"), Entity("keeps", "test-keeps")),
      "test"
    );

    Assert.Equal(
      [
        "test:forgets count: back at a fresh instance's value after the reload",
        "test:forgets info changed over the reload: \"count 5\" became \"count 0\"",
      ],
      law.Findings
    );
    Assert.Equal(2, law.Blocks);
  }

  // Fails when an entity of another class after the reload passes as the same one, or
  // TestWorld.Reload builds the old instance's type instead of the block's entity class.
  [Fact]
  [PlantedDefect(typeof(ReloadLaw), nameof(ReloadLaw.Run))]
  public void An_entity_that_reloads_as_another_class_is_named() {
    BlockLaws.Law law = ReloadLaw.Run(
      Stand(
        Entity("swaps", "test-swaps").Class("test-swapsblock"),
        Entity("swapped", "test-other")
      ),
      "test"
    );

    Assert.Equal(
      ["test:swaps reloaded as OtherBe, not SwapsOnPlacement"],
      law.Findings
    );
  }

  #endregion

  #region Neighbour

  // Fails when the law skips the code, the entity or the tree comparison, stops recording a
  // throwing notification, or tries the face the block stands on.
  [Fact]
  [PlantedDefect(typeof(NeighbourLaw), nameof(NeighbourLaw.Run))]
  public void A_block_that_turns_counts_forgets_or_throws_on_a_neighbour_is_named() {
    BlockLaws.Law law = NeighbourLaw.Run(
      Stand(
        Wall,
        ExBlockDef.Create("test", "turner").Class("test-turner"),
        Entity("counter", "test-counted").Class("test-counter"),
        Entity("forgets", "test-plain").Class("test-forgetsentity"),
        ExBlockDef.Create("test", "throws").Class("test-notifythrows")
      ),
      "test"
    );

    Assert.Equal(
      [
        "test:counter with a neighbour on its north face changed the tree of its cell at "
          + "count",
        "test:forgets with a neighbour on its north face left its cell without its block "
          + "entity",
        "test:throws with a neighbour on its north face threw InvalidOperationException: "
          + "a neighbour changed",
        "test:turner with a neighbour on its north face left its cell holding test:wall, not "
          + "test:turner",
      ],
      law.Findings.Select(f => f.Split(" (")[0])
    );
    Assert.Equal(5, law.Blocks);
    Assert.Equal(4 + 5, law.Cases);
  }

  // Fails when the group count ignores the processors, the memory or the cap, or can fall below one.
  [Theory]
  [InlineData(8, 64L << 30, 4)]
  [InlineData(2, 64L << 30, 2)]
  [InlineData(8, 7L << 30, 2)]
  [InlineData(8, 1L << 30, 1)]
  [InlineData(0, 64L << 30, 1)]
  [InlineData(64, 1L << 40, 4)]
  public void Groups_follow_the_processors_and_the_memory_to_the_cap(
    int processors,
    long memory,
    int expected
  ) => Assert.Equal(expected, BlockLaws.GroupsFor(processors, memory));

  // Fails when the free memory is read as the memory the GC may use, which with no heap limit is
  // the machine's whole memory; under a heap limit the machine's free memory may exceed the limit.
  [Fact]
  public void Free_memory_is_below_the_machine_memory_and_above_nothing() {
    long free = BlockLaws.FreeMemoryBytes();

    Assert.InRange(free, 1, MachineMemoryBytes() - 1);
  }

  private static long MachineMemoryBytes() {
    if (System.IO.File.Exists("/proc/meminfo"))
      foreach (string line in System.IO.File.ReadLines("/proc/meminfo"))
        if (line.StartsWith("MemTotal:", StringComparison.Ordinal))
          return long.Parse(
              line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]
            ) * 1024;
    return GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
  }

  // Fails when the usable memory is the machine's free memory alone (a heap cap or a full heap
  // then leaves the groups at four), or can fall below zero.
  [Theory]
  [InlineData(46L << 30, 8L << 30, 1L << 30, 7L << 30)]
  [InlineData(46L << 30, 64L << 30, 4L << 30, 46L << 30)]
  [InlineData(5L << 30, 64L << 30, 4L << 30, 5L << 30)]
  [InlineData(46L << 30, 8L << 30, 9L << 30, 0)]
  public void Usable_memory_is_the_smaller_of_free_and_what_the_heap_may_grow_by(
    long free,
    long available,
    long heap,
    long expected
  ) =>
    Assert.Equal(expected, BlockLaws.UsableMemoryBytes(free, available, heap));

  // Fails when a cap of 8 GiB leaves four groups.
  [Fact]
  public void A_heap_cap_of_8_GiB_gives_two_groups() =>
    Assert.Equal(
      2,
      BlockLaws.GroupsFor(
        32,
        BlockLaws.UsableMemoryBytes(46L << 30, 8L << 30, 1L << 30)
      )
    );

  // Fails when the merged findings come out in group order, a group's blocktypes are dropped or run
  // twice, or a blocktype's findings depend on where its group started.
  [Fact]
  public void Clicking_on_four_worlds_gives_the_one_world_findings_in_order() {
    ExBlockDef[] defs =
    [
      .. Enumerable
        .Range(0, 8)
        .Select(i =>
          ExBlockDef.Create("test", $"throws{i}").Class("test-clickthrows")
        ),
      Names("namer", "test:token", takes: false),
      Entity("plainbox", "test-plain"),
    ];
    ExItemDef[] items = [Token];

    BlockLaws.Law one = InteractionLaw.Run(() => Hands(items, defs), "test", 1);
    BlockLaws.Law four = InteractionLaw.Run(
      () => Hands(items, defs),
      "test",
      4
    );

    Assert.True(one.Findings.Count >= 9);
    Assert.Equal(one.Findings, four.Findings);
    Assert.Equal(one.Blocks, four.Blocks);
    Assert.Equal(one.Cases, four.Cases);
  }

  // Fails when the "changed nothing" judgement compares the held collectible by reference, so that a
  // help stack another world filled into a static turns every click of a world of its own into a change.
  [Fact]
  public void Clicks_naming_a_stack_another_world_cached_are_still_judged() {
    ExBlockDef[] defs =
    [
      .. Enumerable
        .Range(0, 8)
        .Select(i =>
          ExBlockDef.Create("test", $"idle{i}").Class("test-cachedhelp")
        ),
    ];
    ExItemDef[] items = [Token];

    CachesItsHelp.Stacks = null;
    BlockLaws.Law one = InteractionLaw.Run(() => Hands(items, defs), "test", 1);
    CachesItsHelp.Stacks = null;
    BlockLaws.Law four = InteractionLaw.Run(
      () => Hands(items, defs),
      "test",
      4
    );
    CachesItsHelp.Stacks = null;

    Assert.Equal(8, one.Findings.Count);
    Assert.All(one.Findings, f => Assert.Contains("changed nothing", f));
    Assert.Equal(one.Findings, four.Findings);
  }

  // Fails when a blocktype that needs more than its sites passes silently into the next one's.
  [Fact]
  public void A_blocktype_over_its_sites_is_refused() {
    ExBlockDef wide = ExBlockDef
      .Create("test", "wide")
      .Class("test-namesanitem")
      .Attribute("names", "test:token")
      .Attribute("takes", false)
      .VariantGroup("n", [.. Enumerable.Range(0, 3000).Select(i => $"v{i}")]);

    var thrown = Assert.Throws<InvalidOperationException>(() =>
      InteractionLaw.Run(Hands([Token], wide), "test")
    );

    Assert.Contains("test:wide", thrown.Message);
  }

#if GAME_GE_1_22
  // Fails when a click holds the wrench stack another world's help named, which vanilla keeps in a
  // static, instead of the clicking world's own wrench.
  [Fact]
  public void A_wrench_named_by_another_world_still_turns_a_block()
  {
    ExBlockDef turner = ExBlockDef
      .Create("test", "turner")
      .VariantGroup("rot", "a", "b", "c")
      .Behavior("WrenchOrientable", new { baseCode = "turner-*" });
    BlockBehaviorWrenchOrientable.wrenchItems = null;
    try
    {
      TestWorld first = Hands([], turner);
      BlockBehaviorWrenchOrientable.loadWrenchItems(first.World);
      TestWorld second = Hands([], turner);

      BlockLaws.Law law = InteractionLaw.Run(second, "test");

      Assert.Empty(law.Findings);
      Assert.True(law.Cases > 0);
    }
    finally
    {
      BlockBehaviorWrenchOrientable.wrenchItems = null;
    }
  }
#endif

  // Fails when two worlds standing up at once run their blocks' OnLoaded side by side.
  [Fact]
  public void Worlds_standing_up_on_two_threads_load_their_blocks_one_at_a_time() {
    LoadsSlowly.Inside = 0;
    LoadsSlowly.MostInside = 0;
    ExBlockDef slow = ExBlockDef.Create("test", "slow").Class("test-slowload");

    System.Threading.Tasks.Parallel.For(
      0,
      2,
      new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 2 },
      _ => Stand(slow)
    );

    Assert.Equal(1, LoadsSlowly.MostInside);
  }

  // Fails when Run leaves a law's Elapsed unset or Timings drops a law.
  [Fact]
  public void Each_law_reports_the_seconds_it_took() {
    BlockLaws.Result result = BlockLaws.Run(
      "test",
      [Entity("plainbox", "test-plain")],
      Exlib,
      Prepare
    );

    Assert.All(
      result.Laws,
      l => Assert.True(l.Elapsed > TimeSpan.Zero, l.Name)
    );
    string[] lines = result.Timings().Split('\n');
    Assert.Equal(result.Laws.Count, lines.Length);
    Assert.All(
      result.Laws.Zip(lines),
      p => Assert.StartsWith($"{p.First.Name}: ", p.Second)
    );
  }

  // Fails when the neighbour law leaves the placement of a block without an entity unjudged, which
  // no other law judges, or judges one with an entity, which the info law names.
  [Fact]
  [PlantedDefect(typeof(NeighbourLaw), nameof(NeighbourLaw.Run))]
  public void A_placement_that_throws_is_named_by_the_neighbour_law_when_no_entity_is_raised() {
    BlockLaws.Result result = BlockLaws.Run(
      "test",
      [
        ExBlockDef.Create("test", "brittle").Class("test-placethrows"),
        Entity("brittlebox", "test-plain").Class("test-placethrows"),
      ],
      Exlib,
      Prepare
    );

    Assert.Equal(
      [
        (
          "info",
          "test:brittlebox placed threw InvalidOperationException: placed"
        ),
        (
          "neighbour",
          "test:brittle placed threw InvalidOperationException: placed"
        ),
      ],
      result
        .Laws.Where(l => l.Name is "info" or "neighbour")
        .SelectMany(l => l.Findings.Select(f => (l.Name, f.Split(" (")[0])))
    );
  }

  // Fails when the law stands the block's support only after placing it.
  [Fact]
  public void A_block_that_reads_its_support_is_judged_from_where_it_stands() {
    BlockLaws.Law law = NeighbourLaw.Run(
      Stand(Entity("reads", "test-support").Class("test-readssupport")),
      "test"
    );

    Assert.Empty(law.Findings);
    Assert.Equal(5, law.Cases);
  }

  // Fails when the law skips the fillers' cells, or sets a neighbour over a cell the structure
  // holds.
  [Fact]
  public void A_megablock_meets_neighbours_on_the_free_faces_of_its_fillers_too() {
    BlockLaws.Law law = NeighbourLaw.Run(
      Stand(Mega("mega", "test-mega")),
      "test"
    );

    Assert.Empty(law.Findings);
    Assert.Equal(4 * (3 + 4 + 4), law.Cases);
  }

  #endregion

  #region Network

  // Fails when the law walks from one member of a pair only.
  [Fact]
  [PlantedDefect(typeof(NetworkLaw), nameof(NetworkLaw.Run))]
  public void A_member_that_answers_a_second_asking_otherwise_is_named() {
    BlockLaws.Law law = NetworkLaw.Run(
      Stand(
        Node("accepter", "test-accepter"),
        Node("asks", "test-asksagain"),
        Node("once", "test-askedonce")
      ),
      "test"
    );

    Assert.Equal(
      [
        "test:accepter-ns test at (0, 0, 0) across its north face and test:asks-ns at (0, 0, 0): "
          + TheOtherReaches,
        "test:accepter-ns test at (0, 0, 0) across its north face and test:once-ns at (0, 0, 0): "
          + ItReaches,
        "test:accepter-nsew test at (0, 0, 0) across its east face and test:asks-nsew at "
          + "(0, 0, 0): "
          + TheOtherReaches,
        "test:accepter-nsew test at (0, 0, 0) across its east face and test:once-nsew at "
          + "(0, 0, 0): "
          + ItReaches,
        "test:asks-ns test at (0, 0, 0) across its north face and test:asks-ns at (0, 0, 0): "
          + TheOtherReaches,
        "test:asks-ns test at (0, 0, 0) across its north face and test:once-ns at (0, 0, 0): "
          + TheOtherReaches,
        "test:asks-nsew test at (0, 0, 0) across its east face and test:asks-nsew at (0, 0, 0): "
          + TheOtherReaches,
        "test:asks-nsew test at (0, 0, 0) across its east face and test:once-nsew at (0, 0, 0): "
          + TheOtherReaches,
      ],
      law.Findings
    );
  }

  private const string ItReaches =
    "its walk reaches the other, the other's does not reach it";

  private const string TheOtherReaches =
    "the other's walk reaches it, its own does not reach the other";

  // Fails when the law stops catching a placement or a walk that throws.
  [Fact]
  public void A_member_whose_placement_or_walk_throws_is_named() {
    BlockLaws.Law law = NetworkLaw.Run(
      Stand(
        Node("accepter", "test-accepter"),
        Node("askthrows", "test-askthrows"),
        Node("initthrows", "test-accepter").EntityClass("test-initthrows")
      ),
      "test"
    );

    string[] heads = [.. law.Findings.Select(f => f[..f.IndexOf(" (at ")])];
    Assert.Equal(
      [
        "test:initthrows-ns placed threw InvalidOperationException: initialised",
        "test:initthrows-nsew placed threw InvalidOperationException: initialised",
      ],
      heads.Where(f => f.Contains(" placed threw "))
    );
    Assert.Equal(
      12,
      heads.Count(f =>
        f.Contains("test:askthrows-")
        && f.EndsWith(": the walk threw InvalidOperationException: asked")
      )
    );
    Assert.Equal(14, heads.Length);
  }

  // Fails when the law stands a pair whose second structure overlaps the first. Each port of
  // "ported" faces its own principal, so every pair it makes overlaps; the accepter's pairs stand.
  [Fact]
  public void A_pair_whose_structures_would_overlap_is_skipped() {
    BlockLaws.Law law = NetworkLaw.Run(
      Stand(
          ExBlockDef
            .Create("test", "ported")
            .Class("test-mega")
            .SideVariant()
            .FillerOffsets([
              new(-1, 0, 0, Behaviors: [Member("east")]),
              new(1, 0, 0, Behaviors: [Member("west")]),
            ]),
          Node("accepter", "test-accepter")
        )
        .RegisterNetwork("test", system => new TestNetwork(system)),
      "test"
    );

    Assert.Empty(law.Findings);
    Assert.Equal(2, law.Blocks);
    Assert.Equal(4, law.Cases);
  }

  // Fails when JoinsAcross asks only the walk's source whether it accepts the other,
  // or the law counts a pair that does not join: each kind's own pairs join, four faces each.
  [Fact]
  [PlantedDefect(typeof(NetworkLaw), nameof(NetworkLaw.Run))]
  public void A_refusal_from_one_side_keeps_the_pair_apart_from_both() {
    BlockLaws.Law law = NetworkLaw.Run(
      Stand(Node("accepter", "test-accepter"), Node("refuser", "test-refuser")),
      "test"
    );

    Assert.Empty(law.Findings);
    Assert.Equal(2, law.Blocks);
    Assert.Equal(4 * 2, law.Cases);
  }

  // Fails when the law counts no pair a port couples to: the accepter's south face couples to
  // the port's north.
  [Fact]
  [PlantedDefect(typeof(NetworkLaw), nameof(NetworkLaw.RunPorts))]
  public void A_port_face_a_member_couples_to_is_one_pair() {
    BlockLaws.Law law = NetworkLaw.RunPorts(
      Stand(Ported("port", "n"), Node("accepter", "test-accepter")),
      "test"
    );

    Assert.Equal("network port", law.Name);
    Assert.Empty(law.Findings);
    Assert.Equal(1, law.Blocks);
    Assert.Equal(1, law.Cases);
  }

  // Fails when the law takes a port's faces without asking the port through HasConnectorAt.
  [Fact]
  [PlantedDefect(typeof(NetworkLaw), nameof(NetworkLaw.RunPorts))]
  public void A_port_with_no_connector_couples_to_nothing() {
    BlockLaws.Law law = NetworkLaw.RunPorts(
      Stand(Ported("sealed", ""), Node("accepter", "test-accepter")),
      "test"
    );

    Assert.Empty(law.Findings);
    Assert.Equal(1, law.Blocks);
    Assert.Equal(0, law.Cases);
  }

  // Fails when a port face no member couples to passes unnamed: no member faces down.
  [Fact]
  [PlantedDefect(typeof(NetworkLaw), nameof(NetworkLaw.RunPorts))]
  public void A_port_face_no_member_couples_to_is_named() {
    BlockLaws.Law law = NetworkLaw.RunPorts(
      Stand(Ported("up", "nu"), Node("accepter", "test-accepter")),
      "test"
    );

    Assert.Equal(
      ["test:up test port on its up face: no member couples to it"],
      law.Findings
    );
    Assert.Equal(1, law.Cases);
  }

  // Fails when the law counts a pair the member's walk does not reach: the refuser's south face
  // stays apart from the port, the accepter's couples.
  [Fact]
  [PlantedDefect(typeof(NetworkLaw), nameof(NetworkLaw.RunPorts))]
  public void A_member_that_refuses_a_port_is_no_pair() {
    BlockLaws.Law law = NetworkLaw.RunPorts(
      Stand(
        Ported("port", "n"),
        Node("accepter", "test-accepter"),
        Node("refuses", "test-refusesports")
      ),
      "test"
    );

    Assert.Empty(law.Findings);
    Assert.Equal(1, law.Cases);
  }

  // Fails when the law stops catching a port's placement or a walk to a port that throws.
  [Fact]
  public void A_port_whose_placement_or_walk_throws_is_named() {
    BlockLaws.Law law = NetworkLaw.RunPorts(
      Stand(
        Ported("initthrows", "n").EntityClass("test-initthrows"),
        Ported("port", "n"),
        Node("askthrows", "test-askthrows")
      ),
      "test"
    );

    Assert.Equal(
      [
        "test:initthrows placed threw InvalidOperationException: initialised",
        "test:port test port on its north face and test:askthrows-ns at (0, 0, 0): the walk "
          + "threw InvalidOperationException: asked",
        "test:port test port on its north face: no member couples to it",
      ],
      law.Findings.Select(f => f.Split(" (at ")[0])
    );
    Assert.Equal(2, law.Blocks);
  }

  // Fails when a block whose entity's membership answers for its cell is judged as a port.
  [Fact]
  [PlantedDefect(typeof(NetworkLaw), nameof(NetworkLaw.RunPorts))]
  public void A_port_whose_entity_joins_for_its_cell_declares_no_port_face() {
    BlockLaws.Law law = NetworkLaw.RunPorts(
      Stand(
          Ported("joined", "n")
            .EntityClass("test-plain")
            .EntityBehavior(
              EntityRegistry.KeyFor("exlib", typeof(BEBehaviorNetworkMember)),
              new JObject { ["networkType"] = "test" }
            ),
          Node("accepter", "test-accepter")
        )
        .RegisterNetwork("test", system => new TestNetwork(system)),
      "test"
    );

    Assert.Empty(law.Findings);
    Assert.Equal(1, law.Blocks);
    Assert.Equal(0, law.Cases);
  }

  // Fails when a port that is also a structure's member partners another port: each side's north
  // and south faces couple to the accepter only, never to the mega's own opposite face.
  [Fact]
  [PlantedDefect(typeof(NetworkLaw), nameof(NetworkLaw.RunPorts))]
  public void A_port_is_no_partner_of_a_port() {
    BlockLaws.Law law = NetworkLaw.RunPorts(
      Stand(
          ExBlockDef
            .Create("test", "portedmega")
            .Class("test-portedmega")
            .SideVariant()
            .FillerOffsets([new(0, 1, 0, Behaviors: [Member("up")])]),
          Node("accepter", "test-accepter")
        )
        .RegisterNetwork("test", system => new TestNetwork(system)),
      "test"
    );

    Assert.Empty(law.Findings);
    Assert.Equal(1, law.Blocks);
    Assert.Equal(4 * 2, law.Cases);
  }

  #endregion

  #region Interaction

  // Fails when a taken click with a named item is not judged for what it changed.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_click_its_help_names_that_changes_nothing_is_named() {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [Token],
        Names("idle", "test:token", takes: true),
        Names("spends", "test:token", takes: true, spends: true)
      ),
      "test"
    );

    Assert.Equal(2, law.Blocks);
    Assert.Equal(
      [
        "test:idle clicked on its cell with test:token, which its help names for "
          + "\"test:use\", and the click changed nothing",
      ],
      law.Findings
    );
  }

  // Fails when a click the block declines is not handed to the held item, as the engine hands it,
  // or when a click both decline passes.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_click_the_block_and_the_item_both_refuse_is_named() {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [Token, ExItemDef.Create("test", "lights").Class("test-lights")],
        Names("refuses", "test:token", takes: false),
        Names("lit", "test:lights", takes: false)
      ),
      "test"
    );

    Assert.Equal(
      [
        "test:refuses clicked on its cell with test:token, which its help names for "
          + "\"test:use\", and the click was refused",
      ],
      law.Findings
    );
  }

  // Fails when the held item's step and stop run on the collectible the hand held before the
  // start rather than the one it holds after.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_held_item_the_start_swaps_is_stepped_as_what_the_hand_now_holds() {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [Token, ExItemDef.Create("test", "spent").Class("test-spent")],
        Names("pours", "test:spent", takes: false)
      ),
      "test"
    );

    Assert.Equal(2, law.Cases);
    Assert.Empty(law.Findings);
  }

  // Fails when the keys a help line names are not held for its click.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_click_is_made_with_the_keys_its_help_names() {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [Token],
        Names("sneaks", "test:token", takes: true, spends: true)
          .Attribute("keys", "sneak")
      ),
      "test"
    );

    Assert.Equal(2, law.Cases);
    Assert.Empty(law.Findings);
  }

  // Fails when a help line naming sneak with a block in hand passes although the client places that
  // block instead of reaching the clicked one.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_sneak_click_with_a_placeable_block_is_refused() {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [],
        ExBlockDef.Create("test", "stone").Class("test-places"),
        Names("sneaks", "test:stone", takes: true, spends: true)
          .Attribute("keys", "sneak")
      ),
      "test"
    );

    Assert.Equal(
      [
        "test:sneaks clicked on its cell with test:stone and sneak held, which its help names for "
          + "\"test:use\", and the click was refused",
      ],
      law.Findings
    );
  }

  // Fails when the other items a help lists under the same action are not carried beside the
  // hand.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void Items_listed_together_are_carried_together() {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [Token, Nail],
        ExBlockDef.Create("test", "together").Class("test-namestwo")
      ),
      "test"
    );

    Assert.Equal(3, law.Cases);
    Assert.Empty(law.Findings);
  }

  // Fails when the empty-hand click is dropped, or a throwing click passes.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_click_that_throws_is_named() {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands([], ExBlockDef.Create("test", "throws").Class("test-clickthrows")),
      "test"
    );

    Assert.Equal(
      [
        "test:throws clicked on its cell with an empty hand threw "
          + "InvalidOperationException: clicked",
      ],
      law.Findings.Select(f => f.Split(" (")[0])
    );
  }

  // Fails when the stack placed from carries its position, the entity's cell is not read after
  // the placement or the reload, or the spawn skips the entity's own OnBlockPlaced.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void An_entity_placed_from_a_stack_or_reloaded_off_its_cell_is_named() {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [],
        Entity("moves", "test-readsstack"),
        Entity("stays", "test-keepscell"),
        Entity("loadmoves", "test-loadmoves")
      ),
      "test"
    );

    Assert.Equal(2, law.Findings.Count);
    Assert.StartsWith(
      "test:loadmoves reloaded left its block entity at ",
      law.Findings[0]
    );
    Assert.Equal(
      "test:moves placed left its block entity at 0, 0, 0, not at its cell",
      law.Findings[1]
    );
  }

  // Fails when the carried item is not the one whose variant agrees with the hand's, as a stage
  // storing a metal takes one metal throughout.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void The_item_carried_beside_the_hand_agrees_with_its_variant() {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [
          ExItemDef.Create("test", "plate").VariantGroup("metal", "a", "b"),
          ExItemDef.Create("test", "rivet").VariantGroup("metal", "a", "b"),
        ],
        ExBlockDef.Create("test", "pair").Class("test-pair")
      ),
      "test"
    );

    Assert.Equal(5, law.Cases);
    Assert.Empty(law.Findings);
  }

  // Fails when the hand laws' worlds start no block reinforcement system, which vanilla's lockable
  // blocks ask on every click.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_lockable_block_is_clicked_in_a_world_with_reinforcement() {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands([], ExBlockDef.Create("test", "locked").Behavior("Lockable")),
      "test"
    );

    Assert.Equal(1, law.Cases);
    Assert.Empty(law.Findings);
  }

  // Fails when the hand laws' worlds leave out the vanilla tools, vessels and role materials the
  // family's help names, or the coals a coke oven takes.
  [Fact]
  public void The_hand_laws_world_holds_vanilla_tools_vessels_and_role_materials() {
    TestWorld world = Hands([]);

    Assert.NotNull(
      world.World.GetItem(new AssetLocation("game:wrench-copper"))
    );
    Assert.NotNull(
      world.World.GetItem(new AssetLocation("game:chisel-copper"))
    );
    Assert.NotNull(world.World.GetItem(new AssetLocation("game:clay-fire")));
    Assert.NotNull(
      world.World.GetBlock(new AssetLocation("game:torch-basic-lit-up"))
    );
#if GAME_GE_1_21
    Assert.NotNull(
      world.World.GetBlock(new AssetLocation("game:crucible-blue-smelted"))
    );
#else
    Assert.NotNull(
      world.World.GetBlock(new AssetLocation("game:crucible-smelted"))
    );
#endif
    Assert.NotNull(world.World.GetItem(new AssetLocation("game:crushed-iron")));
    Assert.NotNull(world.World.GetItem(new AssetLocation("game:lime")));
    Assert.NotNull(world.World.GetItem(new AssetLocation("game:coke")));
    Assert.NotNull(
      world.World.GetItem(new AssetLocation("game:ore-bituminouscoal"))
    );
    Assert.NotNull(
      world.World.GetItem(new AssetLocation("game:ore-anthracite"))
    );
    Assert.NotNull(
      world.World.GetItem(new AssetLocation("game:metalbit-steel"))
    );
  }

#if GAME_GE_1_22
  // Fails when a construction's ingredients get no stand-ins, or a wildcard's stand-ins carry no
  // variant under the key the stage stores, which the next stage's ingredient then names.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_construction_is_paid_with_stand_ins_for_its_ingredients()
  {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [],
        ExBlockDef
          .Create("test", "frame")
          .Class("ExFilledMegastructure")
          .FillerOffsets(TwoCells)
          .EntityClass("test-plain")
          .Behavior("BlockEntityInteract")
          .Construction(c =>
            c.Stage(s => s.Require("test:peg", 1))
              .Stage(s => s.RequireMetalPlate("test", 2))
              .Stage(s => s.RequireMetalPlate("test", 1))
          )
      ),
      "test"
    );

    Assert.Equal(1, law.Blocks);
    Assert.Empty(law.Findings);
    Assert.Equal(9, law.Cases);
  }

  // Fails when a hold-to-build click holds the tool with no materials in the hotbar, or a plain click
  // on a tool stage is judged, which the stage refuses.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_tool_stage_is_paid_by_holding_its_tool_with_its_materials_in_the_hotbar()
  {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [ExItemDef.Create("test", "chisel")],
        ExBlockDef
          .Create("test", "tooled")
          .Class("ExFilledMegastructure")
          .FillerOffsets(TwoCells)
          .EntityClass("test-plain")
          .Behavior("BlockEntityInteract")
          .Construction(c =>
            c.Stage(s => s.Require("test:peg", 1))
              .Stage(s => s.Tool("test:chisel").Require("test:peg", 2))
          )
      ),
      "test"
    );

    Assert.Equal(1, law.Blocks);
    Assert.Empty(law.Findings);
  }

  // Fails when a hold-to-build click leaves the off hand empty, which a chisel stage refuses for want
  // of its hammer.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_chisel_stage_is_paid_with_its_hammer_in_the_off_hand()
  {
    TestWorld world = Hands(
      [
        ExItemDef.Create("test", "chisel"),
        ExItemDef.Create("test", "hammer").StorageFlags(256),
      ],
      ExBlockDef
        .Create("test", "chiseled")
        .Class("ExFilledMegastructure")
        .FillerOffsets(TwoCells)
        .EntityClass("test-plain")
        .Behavior("BlockEntityInteract")
        .Construction(c =>
          c.Stage(s => s.Require("test:peg", 1))
            .Stage(s => s.Tool("test:chisel").Require("test:peg", 2))
        )
    );
    world.World.GetItem(new AssetLocation("test:chisel")).Tool =
      EnumTool.Chisel;
    world.World.GetItem(new AssetLocation("test:hammer")).Tool =
      EnumTool.Hammer;

    BlockLaws.Law law = InteractionLaw.Run(world, "test");

    Assert.Equal(1, law.Blocks);
    Assert.Empty(law.Findings);
  }

  // Fails when a click aimed at a control box lands on the cell the help was read at instead of the
  // cell the step is judged on, which leaves the judged block unchanged.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_control_box_click_lands_on_the_judged_step()
  {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [ExItemDef.Create("test", "token")],
        ExBlockDef
          .Create("test", "wheelcounts")
          .Class("test-controlboxes")
          .EntityClass("test-controlcount")
          .Attribute("wheel", "test:token")
          .Attribute("counts", true)
      ),
      "test"
    );

    Assert.Empty(law.Findings);
  }

  // Fails when a help line on the top face hides the lines a control box shows, which leaves the
  // box's click unmade.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_top_face_line_does_not_hide_a_control_boxs_line()
  {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [ExItemDef.Create("test", "token")],
        ExBlockDef
          .Create("test", "bodyandwheel")
          .Class("test-controlboxes")
          .Attribute("top", "test:wrench")
          .Attribute("wheel", "test:token")
      ),
      "test"
    );

    Assert.Empty(law.Findings);
    Assert.Equal(2, law.Cases);
  }

  // Fails when the search stops at the first box that shows a line, which leaves the other box's
  // click unmade.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void Every_control_boxs_help_is_read()
  {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [ExItemDef.Create("test", "token"), ExItemDef.Create("test", "nail")],
        ExBlockDef
          .Create("test", "twocontrols")
          .Class("test-controlboxes")
          .Attribute("wheel", "test:token")
          .Attribute("lever", "test:nail")
      ),
      "test"
    );

    Assert.Empty(law.Findings);
    Assert.Equal(3, law.Cases);
  }

  // Fails when a click's identity leaves out its control box, which drops the empty-hand click on
  // the box for the plain empty-hand click on the cell.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void An_empty_hand_line_on_a_control_box_is_clicked_on_the_box()
  {
    ControlBoxes.Hits.Clear();
    InteractionLaw.Run(
      Hands(
        [],
        ExBlockDef
          .Create("test", "emptywheel")
          .Class("test-controlboxes")
          .Attribute("wheel", "")
      ),
      "test"
    );

    Assert.True(
      ControlBoxes.Hits.TryGetValue("emptywheel:wheel", out int hits)
        && hits > 0
    );
  }
#endif

  // Fails when the law places a block the game never sets, as it does a vessel stored on the
  // ground.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_block_the_game_never_places_is_not_clicked() {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [],
        ExBlockDef
          .Create("test", "vessel")
          .Class("test-clickthrows")
          .Behavior("Unplaceable")
      ),
      "test"
    );

    Assert.Equal(1, law.Blocks);
    Assert.Equal(0, law.Cases);
  }

  // Fails when the audit line the engine writes for every stack a player takes is read as a
  // fault.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void An_audited_click_is_no_fault() {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [Token],
        Names("audits", "test:token", takes: true, spends: true)
          .Attribute("audits", true)
      ),
      "test"
    );

    Assert.Empty(law.Findings);
  }

  // Fails when a help line carrying items and a ShouldApply, which the engine ignores there, is not
  // named.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.Run))]
  public void A_line_with_items_and_a_should_apply_is_named() {
    BlockLaws.Law law = InteractionLaw.Run(
      Hands(
        [Token],
        Names("gated", "test:token", takes: true, spends: true)
          .Attribute("gated", true)
      ),
      "test"
    );

    Assert.Equal(
      [
        "test:gated help on its cell for \"test:use\" carries items and a ShouldApply, "
          + "which the engine ignores on a line with items",
      ],
      law.Findings
    );
  }

  // Fails when the formed pass clicks only the anchor or the stand-ins too, forms every facing, skips
  // the filled cells' entities, stops a structure at its first finding, or names no block clicked.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.RunFormed))]
  public void A_cell_that_answers_only_in_a_formed_structure_is_clicked_there() {
    ExBlockDef[] defs =
    [
      Feeds("feeder", "test-holder"),
      Feeds("deadfeeder", "test-holder", dead: true),
      Structure("fed", "test-sideframe", "test:feeder"),
      Structure("starved", "test-sideframe", "test:deadfeeder"),
    ];

    BlockLaws.Law alone = InteractionLaw.Run(Hands([Token], defs), "test");
    BlockLaws.Law law = InteractionLaw.RunFormed(Hands([Token], defs), "test");

    Assert.Empty(alone.Findings);
    Assert.Equal(2, law.Blocks);
    Assert.Equal(10, law.Cases);
    Assert.Equal(
      [
        "test:starved-n formed clicked on its cell at (1, 0, 0), test:deadfeeder, with "
          + "test:token, which its help names for \"test:feed\", and the click changed nothing",
        "test:starved-n formed clicked on its cell at (-1, 1, 2), test:deadfeeder, with "
          + "test:token, which its help names for \"test:feed\", and the click changed nothing",
      ],
      law.Findings
    );
  }

  // Fails when the formed pass counts a blocktype once however many of its structures formed, or
  // names no structure it formed.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.RunFormed))]
  public void Each_structure_a_blocktype_forms_is_counted_and_named() {
    BlockLaws.Law law = InteractionLaw.RunFormed(
      Hands([Token], [.. Tiered()]),
      "test"
    );

    Assert.Empty(law.Findings);
    Assert.Equal(2, law.Blocks);
    Assert.Equal("structures", law.Unit);
    Assert.Equal(
      [
        "test:tiered-n-a formed, 5 click(s)",
        "test:tiered-n-b formed, 5 click(s)",
      ],
      law.Structures
    );
    Assert.Equal(10, law.Cases);
  }

  // Fails when the formed pass leaves a structure's blocks or entities in the world once its clicks
  // are done (Free removed from RunFormed).
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.RunFormed))]
  public void The_formed_pass_frees_each_structure_it_stood() {
    using TestWorld world = Hands([Token], [.. Tiered()]);

    BlockLaws.Law law = InteractionLaw.RunFormed(world, "test");

    Assert.Equal(10, law.Cases);
    Assert.Empty(world.SolidBlocks);
    Assert.Empty(world.BlockEntities);
  }

  // Fails when calls stay recorded on the world's accessor or its player (Free without ForgetCalls).
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.RunFormed))]
  public void The_formed_pass_leaves_no_call_recorded() {
    using TestWorld world = Hands([Token], [.. Tiered()]);

    BlockLaws.Law law = InteractionLaw.RunFormed(world, "test");

    Assert.Equal(10, law.Cases);
    Assert.Empty(world.Accessor.ReceivedCalls());
    Assert.Empty(world.World.PlayerByUid("user").ReceivedCalls());
  }

  // Fails when the formed pass stands its structure with its placements unjudged, so a filled
  // cell whose placement throws leaves the structure unformed and nothing said.
  [Fact]
  [PlantedDefect(typeof(InteractionLaw), nameof(InteractionLaw.RunFormed))]
  public void A_filled_cell_whose_placement_throws_is_named_by_the_formed_pass() {
    ExBlockDef[] defs =
    [
      ExBlockDef.Create("test", "brittle").Class("test-placethrows"),
      Structure("cracked", "test-sideframe", "test:brittle"),
    ];

    BlockLaws.Law rigged = MultiblockLaw.Run(Stand(defs), "test");
    BlockLaws.Law law = InteractionLaw.RunFormed(Hands([Token], defs), "test");

    Assert.Empty(rigged.Findings);
    Assert.Equal(0, law.Blocks);
    Assert.Empty(law.Structures);
    Assert.Equal(
      ["test:brittle placed threw InvalidOperationException: placed"],
      law.Findings.Select(f => f.Split(" (")[0])
    );
  }

  private static IEnumerable<ExBlockDef> Tiered() =>
    [
      Feeds("feeder", "test-holder"),
      Structure("tiered", "test-sideframe", "test:feeder")
        .VariantGroup("tier", "a", "b"),
    ];

  #endregion

  #region Container

  // Fails when the reload count or the break drops are not compared with what the entity held,
  // or a click that hands a stack over is not read as accepting it.
  [Fact]
  [PlantedDefect(typeof(ContainerLaw), nameof(ContainerLaw.Run))]
  public void A_stack_accepted_and_lost_on_a_reload_or_a_break_is_named() {
    BlockLaws.Law law = ContainerLaw.Run(
      Hands(
        [Token],
        Holds("holds", "test-holder", "test-holderblock"),
        Holds("forgets", "test-forgetsheld", "test-holderblock"),
        Holds("keepsnothing", "test-holder", "test-namesanitem")
      ),
      "test"
    );

    Assert.Equal(3, law.Blocks);
    Assert.Equal(3, law.Cases);
    Assert.Equal(
      [
        "test:forgets held 1 test:token clicked on its cell with test:token, and 0 after "
          + "the reload",
        "test:keepsnothing held 1 test:token clicked on its cell with test:token, and "
          + "broken dropped 0",
      ],
      law.Findings
    );
  }

  // Fails when an entity with an inventory is offered nothing when its clicks accept nothing, or
  // the stacks its inventory holds inside its tree are not counted.
  [Fact]
  [PlantedDefect(typeof(ContainerLaw), nameof(ContainerLaw.Run))]
  public void An_inventory_is_offered_stacks_its_clicks_do_not_name() {
    BlockLaws.Law law = ContainerLaw.Run(
      Hands(
        [Token],
        Entity("shelf", "test-shelf"),
        Entity("sheds", "test-shedsnothing")
      ),
      "test"
    );

    Assert.Equal(2, law.Cases);
    Assert.Equal(
      [
        "test:sheds held 1 game:chisel-bismuthbronze put into its inventory, and broken "
          + "dropped 0",
      ],
      law.Findings
    );
  }

  // Fails when the palette an inventory is offered is left in registry order, so the item a
  // finding names follows the order the items were registered in.
  [Fact]
  [PlantedDefect(typeof(ContainerLaw), nameof(ContainerLaw.Run))]
  public void The_item_a_finding_names_does_not_depend_on_registration_order() {
    ExItemDef first = ExItemDef.Create("aaa", "first");
    ExItemDef second = ExItemDef.Create("aaa", "second");

    string[] Findings(params ExItemDef[] items) =>
      [
        .. ContainerLaw
          .Run(Hands(items, Entity("sheds", "test-shedsnothing")), "test")
          .Findings,
      ];

    string[] forward = Findings(first, second);

    Assert.Equal(
      [
        "test:sheds held 1 aaa:first put into its inventory, and broken "
          + "dropped 0",
      ],
      forward
    );
    Assert.Equal(forward, Findings(second, first));
  }

  // Fails when the formed pass follows a stack at the anchor rather than the cell that took it,
  // skips the cells' entities, or stops reading the reload count.
  [Fact]
  [PlantedDefect(typeof(ContainerLaw), nameof(ContainerLaw.RunFormed))]
  public void A_stack_a_formed_cell_accepts_and_loses_on_a_reload_is_named() {
    BlockLaws.Law law = ContainerLaw.RunFormed(
      Hands(
        [Token],
        Feeds("feeder", "test-holder"),
        Feeds("forgetful", "test-forgetsheld"),
        Structure("kept", "test-sideframe", "test:feeder"),
        Structure("lost", "test-sideframe", "test:forgetful")
      ),
      "test"
    );

    Assert.Equal(2, law.Blocks);
    Assert.Equal(4, law.Cases);
    Assert.Equal(
      [
        "test:lost-n formed, test:forgetful on its cell at (1, 0, 0), held 1 test:token "
          + "clicked on its cell with test:token, and 0 after the reload",
        "test:lost-n formed, test:forgetful on its cell at (-1, 1, 2), held 1 test:token "
          + "clicked on its cell with test:token, and 0 after the reload",
      ],
      law.Findings
    );
  }

  // Fails when the formed container pass counts a blocktype once however many of its structures
  // took a stack, or names no structure it formed.
  [Fact]
  [PlantedDefect(typeof(ContainerLaw), nameof(ContainerLaw.RunFormed))]
  public void Each_structure_a_blocktype_forms_is_counted_and_named_by_the_container_pass() {
    BlockLaws.Law law = ContainerLaw.RunFormed(
      Hands([Token], [.. Tiered()]),
      "test"
    );

    Assert.Empty(law.Findings);
    Assert.Equal(2, law.Blocks);
    Assert.Equal("structures", law.Unit);
    Assert.Equal(
      [
        "test:tiered-n-a formed, 2 cell(s) accepted a stack: test:feeder on its cell at "
          + "(1, 0, 0); test:feeder on its cell at (-1, 1, 2)",
        "test:tiered-n-b formed, 2 cell(s) accepted a stack: test:feeder on its cell at "
          + "(1, 0, 0); test:feeder on its cell at (-1, 1, 2)",
      ],
      law.Structures
    );
    Assert.Equal(4, law.Cases);
  }

  // Fails when the formed container pass stands its structure with its placements unjudged.
  [Fact]
  [PlantedDefect(typeof(ContainerLaw), nameof(ContainerLaw.RunFormed))]
  public void A_filled_cell_whose_placement_throws_is_named_by_the_formed_container_pass() {
    BlockLaws.Law law = ContainerLaw.RunFormed(
      Hands(
        [Token],
        ExBlockDef.Create("test", "brittle").Class("test-placethrows"),
        Structure("cracked", "test-sideframe", "test:brittle")
      ),
      "test"
    );

    Assert.Equal(0, law.Blocks);
    Assert.Equal(
      ["test:brittle placed threw InvalidOperationException: placed"],
      law.Findings.Select(f => f.Split(" (")[0])
    );
  }

  #endregion

  #region Every law

  // Fails when Stand leaves vanilla's per-thread room accessor (1.21 and later) bound to an earlier
  // world, so rooms in this one are walked over the earlier world's cells.
  [Fact]
  public void A_stood_world_walks_its_rooms_over_its_own_cells() {
    var at = new BlockPos(64, 64, 64);
    TestWorld earlier = Stand(Wall);
    earlier
      .Api.ModLoader.GetModSystem<Vintagestory.GameContent.RoomRegistry>()
      .GetRoomForPosition(at);
    TestWorld world = Stand(Wall);
    world.Accessor.SetBlock(
      world.World.GetBlock(new AssetLocation("test:wall")).BlockId,
      at
    );

    var rooms =
      world.Api.ModLoader.GetModSystem<Vintagestory.GameContent.RoomRegistry>()!;

    rooms.GetRoomForPosition(at);

#if GAME_GE_1_21
    var walked = (IBlockAccessor)
      typeof(Vintagestory.GameContent.RoomRegistry)
        .GetField(
          "blockAccessor",
          System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Static
        )!
        .GetValue(null)!;
#else
    var walked = (IBlockAccessor)
      typeof(Vintagestory.GameContent.RoomRegistry)
        .GetField(
          "blockAccess",
          System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance
        )!
        .GetValue(rooms)!;
#endif
    Assert.Equal("test:wall", walked.GetBlock(at).Code.ToString());
  }

  // Fails when Run drops a law, or hands a law another domain's blocks.
  [Fact]
  [PlantedDefect(typeof(BlockLaws), nameof(BlockLaws.Run))]
  public void Run_reports_each_law_over_the_blocks_of_its_domain() {
    BlockLaws.Result result = BlockLaws.Run(
      "test",
      [
        Wall,
        Turns("halfturn", "north", "east"),
        Mega("breakonly", "test-breakonly"),
        Structure("turned", "test-turnedframe"),
        ExBlockDef
          .Create("other", "halfturn")
          .VariantGroup("side", "north")
          .Behavior("HorizontalOrientable"),
      ],
      Exlib,
      Prepare
    );

    Assert.Contains(
      result[PlacementLaw.Name].Findings,
      f => f.StartsWith("test:halfturn-north", StringComparison.Ordinal)
    );
    Assert.DoesNotContain(
      result[PlacementLaw.Name].Findings,
      f => f.StartsWith("other:", StringComparison.Ordinal)
    );
    Assert.Contains(
      result[MegablockLaw.Name].Findings,
      f => f.StartsWith("test:breakonly-n", StringComparison.Ordinal)
    );
    Assert.Contains(
      result[MultiblockLaw.Name].Findings,
      f => f.StartsWith("test:turned-n", StringComparison.Ordinal)
    );
    Assert.All(
      result.Laws,
      l => Assert.True(l.Elapsed > TimeSpan.Zero, l.Name)
    );
#if GAME_GE_1_22
    Assert.Equal(
      [
        "placement",
        "break",
        "occupied",
        "multiblock",
        "megablock",
        "port ring",
        "draw",
        "drive",
        "control",
        "box purpose",
        "empty cell",
        "help",
        "readings",
        "info",
        "status",
        "name",
        "reload",
        "neighbour",
        "network",
        "network port",
        "interaction",
        "container",
        "formed interaction",
        "formed container",
      ],
      result.Laws.Select(l => l.Name)
    );
#else
    Assert.Equal(
      [
        "placement",
        "occupied",
        "multiblock",
        "megablock",
        "port ring",
        "info",
        "status",
        "name",
        "reload",
        "neighbour",
        "network",
        "network port",
        "interaction",
        "container",
        "formed interaction",
        "formed container",
      ],
      result.Laws.Select(l => l.Name)
    );
#endif
  }

  // Fails when Run ignores the names in only and runs every law, or lets an unknown name through.
  [Fact]
  [PlantedDefect(typeof(BlockLaws), nameof(BlockLaws.Run))]
  public void Run_with_only_runs_the_named_laws_and_rejects_an_unknown_one() {
#if GAME_GE_1_22
    BlockLaws.Result result = BlockLaws.Run(
      "test",
      [Wall],
      Exlib,
      Prepare,
      1,
      ["control"]
    );

    Assert.Equal(["control"], result.Laws.Select(l => l.Name));

    ArgumentException thrown = Assert.Throws<ArgumentException>(() =>
      BlockLaws.Run("test", [Wall], Exlib, Prepare, 1, ["nonesuch"])
    );
    Assert.Contains("'nonesuch'", thrown.Message, StringComparison.Ordinal);
    Assert.Contains("placement", thrown.Message, StringComparison.Ordinal);
#else
    BlockLaws.Result result = BlockLaws.Run(
      "test",
      [Wall],
      Exlib,
      Prepare,
      1,
      ["info"]
    );

    Assert.Equal(["info"], result.Laws.Select(l => l.Name));
    Assert.Throws<ArgumentException>(() =>
      BlockLaws.Run("test", [Wall], Exlib, Prepare, 1, ["nonesuch"])
    );
#endif
  }

  #endregion

  #region Fixtures

  private sealed class BreakOnlyCleanup : BlockFilledMegastructure {
    public override void OnBlockBroken(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer byPlayer,
      float dropQuantityMultiplier = 1f
    ) {
      StructureFillers.RemoveFillers(
        world,
        pos,
        StructureFillers.FootprintCells(
          this,
          pos,
          ExOrientation.AngleFromSide(Variant["side"])
        )
      );
      base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
    }

    public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos) =>
      world.BlockAccessor.RemoveBlockEntity(pos);
  }

  private sealed class NorthFillers : BlockFilledMegastructure {
    protected override List<FillerCell> ReservedCells(
      IWorldAccessor world,
      BlockPos pos
    ) => StructureFillers.FootprintCells(this, pos, 0);
  }

  private sealed class ShortFillers : BlockFilledMegastructure {
    protected override List<FillerCell> ReservedCells(
      IWorldAccessor world,
      BlockPos pos
    ) => [.. FootprintCells(pos).Take(1)];
  }

  private sealed class DropsAFiller : BlockFilledMegastructure {
    public override void OnBlockBroken(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer byPlayer,
      float dropQuantityMultiplier = 1f
    ) {
      world.SpawnItemEntity(
        new ItemStack(world.GetBlock(StructureFillers.FillerCode)),
        pos.ToVec3d()
      );
      base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
    }
  }

  private class SideFrame : BlockEntityMultiblockStructure {
    protected virtual int Offset => 0;

    protected override void UpdateStructureRotation() {
      if (Block != null)
        SetStructureAngle(
          ExOrientation.AngleFromSide(Block.Variant["side"]),
          Offset
        );
    }

    protected override string GetIncompleteMessage(int missingCount) =>
      $"missing {missingCount}";

    protected override string GetCompleteMessage() => "complete";
  }

  private sealed class TurnedFrame : SideFrame {
    protected override int Offset => 180;
  }

  private sealed class FixedFrame : SideFrame {
    protected override void UpdateStructureRotation() {
      if (Block != null)
        SetStructureAngle(0);
    }
  }

  private sealed class PlainBe : BlockEntity { }

  private sealed class PlacesAWall : Block {
    public override bool TryPlaceBlock(
      IWorldAccessor world,
      IPlayer byPlayer,
      ItemStack itemstack,
      BlockSelection blockSel,
      ref string failureCode
    ) {
      world.BlockAccessor.SetBlock(
        world.GetBlock(new AssetLocation("test:wall")).BlockId,
        blockSel.Position
      );
      return true;
    }
  }

  private sealed class PlacesKindB : Block {
    public override bool TryPlaceBlock(
      IWorldAccessor world,
      IPlayer byPlayer,
      ItemStack itemstack,
      BlockSelection blockSel,
      ref string failureCode
    ) {
      world.BlockAccessor.SetBlock(
        world.GetBlock(CodeWithVariant("kind", "b")).BlockId,
        blockSel.Position
      );
      return true;
    }
  }

  private sealed class PlacesTheBareTurner : Block {
    public override bool TryPlaceBlock(
      IWorldAccessor world,
      IPlayer byPlayer,
      ItemStack itemstack,
      BlockSelection blockSel,
      ref string failureCode
    ) {
      world.BlockAccessor.SetBlock(
        world.GetBlock(new AssetLocation("test:turner-a")).BlockId,
        blockSel.Position
      );
      return true;
    }
  }

  private sealed class PlacesNorth : Block {
    public override bool TryPlaceBlock(
      IWorldAccessor world,
      IPlayer byPlayer,
      ItemStack itemstack,
      BlockSelection blockSel,
      ref string failureCode
    ) {
      world.BlockAccessor.SetBlock(
        world.GetBlock(this.WithVariant("side", "n")).BlockId,
        blockSel.Position
      );
      return true;
    }
  }

  private sealed class ThrowsOnceTicked : BlockEntity {
    private int _ticks;

    public override void Initialize(ICoreAPI api) {
      base.Initialize(api);
      RegisterGameTickListener(_ => _ticks++, 1000);
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc) {
      if (_ticks > 0)
        throw new InvalidOperationException($"ticked {_ticks} time(s)");
    }
  }

  private sealed class TickBreaks : BlockEntity {
    public override void Initialize(ICoreAPI api) {
      base.Initialize(api);
      RegisterGameTickListener(
        _ => throw new InvalidOperationException("the tick broke"),
        1000
      );
    }
  }

  private sealed class LogsItsInfo : BlockEntity {
    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc) =>
      Api.Logger.Warning("read the info");
  }

  private sealed class PrintsItsPosition : BlockEntity {
    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc) =>
      dsc.AppendLine($"at {Pos.X}, {Pos.Y}, {Pos.Z}");
  }

  private sealed class PrintsItsText : BlockEntity {
    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc) {
      foreach (string line in Block.Attributes["info"].AsString("").Split('\n'))
        dsc.AppendLine(line);
    }
  }

  private sealed class PrintsWhenRammed : BlockEntity {
    private int _sand;

    public override void ToTreeAttributes(ITreeAttribute tree) {
      base.ToTreeAttributes(tree);
      tree.SetInt("cc_sand", _sand);
    }

    public override void FromTreeAttributes(
      ITreeAttribute tree,
      IWorldAccessor worldAccessForResolve
    ) {
      base.FromTreeAttributes(tree, worldAccessForResolve);
      _sand = tree.GetInt("cc_sand");
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc) =>
      dsc.AppendLine(_sand == 2 ? "Press the pattern in" : "No sand rammed");
  }

  private class PrintsLines6 : BlockEntity {
    protected virtual int Lines => 6;

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc) {
      base.GetBlockInfo(forPlayer, dsc);
      for (int i = 0; i < Lines; i++)
        dsc.AppendLine($"status {i}");
    }
  }

  private sealed class PrintsLines7 : PrintsLines6 {
    protected override int Lines => 7;
  }

  private class ForgetsItsCount : BlockEntity {
    protected int Count;

    public override void Initialize(ICoreAPI api) {
      base.Initialize(api);
      RegisterGameTickListener(_ => Count++, 1000);
    }

    public override void ToTreeAttributes(ITreeAttribute tree) {
      base.ToTreeAttributes(tree);
      tree.SetInt("count", Count);
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc) =>
      dsc.Append("count ").Append(Count);
  }

  private sealed class KeepsItsCount : ForgetsItsCount {
    public override void FromTreeAttributes(
      ITreeAttribute tree,
      IWorldAccessor worldAccessForResolve
    ) {
      base.FromTreeAttributes(tree, worldAccessForResolve);
      Count = tree.GetInt("count");
    }
  }

  private sealed class SwapsOnPlacement : BlockEntity { }

  private sealed class OtherBe : BlockEntity { }

  private sealed class DropsItsEntity : Block {
    public override void OnBlockPlaced(
      IWorldAccessor world,
      BlockPos blockPos,
      ItemStack byItemStack = null!
    ) {
      base.OnBlockPlaced(world, blockPos, byItemStack);
      world.BlockAccessor.RemoveBlockEntity(blockPos);
    }
  }

  private sealed class ExchangesToSwapped : Block {
    public override void OnBlockPlaced(
      IWorldAccessor world,
      BlockPos blockPos,
      ItemStack byItemStack = null!
    ) {
      base.OnBlockPlaced(world, blockPos, byItemStack);
      world.BlockAccessor.ExchangeBlock(
        world.GetBlock(new AssetLocation("test:swapped")).BlockId,
        blockPos
      );
    }
  }

  private sealed class TurnsOnANeighbour : Block {
    public override void OnNeighbourBlockChange(
      IWorldAccessor world,
      BlockPos pos,
      BlockPos neibpos
    ) =>
      world.BlockAccessor.ExchangeBlock(
        world.GetBlock(new AssetLocation("test:wall")).BlockId,
        pos
      );
  }

  private sealed class CountsNeighbours : Block {
    public override void OnNeighbourBlockChange(
      IWorldAccessor world,
      BlockPos pos,
      BlockPos neibpos
    ) {
      if (world.BlockAccessor.GetBlockEntity(pos) is NeighbourCount counted)
        counted.Count++;
    }
  }

  private sealed class NeighbourCount : BlockEntity {
    public int Count;

    public override void ToTreeAttributes(ITreeAttribute tree) {
      base.ToTreeAttributes(tree);
      tree.SetInt("count", Count);
    }
  }

  private sealed class ThrowsOnANeighbour : Block {
    public override void OnNeighbourBlockChange(
      IWorldAccessor world,
      BlockPos pos,
      BlockPos neibpos
    ) => throw new InvalidOperationException("a neighbour changed");
  }

  private sealed class DropsItsEntityOnANeighbour : Block {
    public override void OnNeighbourBlockChange(
      IWorldAccessor world,
      BlockPos pos,
      BlockPos neibpos
    ) => world.BlockAccessor.RemoveBlockEntity(pos);
  }

  private sealed class ReadsItsSupport : Block {
    public override void OnBlockPlaced(
      IWorldAccessor world,
      BlockPos blockPos,
      ItemStack byItemStack = null!
    ) {
      base.OnBlockPlaced(world, blockPos, byItemStack);
      Read(world, blockPos);
    }

    public override void OnNeighbourBlockChange(
      IWorldAccessor world,
      BlockPos pos,
      BlockPos neibpos
    ) => Read(world, pos);

    private static void Read(IWorldAccessor world, BlockPos pos) {
      if (world.BlockAccessor.GetBlockEntity(pos) is Support support)
        support.Below = world
          .BlockAccessor.GetBlock(pos.DownCopy())
          .Code.ToString();
    }
  }

  private sealed class Support : BlockEntity {
    public string Below = "";

    public override void ToTreeAttributes(ITreeAttribute tree) {
      base.ToTreeAttributes(tree);
      tree.SetString("below", Below);
    }
  }

  /// <summary>Accepts a block the first time it is asked about it and refuses it after.</summary>
  private sealed class AcceptsWhenFirstAsked : Accepter {
    private readonly HashSet<int> _asked = [];

    public override bool AcceptsNeighbour(Block neighbour) =>
      _asked.Add(neighbour.BlockId);
  }

  private sealed class ThrowsWhenAsked : Accepter {
    public override bool AcceptsNeighbour(Block neighbour) =>
      throw new InvalidOperationException("asked");
  }

  private sealed class ThrowsOnInitialize : BlockEntity {
    public override void Initialize(ICoreAPI api) =>
      throw new InvalidOperationException("initialised");
  }

  private sealed class TestNetwork(BlockNetworkModSystem system)
    : BlockNetwork(system) {
    public override string NetworkType => "test";

    public override void OnMerge(BlockNetwork other, IBlockAccessor world) { }

    public override void OnSplitFragment(
      BlockNetwork original,
      IBlockAccessor world
    ) { }

    public override void OnTick(
      IBlockAccessor world,
      float dt,
      BlockNetworkModSystem manager
    ) { }
  }

  private class Accepter : BlockNetworkNode {
    public override string NetworkType => "test";
  }

  /// <summary>A port on the faces its <c>faces</c> attribute names by their first letters.</summary>
  private class Port : Block, INetworkConnector {
    public string NetworkType => "test";

    public bool HasConnectorAt(BlockFacing face) =>
      Attributes?["faces"].AsString("")?.Contains(face.Code[0]) == true;
  }

  private sealed class RefusesPorts : Accepter {
    public override bool AcceptsNeighbour(Block neighbour) =>
      neighbour is not Port;
  }

  /// <summary>A megablock port on its north and south faces whose fillers host memberships.</summary>
  private sealed class PortedMega : BlockFilledMegastructure, INetworkConnector {
    public string NetworkType => "test";

    public bool HasConnectorAt(BlockFacing face) => face.Axis == EnumAxis.Z;
  }

  private sealed class RefusesTheAccepter : Accepter {
    public override bool AcceptsNeighbour(Block neighbour) =>
      neighbour is not Accepter || neighbour is RefusesTheAccepter;
  }

  /// <summary>Refuses a block the first time it is asked about it and accepts it after.</summary>
  private sealed class RefusesWhenFirstAsked : Accepter {
    private readonly HashSet<int> _asked = [];

    public override bool AcceptsNeighbour(Block neighbour) =>
      !_asked.Add(neighbour.BlockId);
  }

  private sealed class PlacesAnywhere : Block {
    public override bool TryPlaceBlock(
      IWorldAccessor world,
      IPlayer byPlayer,
      ItemStack itemstack,
      BlockSelection blockSel,
      ref string failureCode
    ) {
      world.BlockAccessor.SetBlock(Id, blockSel.Position);
      return true;
    }
  }

  private sealed class NeverPlaces : Block {
    public override bool CanPlaceBlock(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel,
      ref string failureCode
    ) {
      failureCode = "test-never";
      return false;
    }
  }

  private class NamesAnItem : Block {
    public override WorldInteraction[] GetPlacedBlockInteractionHelp(
      IWorldAccessor world,
      BlockSelection selection,
      IPlayer forPlayer
    ) =>
      [
        new()
        {
          ActionLangCode = "test:use",
          MouseButton = EnumMouseButton.Right,
          HotKeyCode = Attributes["keys"].AsString(),
          ShouldApply = Attributes["gated"].AsBool()
            ? (wi, bs, es) => true
            : null,
          Itemstacks = [Named(world, Attributes["names"].AsString())],
        },
      ];

    private static ItemStack Named(IWorldAccessor world, string code) =>
      world.GetItem(new AssetLocation(code)) is { } item
        ? new ItemStack(item)
        : new ItemStack(world.GetBlock(new AssetLocation(code)));

    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) {
      ItemSlot hand = byPlayer.InventoryManager.ActiveHotbarSlot;
      if (!Attributes["takes"].AsBool() || hand.Empty)
        return Attributes["takes"].AsBool();
      bool keyed =
        Attributes["keys"].AsString() == null
        || byPlayer.Entity.Controls.ShiftKey;
      if (Attributes["spends"].AsBool() && keyed) {
        hand.TakeOut(1);
        if (Attributes["audits"].AsBool())
          world.Logger.Audit("{0} spent a token", byPlayer.PlayerName);
      }
      if (
        world.BlockAccessor.GetBlockEntity(blockSel.Position) is Holder holder
      )
        holder.Take(hand);
      return true;
    }
  }

  private sealed class NamesTwoTogether : Block {
    public override WorldInteraction[] GetPlacedBlockInteractionHelp(
      IWorldAccessor world,
      BlockSelection selection,
      IPlayer forPlayer
    ) =>
      [
        .. new[] { "test:token", "test:nail" }.Select(
          code => new WorldInteraction
          {
            ActionLangCode = "test:build",
            MouseButton = EnumMouseButton.Right,
            Itemstacks =
            [
              new ItemStack(world.GetItem(new AssetLocation(code))),
            ],
          }
        ),
      ];

    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) {
      ItemSlot[] held =
      [
        .. byPlayer
          .InventoryManager.GetHotbarInventory()
          .Where(slot => !slot.Empty),
      ];
      if (held.Length < 2)
        return true;
      foreach (ItemSlot slot in held)
        slot.TakeOut(1);
      return true;
    }
  }

  private sealed class TakesAMatchingPair : Block {
    public override WorldInteraction[] GetPlacedBlockInteractionHelp(
      IWorldAccessor world,
      BlockSelection selection,
      IPlayer forPlayer
    ) =>
      [
        .. new[] { "plate", "rivet" }.Select(kind => new WorldInteraction
        {
          ActionLangCode = "test:build",
          MouseButton = EnumMouseButton.Right,
          Itemstacks =
          [
            .. new[] { "a", "b" }.Select(metal => new ItemStack(
              world.GetItem(new AssetLocation($"test:{kind}-{metal}"))
            )),
          ],
        }),
      ];

    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) {
      ItemSlot[] held =
      [
        .. byPlayer
          .InventoryManager.GetHotbarInventory()
          .Where(slot => !slot.Empty),
      ];
      if (
        held.Length == 2
        && held[0].Itemstack.Collectible.Variant["metal"]
          == held[1].Itemstack.Collectible.Variant["metal"]
      )
        foreach (ItemSlot slot in held)
          slot.TakeOut(1);
      return true;
    }
  }

  private sealed class LoadsSlowly : Block {
    internal static int Inside;
    internal static int MostInside;

    public override void OnLoaded(ICoreAPI api) {
      base.OnLoaded(api);
      int now = System.Threading.Interlocked.Increment(ref Inside);
      int seen;
      while ((seen = MostInside) < now)
        System.Threading.Interlocked.CompareExchange(ref MostInside, now, seen);
      System.Threading.SpinWait.SpinUntil(() => Inside > 1, 400);
      System.Threading.Interlocked.Decrement(ref Inside);
    }
  }

  private sealed class CachesItsHelp : Block {
    internal static ItemStack[]? Stacks;

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(
      IWorldAccessor world,
      BlockSelection selection,
      IPlayer forPlayer
    ) =>
      [
        new()
        {
          ActionLangCode = "test:use",
          MouseButton = EnumMouseButton.Right,
          Itemstacks = Stacks ??=
            [new ItemStack(world.GetItem(new AssetLocation("test:token")))],
        },
      ];

    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) => true;
  }

  private sealed class ThrowsOnAClick : Block {
    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) => throw new InvalidOperationException("clicked");
  }

  private class ReadsItsStack : BlockEntity {
    public override void OnBlockPlaced(ItemStack? byItemStack = null) {
      if (
        byItemStack?.Attributes["blockEntityAttributes"] is ITreeAttribute tree
      )
        FromTreeAttributes(tree, Api.World);
    }
  }

  private sealed class ReadsItsStackInPlace : ReadsItsStack {
    public override void OnBlockPlaced(ItemStack? byItemStack = null) {
      BlockPos at = Pos.Copy();
      base.OnBlockPlaced(byItemStack);
      Pos = at;
    }
  }

  private sealed class MovesOnTheLoad : BlockEntity {
    public override void FromTreeAttributes(
      ITreeAttribute tree,
      IWorldAccessor worldAccessForResolve
    ) {
      base.FromTreeAttributes(tree, worldAccessForResolve);
      Pos = Pos.UpCopy();
    }
  }

  private sealed class Lights : Item {
    public override void OnHeldInteractStart(
      ItemSlot slot,
      EntityAgent byEntity,
      BlockSelection blockSel,
      EntitySelection entitySel,
      bool firstEvent,
      ref EnumHandHandling handling
    ) {
      slot.TakeOut(1);
      handling = EnumHandHandling.PreventDefault;
    }
  }

  private sealed class SpentOnTheStart : Item {
    public override void OnHeldInteractStart(
      ItemSlot slot,
      EntityAgent byEntity,
      BlockSelection blockSel,
      EntitySelection entitySel,
      bool firstEvent,
      ref EnumHandHandling handling
    ) {
      slot.Itemstack = new ItemStack(
        byEntity.World.GetItem(new AssetLocation("test:token"))
      );
      handling = EnumHandHandling.PreventDefault;
    }

    public override bool OnHeldInteractStep(
      float secondsUsed,
      ItemSlot slot,
      EntityAgent byEntity,
      BlockSelection blockSel,
      EntitySelection entitySel
    ) => throw new InvalidOperationException("stepped once spent");
  }

  private class Holder : BlockEntity {
    protected ItemStack? Held;

    internal void Take(ItemSlot hand) {
      if (hand.Empty && Held == null)
        return;
      ItemStack taken = hand.TakeOut(1);
      if (Held == null)
        Held = taken;
      else
        Held.StackSize += taken.StackSize;
      MarkDirty();
    }

    internal ItemStack? Contents => Held;

    public override void ToTreeAttributes(ITreeAttribute tree) {
      base.ToTreeAttributes(tree);
      if (Held != null)
        tree.SetItemstack("held", Held);
    }

    public override void FromTreeAttributes(
      ITreeAttribute tree,
      IWorldAccessor worldForResolving
    ) {
      base.FromTreeAttributes(tree, worldForResolving);
      Held = tree.GetItemstack("held");
      Held?.ResolveBlockOrItem(worldForResolving);
    }
  }

  private sealed class ForgetsWhatItHolds : Holder {
    public override void FromTreeAttributes(
      ITreeAttribute tree,
      IWorldAccessor worldForResolving
    ) {
      base.FromTreeAttributes(tree, worldForResolving);
      Held = null;
    }
  }

  private sealed class DropsWhatItHolds : NamesAnItem {
    public override ItemStack[] GetDrops(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer byPlayer,
      float dropQuantityMultiplier = 1f
    ) =>
      [
        .. base.GetDrops(world, pos, byPlayer, dropQuantityMultiplier) ?? [],
        .. world.BlockAccessor.GetBlockEntity(pos)
          is Holder { Contents: { } held }
          ? new[] { held.Clone() }
          : [],
      ];
  }

  private sealed class FeedsWhenFormed : Block {
    private static bool Formed(IWorldAccessor world, BlockPos pos) =>
      BlockEntityMultiblockStructure.FindAnchorOwning<BlockEntityMultiblockStructure>(
        world,
        pos,
        3,
        3,
        3
      )
        is { StructureComplete: true };

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(
      IWorldAccessor world,
      BlockSelection selection,
      IPlayer forPlayer
    ) =>
      Formed(world, selection.Position)
        ?
        [
          new()
          {
            ActionLangCode = "test:feed",
            MouseButton = EnumMouseButton.Right,
            Itemstacks =
            [
              new ItemStack(world.GetItem(new AssetLocation("test:token"))),
            ],
          },
        ]
        : [];

    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) {
      if (!Formed(world, blockSel.Position))
        return false;
      if (
        Attributes?["dead"].AsBool() != true
        && world.BlockAccessor.GetBlockEntity(blockSel.Position)
          is Holder holder
      )
        holder.Take(byPlayer.InventoryManager.ActiveHotbarSlot);
      return true;
    }

    public override ItemStack[] GetDrops(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer byPlayer,
      float dropQuantityMultiplier = 1f
    ) =>
      [
        .. base.GetDrops(world, pos, byPlayer, dropQuantityMultiplier) ?? [],
        .. world.BlockAccessor.GetBlockEntity(pos)
          is Holder { Contents: { } held }
          ? new[] { held.Clone() }
          : [],
      ];
  }

  private sealed class ThrowsWhenPlaced : Block {
    public override void OnBlockPlaced(
      IWorldAccessor world,
      BlockPos blockPos,
      ItemStack byItemStack = null!
    ) => throw new InvalidOperationException("placed");
  }

  private class Shelf : BlockEntityContainer {
    private readonly InventoryGeneric _inventory = new(1, "shelf-0", null);

    public override InventoryBase Inventory => _inventory;

    public override string InventoryClassName => "shelf";
  }

  private sealed class ShedsNothing : Shelf {
    public override void OnBlockBroken(IPlayer? byPlayer = null) { }
  }

#if GAME_GE_1_22
  private sealed class ControlBoxes : Block
  {
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<
      string,
      int
    > Hits = new();

    public override Cuboidf[] GetSelectionBoxes(
      IBlockAccessor blockAccessor,
      BlockPos pos
    ) =>
      [
        new Cuboidf(0f, 0f, 0f, 1f, 0.5f, 1f),
        new CuboidfWithId(new Cuboidf(0f, 0.5f, 0f, 0.5f, 1f, 0.5f))
        {
          Id = "wheel",
        },
        new CuboidfWithId(new Cuboidf(0.5f, 0.5f, 0.5f, 1f, 1f, 1f))
        {
          Id = "lever",
        },
      ];

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(
      IWorldAccessor world,
      BlockSelection selection,
      IPlayer forPlayer
    )
    {
      if (selection.SelectionBoxId == null)
        return Attributes["top"].AsString() is { } top
          ?
          [
            new WorldInteraction
            {
              ActionLangCode = top,
              MouseButton = EnumMouseButton.Right,
            },
          ]
          : [];
      string? code = Attributes[selection.SelectionBoxId].AsString();
      if (code == null)
        return [];
      return
      [
        new WorldInteraction
        {
          ActionLangCode = "test:" + selection.SelectionBoxId,
          MouseButton = EnumMouseButton.Right,
          Itemstacks =
            code == ""
              ? null
              : [new ItemStack(world.GetItem(new AssetLocation(code)))],
        },
      ];
    }

    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    )
    {
      if (blockSel.SelectionBoxId is not { } id)
        return false;
      Hits.AddOrUpdate(Code.Path + ":" + id, 1, (_, n) => n + 1);
      if (Attributes["counts"].AsBool())
      {
        if (
          world.BlockAccessor.GetBlockEntity(blockSel.Position)
          is not ControlCount count
        )
          return false;
        count.N++;
        count.MarkDirty();
        return true;
      }
      ItemSlot hand = byPlayer.InventoryManager.ActiveHotbarSlot;
      if (!hand.Empty)
        hand.TakeOut(1);
      return true;
    }
  }

  private sealed class ControlCount : BlockEntity
  {
    internal int N;

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
      base.ToTreeAttributes(tree);
      tree.SetInt("n", N);
    }

    public override void FromTreeAttributes(
      ITreeAttribute tree,
      IWorldAccessor worldForResolving
    )
    {
      base.FromTreeAttributes(tree, worldForResolving);
      N = tree.GetInt("n");
    }
  }
#endif

  #endregion
}
