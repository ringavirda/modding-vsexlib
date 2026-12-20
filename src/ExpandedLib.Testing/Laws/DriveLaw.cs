#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace ExpandedLib.Testing;

/// <summary>Every element a block's animator draws from the angle of its "mpshaft" run is drawn at the run's
/// angle of the same frame: walked to an angle on a client twin through a run of changing speed and frame time,
/// each port's lip lies opposite the lip of the shaft stood against that port as its turning parts draw it, and
/// each such element stands as it does on a fresh twin stood at that angle with the run at rest. A block drawn from a
/// vanilla mechanical network draws the shaft at each end of a device's cell as vanilla draws an axle there.</summary>
/// <remarks>An element is driven when it moves while the run turns and stood still while the run was at rest; an
/// element that moves at rest, on a clip of its own time, is not judged. A lip is the leaves under an element
/// whose name ends in LipN or LipS, near the joint plane and the axis; a port whose machine draws no lip there
/// is judged against the fresh twin alone. A drawn angle summed from the turns a twin has seen, read before the
/// run's angle advances in the frame, offset by a constant or turned the wrong way leaves the port's lip off the
/// shaft's; the first two also leave the walked element off the fresh one.</remarks>
public static class DriveLaw
{
  internal const string Name = "drive";

  private const float Dt = 1f / 60f;
  private const int RestFrames = 4;
  private const int StillFrames = 30;

  /// <summary>The network tick, in seconds, that names the runs of a structure and the shafts stood against
  /// it.</summary>
  private const float NetworkTick = 0.2f;

  /// <summary>The run's angle, in rad, when the walked twin is stood.</summary>
  internal const double StartRad = 0.9;

  /// <summary>Least turn of the run across a walk, in rad, that a drawn lip must follow for a lip drawn constant to
  /// be a finding.</summary>
  private const double Turned = 0.5;

  /// <summary>Largest gap between two drawn matrices' entries that counts as the same pose: rotation terms are
  /// unitless, translations in blocks.</summary>
  private const float Tolerance = 1e-3f;

  /// <summary>The walk: each leg's run speed in rad/s, frame time in seconds and frames. The first leg winds the
  /// run past a whole turn.</summary>
  internal static readonly (float Speed, float Dt, int Frames)[] Legs =
  [
    (3.1f, 1f / 60f, 150),
    (-2.9f, 1f / 24f, 30),
    (0.6f, 1f / 90f, 25),
  ];

  /// <summary>Stands a world holding every variant of <paramref name="defs"/>' blocks and items, beside the
  /// vanilla blocktypes and itemtypes the hand laws load, and runs
  /// <see cref="Run(TestWorld, string, System.Func{Block, IEnumerable{FacingLaw.State}}?, System.Func{EnumAxis, AssetLocation}?)"/> over it.</summary>
  /// <param name="domain">The domain whose blocks are walked; other domains' definitions stand beside them.</param>
  /// <param name="defs">Block and item definitions; others, and exlib's filler, are skipped.</param>
  /// <param name="assemblies">Where the definitions' classes live, exlib's included.</param>
  /// <param name="prepare">Registers on the world the network types, mod systems and items the blocks need,
  /// before any is defined; the "mpshaft" network among them.</param>
  /// <param name="states">The states each block's entity is walked in beside built; null or an empty sequence
  /// for none.</param>
  /// <param name="shafts">The shaft block stood against a port on each axis; null stands none.</param>
  /// <returns>As the overload over a world, with <see cref="BlockLaws.Law.Elapsed"/> set.</returns>
  /// <exception cref="InvalidOperationException">No game install resolves.</exception>
  public static BlockLaws.Law Run(
    string domain,
    IEnumerable<IExDef> defs,
    IReadOnlyList<Assembly> assemblies,
    Action<TestWorld>? prepare,
    System.Func<Block, IEnumerable<FacingLaw.State>>? states,
    System.Func<EnumAxis, AssetLocation>? shafts = null
  )
  {
    IExDef[] given = [.. defs];
    using TestWorld world = BlockLaws.Stand(
      given.OfType<ExBlockDef>(),
      assemblies,
      prepare,
      given.OfType<ExItemDef>()
    );
    var clock = System.Diagnostics.Stopwatch.StartNew();
    return Run(world, domain, states, shafts) with { Elapsed = clock.Elapsed };
  }

