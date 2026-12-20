using System.Collections.Generic;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// The joints an "mpshaft" run builds from the graph, the loss a frame takes, and the refusal of a placement that
/// would jam the run: <see cref="MpShaftNetwork"/>, <see cref="BlockBehaviorExNetworkPlacement"/> and
/// <see cref="BlockNetworkModSystem.CanPlaceMember"/>.
/// </summary>
public class MpShaftJointTests {
  private class Cell
    : BlockEntity,
      IMpEnergyStorage,
      IMpEnergyProducer,
      IMpEnergyConsumer {
    public float Drive { get; set; }

    public float Load { get; set; }

    public float Inertia => 1f;

    public float DriveTorque(float speed) => Drive;

    public float LoadTorque(float speed) => Load;
  }

  private sealed class RatedCell : Cell, IMpEnergySegment {
    public MpShaftSize Size => MpShaftSize.Main;

    public float RatingNm => 100f;

    public float RatingAcross(BlockFacing face) =>
      face == BlockFacing.SOUTH ? 40f : RatingNm;

    public float StandingNm => 0f;

    public float StiffnessNmPerRad => 1e6f;

    public float Strain { get; set; }
  }

  private sealed class HeavyCell : BlockEntity, IMpEnergyStorage {
    public float Inertia => 100f;
  }

  private sealed class JunctionCell : Cell, IMpEnergySense {
    public Dictionary<BlockFacing, int> Senses { get; } = [];

    public int SenseAt(byte slot, BlockFacing face) =>
      Senses.GetValueOrDefault(face, 1);
  }

  private sealed class FrameEntity : BlockEntity, IMpEnergyLink {
    public NodeKey From => NodeKey.Port(Pos, 0);

    public NodeKey To => NodeKey.Port(Pos, 1);

    public float Ratio { get; set; } = 1f;

    public int Sign { get; set; } = 1;

    public float CapNm => 1000f;

    public float Efficiency { get; set; } = 1f;

    public bool Engaged => true;
  }

  private sealed class CellMember : BEBehaviorNetworkMember {
    public CellMember(BlockEntity be, string connectors)
      : base(be) {
      NetworkType = "mpshaft";
      DeclareConnectors(connectors);
    }
  }

  private sealed class FrameMember : BEBehaviorNetworkMember, INetworkMember {
    public FrameMember(BlockEntity be, string connectors)
      : base(be) {
      NetworkType = "mpshaft";
      DeclareConnectors(connectors);
    }

    IReadOnlyList<byte> INetworkMember.Slots(
      IBlockAccessor world,
      BlockPos pos
    ) => [NodeKey.PortBase, NodeKey.PortBase + 1];

    IEnumerable<NodeCrossing> INetworkMember.Crossings(
      IBlockAccessor world,
      NodeKey key
    ) {
      yield return new NodeCrossing(
        key.Slot == NodeKey.PortBase ? BlockFacing.WEST : BlockFacing.SOUTH
      );
    }
  }

  private sealed class RingBlock : Block, INetworkConnector {
    public string NetworkType { get; init; } = "mpshaft";

    public bool HasConnectorAt(BlockFacing face) =>
      face == BlockFacing.EAST || face == BlockFacing.NORTH;
  }

