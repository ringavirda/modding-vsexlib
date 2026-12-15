#if GAME_GE_1_22
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Tests;

/// <summary>A three-cell megablock along the north x axis with a tracked "turret" that rests in cell 0 and
/// runs the clip "feed" into cells 1 and 2, a tracked "tailstock" at rest in cell 2, and a fixed "bed".</summary>
internal sealed class TrackScene : System.IDisposable
{
  public static readonly BlockPos PrincipalPos = new(10, 5, 10);

  public static readonly Cuboidf TurretRest = new(4f, 2f, 4f, 12f, 10f, 12f);
  public static readonly Cuboidf TurretEnd = new(28f, 2f, 4f, 36f, 10f, 12f);
  public static readonly Cuboidf TailstockRest = new(
    40f,
    2f,
    4f,
    44f,
    10f,
    12f
  );

  private const string Row =
    """{ "x": {0}, "y": 0, "z": 0, "collisionBoxes": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 1, "z2": 1 }] }""";

  public readonly TestWorld TestWorld = new();
  public readonly HostBlock Block;
  public readonly PoseEntity Entity = new();
  public readonly TestPlayer Player;
  private readonly int _angle;

  public TrackScene(int angle = 0)
  {
    _angle = angle;
    Block = TestBlocks.Configure(
      new HostBlock(),
      "test:lathe",
      50,
      ("side", ExOrientation.SideFromAngle(angle))
    );
    Block.Attributes = new JsonObject(
      new JObject
      {
        ["fillerOffsets"] = JArray.Parse(
          "[" + Row.Replace("{0}", "1") + "," + Row.Replace("{0}", "2") + "]"
        ),
        ["principalCell"] = JObject.Parse(
          """{ "collisionBoxes": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 1, "z2": 1 }] }"""
        ),
        ["controls"] = JArray.Parse(
          """
          [
            { "id": "turret", "kind": "handle" },
            { "id": "tailstock", "kind": "handle" },
            { "id": "bed", "kind": "part" }
          ]
          """
        ),
      }
    );
    Inject(
      Block,
      [
        new BlockControl(
          "turret",
          "handle",
          [],
          0,
          new ControlTrack(
            TurretRest,
            new Dictionary<string, ControlTrackKey[]>
            {
              ["feed"] = [new(0f, TurretRest), new(10f, TurretEnd)],
              ["swing"] =
              [
                new(0f, TurretRest),
                new(5f, TurretEnd),
                new(10f, TurretRest),
              ],
            }
          )
        ),
        new BlockControl(
          "tailstock",
          "handle",
          [],
          0,
          new ControlTrack(
            TailstockRest,
            new Dictionary<string, ControlTrackKey[]>()
          )
        ),
        new BlockControl("bed", "part", []),
      ]
    );
    TestWorld.Place(PrincipalPos, Block, Entity);
    foreach (int x in new[] { 1, 2 })
      TestWorld.PlaceFiller(Cell(x), null, PrincipalPos);
    TestWorld.World.Side.Returns(EnumAppSide.Server);
    Player = TestWorld.Player();
  }

  public IBlockAccessor Accessor => TestWorld.Accessor;
  public IWorldAccessor Server => TestWorld.World;

  public BlockPos Cell(int northX)
  {
    Vec3i r = ExOrientation.RotateOffset(northX, 0, 0, _angle);
    return PrincipalPos.AddCopy(r.X, r.Y, r.Z);
  }

  public Cuboidf[] Selection(int northX) =>
    northX == 0
      ? ControlBoxes.Selection(Block, Accessor, PrincipalPos)!
      : Accessor
        .GetBlock(Cell(northX))
        .GetSelectionBoxes(Accessor, Cell(northX));

  public IWorldAccessor Client()
  {
    var world = Substitute.For<IWorldAccessor>();
    world.Side.Returns(EnumAppSide.Client);
    world.BlockAccessor.Returns(Accessor);
    return world;
  }

  public BlockSelection Sel(int northX, string? id, double hx = 0.5) =>
    new()
    {
      Position = Cell(northX).Copy(),
      Face = BlockFacing.UP,
      HitPosition = new Vec3d(hx, 0.5, 0.5),
      SelectionBoxId = id,
    };

  public void Dispose() => TestWorld.Dispose();

  private static void Inject(Block block, IReadOnlyList<BlockControl> rows)
  {
    FieldInfo tables = typeof(BlockControls).GetField(
      "Tables",
      BindingFlags.NonPublic | BindingFlags.Static
    )!;
    (
      (ConditionalWeakTable<Block, IReadOnlyList<BlockControl>>)
        tables.GetValue(null)!
    ).AddOrUpdate(block, rows);
  }

  internal sealed class HostBlock : Block, IFillerHost
  {
    public JsonObject? FillerOffsets => Attributes?["fillerOffsets"];
  }

  internal sealed class PoseEntity
    : BlockEntity,
      IControlPose,
      IControlStates,
      IControlBoxSource
  {
    public (string Clip, float Frame)? Pose;
    public (string Clip, float Frame)? Before;
    public bool Moved;
    public readonly Dictionary<string, ControlState> States = [];
    public readonly Dictionary<string, Cuboidf[]> Extras = [];

    public IReadOnlyList<Cuboidf> ControlBoxesOf(string controlId) =>
      Extras.TryGetValue(controlId, out Cuboidf[]? boxes) ? boxes : [];

    public (string Clip, float Frame)? ControlPose => Pose;

    public (string Clip, float Frame)? PreviousControlPose =>
      Moved ? Before : Pose;

    public ControlState? StateOf(string controlId) =>
      States.TryGetValue(controlId, out ControlState state) ? state : null;
  }
}
#endif