  /// <summary>Walks each variant of each block of <paramref name="domain"/> whose entity carries
  /// <see cref="BEBehaviorTurningParts"/>, or is animated and heads a structure with a <see cref="BEBehaviorMPBase"/>,
  /// each on a solid stand-in of its own built to its last construction stage, as built and in each of
  /// <paramref name="states"/>, with a shaft of <paramref name="shafts"/> stood at each port, and judges it as
  /// <see cref="DriveLaw"/> says on client twins.</summary>
  /// <remarks>A port is the empty cell beside a centre crossing of an "mpshaft" node that leads out of the structure;
  /// with no shaft each node of its cells is a run of its own. A walk whose animator draws no element from its run
  /// is no case. A placement, state or walk that throws or logs a warning or an error is a finding.</remarks>
  /// <param name="world">A world holding every variant of the blocks judged, with the "mpshaft" network
  /// registered (<see cref="BlockLaws.Run"/> stands one), able to read the blocks' shapes.</param>
  /// <param name="domain">The domain whose blocks are walked.</param>
  /// <param name="states">The states walked beside built, asked once per variant; null for none.</param>
  /// <param name="shafts">The "mpshaft" shaft block drawn by <see cref="BEBehaviorTurningParts"/> stood at a port on
  /// each axis; null stands none and judges no lip. A code that names no block is a finding.</param>
  /// <returns>The law's blocktypes with a case, walks that found a driven element and findings by code.</returns>
  /// <exception cref="InvalidOperationException">No game install resolves.</exception>
  public static BlockLaws.Law Run(
    TestWorld world,
    string domain,
    System.Func<Block, IEnumerable<FacingLaw.State>>? states = null,
    System.Func<EnumAxis, AssetLocation>? shafts = null
  )
  {
    MpRunAngles.For(world.ClientApi);
    Block solid = BlockLaws.Solid(world);
    var sites = new BlockLaws.Sites();
    var findings = new List<string>();
    var lips = new List<string>();
    int blocks = 0,
      cases = 0;
    foreach (
      IGrouping<string, Block> type in BlockLaws.Blocktypes(world, domain)
    )
    {
      bool driven = false;
      foreach (Block block in type)
      {
        if (block is BlockStructureFiller || InteractionLaw.Unplaceable(block))
          continue;
        string code = block.Code.ToString();
        bool turns = false;
        void Walk(string key, FacingLaw.State? state)
        {
          int logged = world.Log.Entries.Count;
          BlockLaws.EntityCase? step = InteractionLaw.StandUp(
            world,
            block,
            sites.Next(),
            solid,
            null,
            findings
          );
          BEBehaviorTurningParts? turning =
            step?.Entity?.GetBehavior<BEBehaviorTurningParts>();
          if (
            step?.Entity is { } entity
            && (
              turning != null
              || entity.GetBehavior<BEBehaviorAnimatable>() != null
            )
          )
          {
            try
            {
              if (
                entity.GetBehavior<ExRightClickConstructable>()
                  is { } construction
                && !construction.IsComplete
              )
                StructureBreaks.Pay(
                  world,
                  step.At,
                  block,
                  construction,
                  construction.Construction.Stages.Length - 1,
                  StructureBreaks.Payment.CreativeWithCtrl,
                  []
                );
              BlockEntity[] hosts =
                turning == null ? DriveDevices.Hosts(world, entity) : [];
              if (turning == null && hosts.Length == 0)
                return;
              turns = true;
              state?.Set(world, entity);
              if (turning == null)
              {
                Count(
                  DriveDevices.Judge(world, entity, hosts, key, Legs, StartRad)
                );
                return;
              }
              List<DrivePorts.Port> ports =
                shafts == null
                  ? []
                  : DrivePorts.Stand(world, step.At, shafts, findings, key);
              if (ports.Count > 0)
                world.Networks.ListenerTick(world.Accessor, NetworkTick);
              if (!turning.RunAnchors.Any())
                NameRuns(world, step.At, turning);
              Count(Judge(world, entity, key, ports));
            }
            catch (Exception e)
            {
              turns = true;
              findings.Add($"{key} threw {BlockLaws.Describe(e)}");
            }
            finally
            {
              Logged(key, logged);
            }
            return;
          }
          Logged(key, logged);
        }

        void Count(Walked walked)
        {
          if (walked.Elements.Count > 0)
          {
            driven = true;
            cases++;
          }
          findings.AddRange(walked.Findings);
          lips.AddRange(walked.Lips ?? []);
        }

        void Logged(string key, int logged)
        {
          foreach (
            (EnumLogType kind, string message) in world
              .Log.Entries.Skip(logged)
              .ToList()
          )
          {
            world.Log.Expect(kind, message);
            if (kind is EnumLogType.Warning or EnumLogType.Error)
              findings.Add($"{key} logged {kind}: {message}");
          }
        }

        Walk(code, null);
        if (!turns)
          continue;
        foreach (FacingLaw.State state in states?.Invoke(block) ?? [])
          Walk($"{code} {state.Name}", state);
      }
      if (driven)
        blocks++;
    }
    return new BlockLaws.Law(Name, blocks, cases, findings) { Compared = lips };
  }