  private sealed class CountingNetwork(BlockNetworkModSystem system)
    : BlockNetwork(system),
      INetworkPlacementCheck {
    public override string NetworkType => "counting";

    public int Asked { get; private set; }

    public string Code { get; set; } = "";

    public bool AcceptsMember(
      IBlockAccessor world,
      BlockPos pos,
      Block block,
      out string failureCode
    ) {
      Asked++;
      failureCode = Code;
      return Code == "";
    }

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

  private sealed class PlainNetwork(BlockNetworkModSystem system)
    : BlockNetwork(system) {
    public override string NetworkType => "plain";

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

  private static readonly BlockPos A = new(0, 0, 0);
  private static readonly BlockPos F = new(1, 0, 0);
  private static readonly BlockPos D = new(1, 0, 1);
  private static readonly BlockPos C = new(0, 0, 1);
  private static readonly BlockPos H = new(1, 0, 2);
  private static readonly BlockPos G = new(1, 0, 3);

  private static int _ids = 500;

  private static TestWorld NewWorld() {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    return w;
  }

  private static void Put(
    TestWorld w,
    BlockPos pos,
    BlockEntity be,
    BEBehaviorNetworkMember member
  ) {
    be.Behaviors.Add(member);
    int id = _ids++;
    w.Place(pos, TestBlocks.Configure(new Block(), $"test:joint{id}", id), be);
    w.Initialize(be);
  }

  /// <summary>Cells A and D joined through a frame at F: A east to the frame's west port, the frame's south port to D.</summary>
  private static (
    TestWorld World,
    Cell Drive,
    Cell Load,
    FrameEntity Frame
  ) Line(
    float ratio = 1f,
    int sign = 1,
    float efficiency = 1f,
    float drive = 0f,
    float load = 0f
  ) {
    var w = NewWorld();
    var a = new Cell { Drive = drive };
    var d = new Cell { Load = load };
    var frame = new FrameEntity {
      Ratio = ratio,
      Sign = sign,
      Efficiency = efficiency,
    };
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, frame, new FrameMember(frame, "ws"));
    Put(w, D, d, new CellMember(d, "wn"));
    return (w, a, d, frame);
  }

  private static MpShaftNetwork Run(TestWorld w) =>
    (MpShaftNetwork)w.NetworkAt(A)!;

  private static void Tick(TestWorld w) =>
    Run(w).OnTick(w.Accessor, 0.2f, w.Networks);

  // Closes Line's ring with a cell at C crossing east to D and north to A.
  private static void Close(TestWorld w, Cell? cell = null) {
    cell ??= new Cell();
    Put(w, C, cell, new CellMember(cell, "en"));
  }

  private static float SpeedAt(TestWorld w, BlockPos pos) {
    var store = Run(w).Store;
    return store.NodeSpeed(store.IndexOf(NodeKey.Centre(pos)));
  }

  private static bool Jammed(TestWorld w) {
    var store = Run(w).Store;
    return store.Jammed(store.GroupOf(store.IndexOf(NodeKey.Centre(A))));
  }

  // A "counting" cell at A whose run refuses every member placed beside it with test-refused.
  private static TestWorld Refusing() {
    var w = NewWorld();
    w.RegisterNetwork("counting", sys => new CountingNetwork(sys));
    var a = new Cell();
    Put(w, A, a, new CellMemberOf(a, "es", "counting"));
    ((CountingNetwork)w.NetworkAt(A)!).Code = "test-refused";
    return w;
  }

  private static Block Closer(string json = "{}", string type = "mpshaft") {
    var block = TestBlocks.Configure(
      new RingBlock { NetworkType = type },
      "test:closer",
      499
    );
    var behaviour = new BlockBehaviorExNetworkPlacement(block);
    behaviour.Initialize(new JsonObject(JToken.Parse(json)));
    block.BlockBehaviors = [behaviour];
    block.CollectibleBehaviors = [behaviour];
    return block;
  }

  private static bool CanPlaceAt(
    TestWorld w,
    Block block,
    out string failureCode,
    IPlayer? byPlayer = null
  ) {
    failureCode = "";
    return block.CanPlaceBlock(
      w.World,
      byPlayer!,
      new BlockSelection { Position = C.Copy() },
      ref failureCode
    );
  }

  #region Joints

  // Fails when a joint end is rated by the neighbour's face or by none (mutants: RatingAt returns -1; the key-first
  // arms of the face and rating swapped in MpShaftJoints.Gather).
  [Fact]
  public void Joints_EachEndIsRatedByTheFaceItCrosses() {
    var w = NewWorld();
    var a = new Cell { Drive = 60f };
    var f = new RatedCell();
    var d = new Cell { Load = 60f };
    Put(w, A, a, new CellMember(a, "e"));
    Put(w, F, f, new CellMember(f, "ws"));
    Put(w, D, d, new CellMember(d, "n"));

    Tick(w);

    var store = Run(w).Store;
    Assert.Equal(1.5f, store.NodeLoad(store.IndexOf(NodeKey.Centre(F))), 2);
  }

  // Fails when the run builds no joints from the graph on a topology change.
  [Fact]
  public void Joints_FaceCrossingsAndTheLinkJoinTheRun() {
    var (w, _, _, _) = Line();

    Tick(w);

    Assert.Equal(3, Run(w).Store.EdgeCount);
  }

  // Fails when a link's ratio or sign is left out of its joint.
  [Fact]
  public void Joints_LinkRatioAndSignSetTheRatioOfTheFarSide() {
    var (w, _, _, _) = Line(ratio: 2f, sign: -1);

    Tick(w);

    var store = Run(w).Store;
    float near = store.RatioOf(store.IndexOf(NodeKey.Centre(A)));
    float far = store.RatioOf(store.IndexOf(NodeKey.Centre(D)));
    Assert.Equal(-0.5f, far / near, 3);
  }

  // Fails when no joint exists to carry torque, so the torque reading stays 0 as before the joints.
  [Fact]
  public void Joints_TorqueReachesTheReadingOfBothCells() {
    var (w, _, _, _) = Line(drive: 50f, load: 50f);

    Tick(w);

    var store = Run(w).Store;
    Assert.Equal(50f, store.NodeTorque(store.IndexOf(NodeKey.Centre(A))), 1);
    Assert.Equal(50f, store.NodeTorque(store.IndexOf(NodeKey.Centre(D))), 1);
  }

  // Fails when the joined run is left outside group 0, which the run's speed and state are read from.
  [Fact]
  public void Joints_TheRunTurnsInGroupZero() {
    var (w, _, _, _) = Line(drive: 100f, load: 10f);

    Tick(w);
    Tick(w);

    Assert.True(Run(w).Speed > 0f);
    Assert.Equal(Run(w).Speed, Run(w).Store.Speed(0));
  }

  // Fails when the frame's efficiency is not applied as a mesh loss on the link's output.
  [Fact]
  public void Frame_TakesItsLossFromWhatItCarries() {
    float Gain(float efficiency) {
      var (w, _, _, _) = Line(efficiency: efficiency, drive: 100f, load: 90f);
      Tick(w);
      Tick(w);
      var store = Run(w).Store;
      int node = store.IndexOf(NodeKey.Centre(A));
      float before = store.NodeSpeed(node);
      Tick(w);
      return store.NodeSpeed(node) - before;
    }

    float lossless = Gain(1f);
    float frame = Gain(0.98f);

    Assert.True(frame < lossless);
    Assert.Equal(lossless - frame, 0.2f * 0.02f * 100f / 2f, 0.05f);
  }

  // Fails when the loss of a geared frame is taken on the torque at the input side, not on what the output carries.
  [Fact]
  public void Frame_RatioAndEfficiency() {
    float Gain(float efficiency) {
      var (w, _, _, _) = Line(
        ratio: 4f,
        efficiency: efficiency,
        drive: 110f,
        load: 400f
      );
      Tick(w);
      Tick(w);
      var store = Run(w).Store;
      int node = store.IndexOf(NodeKey.Centre(A));
      float before = store.NodeSpeed(node);
      Tick(w);
      return store.NodeSpeed(node) - before;
    }

    var (w4, _, _, _) = Line(ratio: 4f);
    Tick(w4);
    var geared = Run(w4).Store;
    Assert.Equal(0.25f, geared.RatioOf(geared.IndexOf(NodeKey.Centre(D))), 3);

    Assert.Equal(Gain(1f) - Gain(0.98f), 0.2f * 0.02f * 100f / 1.0625f, 0.02f);
  }

  #endregion

  #region Placement

  // Fails when the refused joint marks nothing (mutant: BuildJoints leaves out SetJam), or a marked group still turns (mutant: Step's jammed branch dropped), or the closing cell is refused.
  [Fact]
  public void A_ring_of_ratio_2_fits_and_stands_jammed_until_a_piece_leaves() {
    var (w, _, _, _) = Line(ratio: 2f, drive: 100f);
    Tick(w);
    Tick(w);
    Assert.True(SpeedAt(w, A) > 0f);

    Assert.True(CanPlaceAt(w, Closer(), out string code));
    Assert.Equal("", code);
    Close(w);
    Tick(w);
    Tick(w);

    Assert.True(Jammed(w));
    Assert.Equal(0f, SpeedAt(w, A));
    Assert.Equal(0f, SpeedAt(w, D));

    w.RemoveNode(C);
    Tick(w);
    Tick(w);

    Assert.False(Jammed(w));
    Assert.True(SpeedAt(w, A) > 0f);
  }

  // Fails when the refused joint marks nothing (mutant: BuildJoints leaves out SetJam): the ring whose link alone reverses then turns.
  [Fact]
  public void A_crossed_ring_fits_and_stands_jammed() {
    var (w, _, _, _) = Line(sign: -1, drive: 100f);
    Tick(w);

    Assert.True(CanPlaceAt(w, Closer(), out string code));
    Close(w);
    Tick(w);
    Tick(w);

    Assert.Equal("", code);
    Assert.True(Jammed(w));
    Assert.Equal(0f, SpeedAt(w, A));
  }

  // Fails when the joint across a junction is signed +1 whatever its senses (mutant: MpShaftJoints.Gather's crossing sign constant 1): the crossed link and the junction's reversal then disagree and the ring jams.
  [Fact]
  public void A_crossed_ring_through_a_reversing_junction_turns() {
    var (w, _, _, _) = Line(sign: -1, drive: 100f);
    var junction = new JunctionCell();
    junction.Senses[BlockFacing.EAST] = -1;
    Tick(w);

    Close(w, junction);
    for (int i = 0; i < 5; i++)
      Tick(w);

    Assert.False(Jammed(w));
    Assert.True(SpeedAt(w, A) > 0f);
    Assert.True(SpeedAt(w, D) < 0f);
  }

  // Fails when the joint across a junction is signed +1 whatever its senses (mutant: MpShaftJoints.Gather's crossing sign constant 1): the open link and the junction's reversal then seem to agree and the ring turns.
  [Fact]
  public void An_open_ring_through_a_reversing_junction_stands_jammed() {
    var (w, _, _, _) = Line(drive: 100f);
    var junction = new JunctionCell();
    junction.Senses[BlockFacing.EAST] = -1;
    Tick(w);

    Close(w, junction);
    Tick(w);
    Tick(w);

    Assert.True(Jammed(w));
    Assert.Equal(0f, SpeedAt(w, A));
  }

  // Fails when a link whose ends already turn in one group at another ratio enters slipping (mutant: BuildJoints leaves out KeepRingClosers): the 1:2 link closing a turning ring then slips for ever instead of jamming it.
  [Fact]
  public void A_link_of_ratio_2_closing_a_turning_ring_jams() {
    var w = NewWorld();
    var a = new Cell { Drive = 100f };
    Put(w, A, a, new CellMember(a, "es"));
    Close(w);
    var d = new Cell();
    Put(w, D, d, new CellMember(d, "wn"));
    Tick(w);
    Tick(w);
    Assert.True(SpeedAt(w, D) > 0f);

    var frame = new FrameEntity { Ratio = 2f };
    Put(w, F, frame, new FrameMember(frame, "ws"));
    Tick(w);
    Tick(w);

    Assert.True(Jammed(w));
    Assert.Equal(0f, SpeedAt(w, A));
  }

  // Fails when a ring whose ratio and sign product is 1 is refused or jammed.
  [Fact]
  public void Place_MatchedRingAccepted() {
    var (w, _, _, _) = Line(drive: 100f);
    Tick(w);

    Assert.True(CanPlaceAt(w, Closer(), out string code));
    Assert.Equal("", code);
    Close(w);
    Tick(w);
    Tick(w);

    Assert.False(Jammed(w));
    Assert.True(SpeedAt(w, A) > 0f);
  }

  // Fails when the behaviour ignores its declared network type, or asks the type of the block when it declares none.
  [Fact]
  public void Placement_AsksTheDeclaredNetworkTypeAndDefaultsToTheBlocksOwn() {
    var w = Refusing();

    Assert.Null(new BlockBehaviorExNetworkPlacement(new Block()).NetworkType);
    Assert.False(CanPlaceAt(w, Closer(type: "counting"), out string refused));
    Assert.Equal("test-refused", refused);
    Assert.True(
      CanPlaceAt(
        w,
        Closer("""{"networkType":"other"}""", "counting"),
        out string code
      )
    );
    Assert.Equal("", code);
  }

  // Fails when a block that declares no type and is no network member is refused.
  [Fact]
  public void Placement_ABlockWithNoTypeIsAccepted() {
    var w = Refusing();
    var plain = TestBlocks.Configure(new Block(), "test:plain", 498);
    var behaviour = new BlockBehaviorExNetworkPlacement(plain);
    behaviour.Initialize(new JsonObject(JToken.Parse("{}")));
    plain.BlockBehaviors = [behaviour];
    plain.CollectibleBehaviors = [behaviour];

    Assert.True(CanPlaceAt(w, plain, out string code));
    Assert.Equal("", code);
  }

  // Fails when a refusal is not sent to the placing player with its failure code.
  [Fact]
  public void Place_RefusalIsSentToThePlayer() {
    var w = Refusing();
    var player = Substitute.For<IServerPlayer>();

    Assert.False(CanPlaceAt(w, Closer(type: "counting"), out _, player));

    player
      .Received(1)
      .SendIngameError("test-refused", Arg.Any<string>(), Arg.Any<object[]>());
  }

  // Fails when an accepted placement sends the player an error.
  [Fact]
  public void Place_AcceptanceSendsNothing() {
    var (w, _, _, _) = Line();
    Tick(w);
    var player = Substitute.For<IServerPlayer>();

    Assert.True(CanPlaceAt(w, Closer(), out _, player));

    player
      .DidNotReceiveWithAnyArgs()
      .SendIngameError(default!, default, default!);
  }

  // Fails when a network bordering the cell on two faces is asked twice.
  [Fact]
  public void CanPlaceMember_AsksEachBorderingNetworkOnce() {
    var w = NewWorld();
    w.RegisterNetwork("counting", sys => new CountingNetwork(sys));
    var a = new Cell();
    var f = new Cell();
    var d = new Cell();
    Put(w, A, a, new CellMemberOf(a, "es", "counting"));
    Put(w, F, f, new CellMemberOf(f, "ws", "counting"));
    Put(w, D, d, new CellMemberOf(d, "wn", "counting"));
    var net = (CountingNetwork)w.NetworkAt(A)!;
    Assert.Same(net, w.NetworkAt(D));
    string code = "";

    Assert.True(
      w.Networks.CanPlaceMember(
        w.Accessor,
        C,
        new Block(),
        "counting",
        ref code
      )
    );

    Assert.Equal(1, net.Asked);
  }

  // Fails when a refusal's code is not handed back to the caller.
  [Fact]
  public void CanPlaceMember_HandsBackTheRefusingCode() {
    var w = NewWorld();
    w.RegisterNetwork("counting", sys => new CountingNetwork(sys));
    var a = new Cell();
    Put(w, A, a, new CellMemberOf(a, "es", "counting"));
    ((CountingNetwork)w.NetworkAt(A)!).Code = "test-refused";
    string code = "";

    Assert.False(
      w.Networks.CanPlaceMember(
        w.Accessor,
        C,
        new Block(),
        "counting",
        ref code
      )
    );
    Assert.Equal("test-refused", code);
  }

  // Fails when a network type without the check is refused or asked.
  [Fact]
  public void CanPlaceMember_TakesAnyMemberForATypeWithoutTheCheck() {
    var w = NewWorld();
    w.RegisterNetwork("plain", sys => new PlainNetwork(sys));
    var a = new Cell();
    Put(w, A, a, new CellMemberOf(a, "es", "plain"));
    string code = "";

    Assert.True(
      w.Networks.CanPlaceMember(w.Accessor, C, new Block(), "plain", ref code)
    );
    Assert.Equal("", code);
  }

  private static TestNetworkBlock RefusingFamily(
    TestWorld w,
    bool declareBehaviour
  ) {
    w.RegisterNetwork("counting", sys => new CountingNetwork(sys));
    w.PlaceNode(A, "counting", "we");
    ((CountingNetwork)w.NetworkAt(A)!).Code = "test-refused";
    var family = TestNetworkBlock.Family(
      "counting",
      "test:placed",
      "Axis",
      ["ns", "we", "ud"],
      700
    );
    foreach (var variant in family) {
      if (declareBehaviour) {
        var behaviour = new BlockBehaviorExNetworkPlacement(variant);
        behaviour.Initialize(
          new JsonObject(JToken.Parse("""{"networkType":"counting"}"""))
        );
        variant.BlockBehaviors = [.. variant.BlockBehaviors, behaviour];
        variant.CollectibleBehaviors =
        [
          .. variant.CollectibleBehaviors,
          behaviour,
        ];
      }
      w.Register(variant);
    }
    return family[1];
  }

  private static bool TryPlace(
    TestWorld w,
    Block block,
    IPlayer? player,
    out string code
  ) {
    code = "";
    return block.TryPlaceBlock(
      w.World,
      player!,
      new ItemStack(block),
      new BlockSelection { Position = F.Copy(), Face = BlockFacing.EAST },
      ref code
    );
  }

  // Fails when BlockNetworkNode places without asking the placement behaviour.
  [Fact]
  public void NetworkNodePlacement_ObeysTheBehavioursRefusal() {
    var w = NewWorld();
    var block = RefusingFamily(w, declareBehaviour: true);

    bool placed = TryPlace(w, block, null, out string code);

    Assert.False(placed);
    Assert.Equal("test-refused", code);
  }

  // Fails when a node block that declares no placement behaviour is not asked for its own network type.
  [Fact]
  public void NetworkNodePlacement_AsksItsOwnTypeWithoutTheBehaviour() {
    var w = NewWorld();
    var block = RefusingFamily(w, declareBehaviour: false);

    bool placed = TryPlace(w, block, null, out string code);

    Assert.False(placed);
    Assert.Equal("test-refused", code);
  }

  // Fails when a node placement refused by its network is not reported to the player.
  [Fact]
  public void NetworkNodePlacement_RefusalIsSentToThePlayer() {
    var w = NewWorld();
    var block = RefusingFamily(w, declareBehaviour: false);
    var player = Substitute.For<IServerPlayer>();

    TryPlace(w, block, player, out _);

    player
      .Received(1)
      .SendIngameError("test-refused", Arg.Any<string>(), Arg.Any<object[]>());
  }

  #endregion

  #region Rebuilding the joints

  // Fails when a run that loses a cell without splitting keeps the solved-edge count of the store it left.
  [Fact]
  public void Rebuild_RemovingACellOfARunWithALinkTicks() {
    var w = NewWorld();
    var a = new Cell();
    var f = new FrameEntity();
    var d = new Cell();
    Put(w, A, a, new CellMember(a, "e"));
    Put(w, F, f, new FrameMember(f, "ws"));
    Put(w, D, d, new CellMember(d, "n"));
    Tick(w);
    Tick(w);
    Assert.Equal(3, Run(w).Store.EdgeCount);

    w.RemoveNode(D);

    Assert.Null(Record.Exception(() => Tick(w)));
  }

  // Fails when a merge on the geared side of a link leaves the absorbed run at its old ratio and the seam joint out.
  [Fact]
  public void Rebuild_MergeOnTheGearedSideKeepsTheSeamJoint() {
    var w = NewWorld();
    var a = new Cell();
    var f = new FrameEntity { Ratio = 2f };
    var d = new Cell();
    var g = new Cell();
    var h = new Cell();
    Put(w, A, a, new CellMember(a, "e"));
    Put(w, F, f, new FrameMember(f, "ws"));
    Put(w, D, d, new CellMember(d, "ns"));
    Tick(w);
    Put(w, G, g, new CellMember(g, "n"));
    ((MpShaftNetwork)w.NetworkAt(G)!).OnTick(w.Accessor, 0.2f, w.Networks);
    Assert.NotSame(w.NetworkAt(A), w.NetworkAt(G));

    Put(w, H, h, new CellMember(h, "ns"));
    Assert.Same(w.NetworkAt(A), w.NetworkAt(G));
    Tick(w);

    var store = Run(w).Store;
    float rd = store.RatioOf(store.IndexOf(NodeKey.Centre(D)));
    float rg = store.RatioOf(store.IndexOf(NodeKey.Centre(G)));
    Assert.Equal(5, store.EdgeCount);
    Assert.Equal(0.5f, rd, 3);
    Assert.Equal(rd, rg, 3);
  }

  // Fails when a joint whose crossing is gone while both its cells stay is kept.
  [Fact]
  public void Rebuild_AJointWhoseCrossingIsGoneIsDropped() {
    var w = NewWorld();
    var a = new Cell();
    var b = new Cell();
    var c = new Cell();
    var d = new Cell();
    var mb = new CellMember(b, "ws");
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, b, mb);
    Put(w, C, c, new CellMember(c, "ne"));
    Put(w, D, d, new CellMember(d, "nw"));
    Tick(w);
    Assert.Equal(4, Run(w).Store.EdgeCount);

    mb.DeclareConnectors("w");
    Run(w).OnTopologyChanged();
    Tick(w);

    Assert.Equal(3, Run(w).Store.EdgeCount);
  }

  // Fails when a cell entering past a geared link takes the run's speed at ratio 1 instead of joining at rest by momentum.
  [Fact]
  public void Rebuild_AHeavyCellPastAGearedLinkEntersAtRest() {
    var w = NewWorld();
    var a = new Cell();
    var f = new FrameEntity { Ratio = 2f };
    var d = new Cell();
    var e = new HeavyCell();
    Put(w, A, a, new CellMember(a, "e"));
    Put(w, F, f, new FrameMember(f, "ws"));
    Put(w, D, d, new CellMember(d, "ns"));
    Tick(w);
    Run(w).Store.Mix(0, 1e6f, 10f);
    float w0 = Run(w).Store.Speed(0);

    Put(w, H, e, new CellMember(e, "n"));
    Tick(w);

    Assert.Equal(w0 * 1.25f / 26.25f, Run(w).Store.Speed(0), 2);
  }

  #endregion

  private sealed class CellMemberOf : BEBehaviorNetworkMember {
    public CellMemberOf(BlockEntity be, string connectors, string networkType)
      : base(be) {
      NetworkType = networkType;
      DeclareConnectors(connectors);
    }
  }
}