  /// <summary>The elements a walk found driven and what it found wrong with them.</summary>
  /// <param name="Elements">The driven elements, by name, in joint order; empty when the animator draws none
  /// from the run, or the entity has no run or no animator.</param>
  /// <param name="Findings">One line per driven element drawn off the run's angle, keyed by the code.</param>
  /// <param name="Lips">The ports, as "code face", whose lip the machine and its shaft both drew at every leg of
  /// the walk and were compared.</param>
  internal sealed record Walked(
    IReadOnlyList<string> Elements,
    IReadOnlyList<string> Findings,
    IReadOnlyList<string>? Lips = null
  );

  /// <summary>Walks a twin of <paramref name="server"/> along <see cref="Legs"/> from <see cref="StartRad"/>,
  /// compares each port's lip at the end of each leg with its shaft twin's, then its driven elements with a
  /// fresh twin's stood at that leg's angle.</summary>
  /// <remarks>Every run named to the entity's cells and the shafts' is turned at the same angle and speed. The
  /// client's run angles are left at the last leg's angle, at rest.</remarks>
  /// <param name="world">The world <paramref name="server"/> stands in.</param>
  /// <param name="server">A placed, initialised entity whose <see cref="BEBehaviorTurningParts"/> has its runs
  /// named.</param>
  /// <param name="code">The key each finding starts with.</param>
  /// <param name="ports">The shafts stood against the entity's ports; empty for none.</param>
  internal static Walked Judge(
    TestWorld world,
    BlockEntity server,
    string code,
    IReadOnlyList<DrivePorts.Port> ports
  )
  {
    NodeKey[] own =
    [
      .. server.GetBehavior<BEBehaviorTurningParts>()?.RunAnchors ?? [],
    ];
    if (own.Length == 0)
      return new Walked([], []);
    NodeKey[] anchors =
    [
      .. own.Concat(
          ports.SelectMany(p =>
            p.Shaft.GetBehavior<BEBehaviorTurningParts>()?.RunAnchors ?? []
          )
        )
        .Distinct(),
    ];
    MpRunAngles angles = MpRunAngles.For(world.ClientApi);
    Show(world, angles, anchors, StartRad, 0f);
    var ends = new List<(double Angle, float Speed, float[] Pose)>();
    Dictionary<int, string> joints;
    float[] still;
    HashSet<int> idle;
    var findings = new List<string>();
    var lips = new HashSet<DrivePorts.Port>();
    var lineAt = new List<double?>();
    var machineAt = ports.Select(_ => new List<double?>()).ToArray();
    var shaftAt = ports.Select(_ => new List<double?>()).ToArray();
    ClientTwin walked = Stand(world, server);
    ClientTwin[] shafts = [];
    try
    {
      shafts = [.. ports.Select(p => ClientTwin.Stand(world, p.Shaft)[0])];
      Frames(world, walked, Dt, RestFrames);
      if (walked.Animator is not { } animator || Pose(walked) is not { } rest)
        return new Walked([], []);
      Frames(world, walked, Dt, StillFrames);
      still = Pose(walked)!;
      joints = Joints(animator);
      idle = [.. joints.Keys.Where(j => Gap(rest, still, j) > Tolerance)];
      double angle = StartRad;
      foreach ((float speed, float dt, int frames) in Legs)
      {
        Show(world, angles, anchors, angle, speed);
        Frames(world, walked, dt, frames);
        angle = angles.TryGet(anchors[0], out MpRunAngles.Run run)
          ? run.Angle
          : angle;
        ends.Add((angle, speed, Pose(walked)!));
        float[] model = DrivePorts.Model(walked.Twin);
        string[]? drawnBy = walked
          .Twin.GetBehavior<BEBehaviorAnimatable>()
          ?.animUtil
          is { } util
          ? ConstructedAnimator.DrawnBy(util)
          : null;
        lineAt.Add(angle);
        for (int i = 0; i < ports.Count; i++)
        {
          (double? turned, double? line) = DrivePorts.Angles(
            world,
            animator,
            model,
            drawnBy,
            shafts[i].Twin,
            ports[i]
          );
          machineAt[i].Add(turned);
          shaftAt[i].Add(line);
        }
        for (int i = 0; i < ports.Count; i++)
          if (
            !lips.Contains(ports[i])
            && DrivePorts.Judge(
              world,
              animator,
              model,
              drawnBy,
              shafts[i].Twin,
              ports[i]
            )
              is { } lip
          )
          {
            lips.Add(ports[i]);
            findings.Add(
              $"{code} {lip}: walked to {Number(angle)} rad at {Number(speed)} rad/s"
            );
          }
      }
    }
    finally
    {
      foreach (ClientTwin shaft in shafts)
        world.ReleaseClientTwin(shaft.Twin);
      world.ReleaseClientTwin(walked.Twin);
    }
    var compared = new List<string>();
    double turn = Spread(lineAt);
    if (turn > Turned)
      for (int i = 0; i < ports.Count; i++)
      {
        string at = $"{code} {ports[i].Face.Code}";
        if (machineAt[i].Contains(null) || shaftAt[i].Contains(null))
          continue;
        compared.Add(at);
        if (Spread(machineAt[i]) < DrivePorts.Tolerance)
          findings.Add(
            $"{at} port's lip is drawn at a constant angle while its run turns {Number(turn)} rad"
          );
        if (Spread(shaftAt[i]) < DrivePorts.Tolerance)
          findings.Add(
            $"{at} port's shaft draws its lip at a constant angle while its run turns {Number(turn)} rad"
          );
      }
    int[] driven =
    [
      .. joints
        .Keys.Where(j =>
          !idle.Contains(j) && ends.Any(e => Gap(e.Pose, still, j) > Tolerance)
        )
        .Order(),
    ];
    var off = new HashSet<int>();
    foreach ((double angle, float speed, float[] pose) in ends)
    {
      if (driven.Length == 0)
        break;
      Show(world, angles, anchors, angle, 0f);
      ClientTwin fresh = Stand(world, server);
      float[] stood;
      try
      {
        Frames(world, fresh, Dt, RestFrames + StillFrames);
        stood = Pose(fresh)!;
      }
      finally
      {
        world.ReleaseClientTwin(fresh.Twin);
      }
      foreach (int joint in driven)
      {
        float gap = Gap(pose, stood, joint);
        if (gap > Tolerance && off.Add(joint))
          findings.Add(
            $"{code} draws {joints[joint]} off its run's angle: walked to "
              + $"{Number(angle)} rad at {Number(speed)} rad/s it stands {Number(gap)} off a twin stood at that "
              + "angle"
          );
      }
    }
    return new Walked([.. driven.Select(j => joints[j])], findings, compared);
  }

  /// <summary>The largest turn between two of <paramref name="angles"/>, in rad, each folded to (-pi, pi].</summary>
  private static double Spread(IReadOnlyList<double?> angles)
  {
    double most = 0;
    foreach (double? a in angles)
      foreach (double? b in angles)
        if (a != null && b != null)
          most = Math.Max(most, Math.Abs(DrivePorts.Wrap(a.Value - b.Value)));
    return most;
  }

  /// <summary>Names each "mpshaft" node on the cells of the structure at <paramref name="at"/> to
  /// <paramref name="turning"/> as a run anchored on itself, at ratio 1.</summary>
  private static void NameRuns(
    TestWorld world,
    BlockPos at,
    BEBehaviorTurningParts turning
  )
  {
    BlockPos[] cells = [at, .. BlockLaws.FillersOf(world, at)];
    foreach (
      MpShaftNetwork network in world.Networks.AllNetworks.OfType<MpShaftNetwork>()
    )
    foreach (NodeKey key in network.NodeKeys)
      if (cells.Any(cell => cell.Equals(key.Pos)))
        turning.SetRun(key.Slot, key, 1f);
  }

  /// <summary>Sets every run in <paramref name="anchors"/> to show <paramref name="angle"/> at once, then turning
  /// at <paramref name="speed"/>.</summary>
  private static void Show(
    TestWorld world,
    MpRunAngles angles,
    NodeKey[] anchors,
    double angle,
    float speed
  )
  {
    long now = world.ClientApi.ElapsedMilliseconds;
    angles.Receive(Packet(anchors, angle, 0f), now);
    // A frame long enough for the shown angle to close any gap to the server's.
    angles.Advance(10f, now);
    if (speed != 0f)
      angles.Receive(Packet(anchors, angle, speed), now);
  }

  private static MpRunAnglePacket Packet(
    NodeKey[] anchors,
    double angle,
    float speed
  ) =>
    new()
    {
      X = [.. anchors.Select(a => a.Pos.X)],
      Y = [.. anchors.Select(a => a.Pos.Y)],
      Z = [.. anchors.Select(a => a.Pos.Z)],
      Slot = [.. anchors.Select(a => (int)a.Slot)],
      Angle = [.. anchors.Select(_ => angle)],
      Speed = [.. anchors.Select(_ => speed)],
    };

  private static ClientTwin Stand(TestWorld world, BlockEntity server)
  {
    world.ClientApi.ObjectCache.Remove(ClipTrace.CacheName);
    return ClientTwin.Stand(world, server)[0];
  }

  private static void Frames(
    TestWorld world,
    ClientTwin twin,
    float dt,
    int frames
  )
  {
    for (int i = 0; i < frames; i++)
      world.StepTwinFrame(twin.Twin, dt);
  }

  private static float[]? Pose(ClientTwin twin) =>
    twin.Animator?.TransformationMatrices is { } matrices
      ? [.. matrices]
      : null;

  /// <summary>Each joint above 0 the animator poses, named by the first element found on it.</summary>
  private static Dictionary<int, string> Joints(AnimatorBase animator)
  {
    var joints = new Dictionary<int, string>();
    void Visit(IEnumerable<ElementPose>? poses)
    {
      foreach (ElementPose pose in poses ?? [])
      {
        if (pose.ForElement is { JointId: > 0 } element)
          joints.TryAdd(element.JointId, element.Name);
        Visit(pose.ChildElementPoses);
      }
    }
    Visit(animator.RootPoses);
    return joints;
  }

  private static float Gap(float[] a, float[] b, int joint)
  {
    float gap = 0f;
    for (
      int i = 16 * joint;
      i < 16 * joint + 16 && i < a.Length && i < b.Length;
      i++
    )
      gap = Math.Max(gap, Math.Abs(a[i] - b[i]));
    return gap;
  }

  private static string Number(double value) =>
    value.ToString("0.###", CultureInfo.InvariantCulture);
}
#endif
