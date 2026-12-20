using System;
using ExpandedLib.FastForwarding;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Helpers;

/// <summary>Shared catalogue of particle effects. No method does side-checking: spawn on the
/// server to broadcast, or on the client to show locally.</summary>
public static class ExParticles {
  /// <summary>White vapour (steam / pressurised air venting).</summary>
  public static readonly int Vapor = ColorUtil.ToRgba(130, 235, 235, 240);

  /// <summary>Dark soot (combustion exhaust plume out of a chimney neck).</summary>
  public static readonly int Exhaust = ColorUtil.ToRgba(150, 45, 45, 45);

  /// <summary>Pale grey wisp (pressurised gas hissing out of a leak).</summary>
  public static readonly int GasLeakTint = ColorUtil.ToRgba(150, 200, 200, 200);

  /// <summary>Translucent blue (water droplets / splashes).</summary>
  public static readonly int Water = ColorUtil.ToRgba(210, 60, 110, 190);

  /// <summary>Grey furnace/refining smoke (smoke stack, bessemer, cowper exhaust).</summary>
  public static readonly int Smoke = ColorUtil.ToRgba(200, 80, 80, 80);

  /// <summary>Warm orange glow spark (cowper stove combustion).</summary>
  public static readonly int GlowSpark = ColorUtil.ToRgba(200, 255, 150, 50);

  /// <summary>Hot orange metal spark (a pour landing).</summary>
  public static readonly int MetalSpark = ColorUtil.ToRgba(255, 255, 169, 83);

  /// <summary>Dark falling dust (hopper bell dumping its charge).</summary>
  public static readonly int Dust = ColorUtil.ToRgba(255, 60, 60, 60);

  /// <summary>Faint, semi-transparent pale wisp - ambient air drawn into the air blower's cylinder.</summary>
  public static readonly int AirTint = ColorUtil.ToRgba(70, 225, 225, 230);

  /// <summary>Yellow-orange ember spark off a burning fuel bed, the game's <c>smallMetalSparks</c>.</summary>
  public static readonly int Ember = ColorUtil.ToRgba(255, 255, 150, 0);

  /// <summary>Dark smoke off a burning fuel bed, the game's coal-pile smoke.</summary>
  public static readonly int CoalSmoke = ColorUtil.ToRgba(150, 40, 40, 40);

  // The air above which the forge throws its blown sparks and smoke; at or below it a fire shows the coal pile's.
  private const float BlownAir = 0.15f;

  // The forge multiplies its stroke's air by this each 50 ms client tick (BEForge.OnClientTick).
  private const float ForgeAirDecayPerTick = 0.97f;

  // A held air throws the mean of one bellows stroke's decay, not its first tick's peak: the stroke's sparks,
  // 250 x air^3 a 50 ms tick from air 1 until it falls to BlownAir, spread over its ticks. About 0.18.
  private static readonly float HeldSparkShare = StrokeSparkShare();

  private static float StrokeSparkShare() {
    float air = 1f;
    float sparks = 0f;
    int ticks = 0;
    while (air > BlownAir) {
      sparks += air * air * air;
      air *= ForgeAirDecayPerTick;
      ticks++;
    }
    return sparks / ticks;
  }

  /// <summary>Builds a <see cref="SimpleParticleProperties"/> from the given bounds, velocity and
  /// timing and spawns it.</summary>
  public static void Spawn(
    IWorldAccessor world,
    int color,
    Vec3d minPos,
    Vec3d maxPos,
    Vec3f minVelocity,
    Vec3f maxVelocity,
    float minQuantity,
    float maxQuantity,
    float lifeLength,
    float gravityEffect,
    float minSize,
    float maxSize,
    EnumParticleModel model = EnumParticleModel.Quad,
    EvolvingNatFloat? opacityEvolve = null,
    EvolvingNatFloat? sizeEvolve = null,
    bool shouldDieInLiquid = false
  ) =>
    Spawn(
      world,
      color,
      minPos,
      maxPos,
      minVelocity,
      maxVelocity,
      minQuantity,
      maxQuantity,
      lifeLength,
      gravityEffect,
      minSize,
      maxSize,
      model,
      opacityEvolve,
      sizeEvolve,
      shouldDieInLiquid,
      (byte)0
    );

  /// <summary><see cref="Spawn(IWorldAccessor, int, Vec3d, Vec3d, Vec3f, Vec3f, float, float, float, float, float, float, EnumParticleModel, EvolvingNatFloat?, EvolvingNatFloat?, bool)"/>
  /// with the particles' shader flags.</summary>
  /// <param name="vertexFlags">The particle vertex flags; the glow lives in the low bits (0 is unlit, 128 the brightest).</param>
  public static void Spawn(
    IWorldAccessor world,
    int color,
    Vec3d minPos,
    Vec3d maxPos,
    Vec3f minVelocity,
    Vec3f maxVelocity,
    float minQuantity,
    float maxQuantity,
    float lifeLength,
    float gravityEffect,
    float minSize,
    float maxSize,
    EnumParticleModel model,
    EvolvingNatFloat? opacityEvolve,
    EvolvingNatFloat? sizeEvolve,
    bool shouldDieInLiquid,
    byte vertexFlags
  ) {
    if (FastForward.Replaying)
      return;
    var particles = new SimpleParticleProperties(
      minQuantity,
      maxQuantity,
      color,
      minPos,
      maxPos,
      minVelocity,
      maxVelocity,
      lifeLength,
      gravityEffect,
      minSize,
      maxSize,
      model
    ) {
      ShouldDieInLiquid = shouldDieInLiquid,
      VertexFlags = vertexFlags,
    };
    // Set only when supplied; presets without an evolve keep the engine default.
    if (opacityEvolve.HasValue)
      particles.OpacityEvolve = opacityEvolve.Value;
    if (sizeEvolve.HasValue)
      particles.SizeEvolve = sizeEvolve.Value;
    world.SpawnParticles(particles);
  }

  /// <summary>Spawns a quad cloud with its evolutions and shader flags, optionally passing through terrain and
  /// propelled by its own velocity. Nothing while replaying.</summary>
  /// <param name="vertexFlags">The particle vertex flags; the glow lives in the low bits (0 is unlit, 128 the brightest).</param>
  /// <param name="terrainCollision">False when the quads pass through blocks.</param>
  /// <param name="selfPropelled">True when each quad keeps moving at its own velocity instead of the wind's.</param>
  public static void Quads(
    IWorldAccessor world,
    int color,
    Vec3d minPos,
    Vec3d maxPos,
    Vec3f minVelocity,
    Vec3f maxVelocity,
    float minQuantity,
    float maxQuantity,
    float lifeLength,
    float gravityEffect,
    float minSize,
    float maxSize,
    EvolvingNatFloat opacityEvolve,
    EvolvingNatFloat sizeEvolve,
    byte vertexFlags = 0,
    bool terrainCollision = true,
    bool selfPropelled = false
  ) {
    if (FastForward.Replaying)
      return;
    world.SpawnParticles(
      new SimpleParticleProperties(
        minQuantity,
        maxQuantity,
        color,
        minPos,
        maxPos,
        minVelocity,
        maxVelocity,
        lifeLength,
        gravityEffect,
        minSize,
        maxSize,
        EnumParticleModel.Quad
      ) {
        WithTerrainCollision = terrainCollision,
        SelfPropelled = selfPropelled,
        VertexFlags = vertexFlags,
        OpacityEvolve = opacityEvolve,
        SizeEvolve = sizeEvolve,
      }
    );
  }

  /// <summary>Bright orange metal sparks thrown up from a world point where a pour lands, after the
  /// game's <c>bigMetalSparks</c>: hotter metal throws them faster and glows brighter.</summary>
  /// <param name="world">The world the particles spawn in.</param>
  /// <param name="pos">World point of the landing.</param>
  /// <param name="temperatureC">Metal temperature in C; speed scales from 0.3 up to 440 C to 1 at 1000 C, glow from 48 up to 818 C to 128 from 898 C.</param>
  public static void MetalSparks(
    IWorldAccessor world,
    Vec3d pos,
    float temperatureC
  ) {
    float speed = GameMath.Clamp((temperatureC - 200f) / 800f, 0.3f, 1f);
    Spawn(
      world,
      MetalSpark,
      pos.AddCopy(-0.25, 0.0, -0.25),
      pos.AddCopy(0.25, 0.0, 0.25),
      new Vec3f(-3f * speed, 1f * speed, -3f * speed),
      new Vec3f(3f * speed, 8f * speed, 3f * speed),
      1,
      1,
      0.5f,
      1f,
      0.25f,
      0.25f,
      EnumParticleModel.Quad,
      null,
      null,
      false,
      (byte)GameMath.Clamp((int)temperatureC - 770, 48, 128)
    );
  }

  /// <summary>World-space centre of <paramref name="face"/> on the block at <paramref name="pos"/>.</summary>
  public static Vec3d FaceCenter(BlockPos pos, BlockFacing face) =>
    new(
      pos.X + 0.5 + face.Normali.X * 0.5,
      pos.Y + 0.5 + face.Normali.Y * 0.5,
      pos.Z + 0.5 + face.Normali.Z * 0.5
    );

  /// <summary>Velocity directed out of <paramref name="face"/> at <paramref name="speed"/>, offset on every axis by <paramref name="spread"/>.</summary>
  public static Vec3f OutVel(BlockFacing face, float speed, float spread) =>
    new(
      face.Normali.X * speed + spread,
      face.Normali.Y * speed + spread,
      face.Normali.Z * speed + spread
    );

  /// <summary>Plume colour for a gas type. Returns <c>null</c> for plain air when
  /// <paramref name="ventAir"/> is <c>false</c>.</summary>
  public static int? GasColor(string gasType, bool ventAir = true) =>
    gasType == "Exhaust" ? Exhaust
    : gasType == "Air" && !ventAir ? null
    : Vapor;

  /// <summary>Largest initial size of a smoke or plume quad; a bigger request is spawned as
  /// this size and proportionally more particles.</summary>
  public const float MaxPlumeQuadSize = 0.5f;

  /// <summary>
  /// Box-bounded rising plume (furnace/refining smoke and glow) - an alias over <see cref="Spawn"/>
  /// with the model fixed to Quad. Sizes above <see cref="MaxPlumeQuadSize"/> are capped to it and
  /// the quantities scale by the cap ratio (at most 6x), so a plume reads as many small quads.
  /// </summary>
  public static void RisingPlume(
    IWorldAccessor world,
    int color,
    Vec3d minPos,
    Vec3d maxPos,
    Vec3f minVelocity,
    Vec3f maxVelocity,
    float minQuantity,
    float maxQuantity,
    float lifeLength,
    float gravityEffect,
    float minSize,
    float maxSize,
    EvolvingNatFloat? opacityEvolve = null,
    EvolvingNatFloat? sizeEvolve = null
  ) {
    float scale =
      maxSize > MaxPlumeQuadSize
        ? Math.Min(maxSize / MaxPlumeQuadSize, 6f)
        : 1f;
    Spawn(
      world,
      color,
      minPos,
      maxPos,
      minVelocity,
      maxVelocity,
      minQuantity * scale,
      maxQuantity * scale,
      lifeLength,
      gravityEffect,
      Math.Min(minSize, MaxPlumeQuadSize),
      Math.Min(maxSize, MaxPlumeQuadSize),
      EnumParticleModel.Quad,
      opacityEvolve,
      sizeEvolve
    );
  }

  /// <summary>
  /// Rising smoke plume out of the top of a chimney that is drawing gas from a network -
  /// dark for exhaust, white for air / steam vapour. Many small quads centred on the chimney bore.
  /// </summary>
  public static void ChimneySmoke(
    IWorldAccessor world,
    BlockPos chimneyPos,
    string gasType
  ) =>
    Spawn(
      world,
      gasType == "Exhaust" ? Exhaust : Vapor,
      new Vec3d(chimneyPos.X + 0.4, chimneyPos.Y + 0.85, chimneyPos.Z + 0.4),
      new Vec3d(chimneyPos.X + 0.6, chimneyPos.Y + 1.0, chimneyPos.Z + 0.6),
      new Vec3f(-0.03f, 0.2f, -0.03f),
      new Vec3f(0.03f, 0.5f, 0.03f),
      8,
      12,
      2.5f,
      -0.05f,
      0.2f,
      MaxPlumeQuadSize,
      EnumParticleModel.Quad,
      new EvolvingNatFloat(EnumTransformFunction.LINEAR, -80f),
      new EvolvingNatFloat(EnumTransformFunction.LINEAR, 0.5f)
    );

  /// <summary>
  /// Short-lived white steam plume rising out of the top of <paramref name="cell"/>
  /// (an open boiler lid or steam-outlet neck). <paramref name="count"/> sets the density.
  /// </summary>
  public static void SteamPlume(IWorldAccessor world, BlockPos cell, int count) {
    var rnd = world.Rand;
    for (int i = 0; i < count; i++) {
      Vec3d p = new(
        cell.X + 0.5 + (rnd.NextDouble() - 0.5) * 0.5,
        cell.Y + 0.9 + rnd.NextDouble() * 0.25,
        cell.Z + 0.5 + (rnd.NextDouble() - 0.5) * 0.5
      );
      Spawn(
        world,
        Vapor,
        p,
        p.AddCopy(0.0, 0.5, 0.0),
        new Vec3f(-0.05f, 0.1f, -0.05f),
        new Vec3f(0.05f, 0.4f, 0.05f),
        1,
        1,
        2.0f,
        -0.02f,
        0.3f,
        0.8f,
        EnumParticleModel.Quad,
        new EvolvingNatFloat(EnumTransformFunction.LINEAR, -180f),
        new EvolvingNatFloat(EnumTransformFunction.LINEAR, 1.5f),
        shouldDieInLiquid: true
      );
    }
  }

  /// <summary>
  /// A tight white steam burst from a world point - the engine cylinder's power-stroke puff (or a
  /// hard vent while over pressure). <paramref name="count"/> sets the density.
  /// </summary>
  public static void SteamPuff(IWorldAccessor world, Vec3d pos, int count) =>
    Spawn(
      world,
      Vapor,
      pos.AddCopy(-0.1, 0.0, -0.1),
      pos.AddCopy(0.1, 0.12, 0.1),
      new Vec3f(-0.1f, 0.35f, -0.1f),
      new Vec3f(0.1f, 0.8f, 0.1f),
      count,
      count,
      0.8f,
      -0.03f,
      0.25f,
      0.6f,
      EnumParticleModel.Quad,
      new EvolvingNatFloat(EnumTransformFunction.LINEAR, -200f),
      new EvolvingNatFloat(EnumTransformFunction.LINEAR, 1.5f),
      shouldDieInLiquid: true
    );

  /// <summary>A short downdraft of faint air wisps drawn into the air blower's cylinder on the
  /// intake stroke. <paramref name="count"/> sets the density.</summary>
  public static void AirInhale(IWorldAccessor world, Vec3d mouth, int count) =>
    Spawn(
      world,
      AirTint,
      mouth.AddCopy(-0.22, 0.0, -0.22),
      mouth.AddCopy(0.22, 0.18, 0.22),
      new Vec3f(-0.05f, -0.55f, -0.05f),
      new Vec3f(0.05f, -0.95f, 0.05f),
      count,
      count,
      0.6f,
      0.04f,
      0.25f,
      0.55f,
      EnumParticleModel.Quad,
      new EvolvingNatFloat(EnumTransformFunction.LINEAR, -160f),
      new EvolvingNatFloat(EnumTransformFunction.LINEAR, -0.9f)
    );

  /// <summary>
  /// A dense fading cloud of dark smoke from a world point - a machine bursting.
  /// <paramref name="count"/> sets the density.
  /// </summary>
  public static void SmokeCloud(IWorldAccessor world, Vec3d pos, int count) =>
    Spawn(
      world,
      Smoke,
      pos.AddCopy(-0.3, -0.2, -0.3),
      pos.AddCopy(0.3, 0.3, 0.3),
      new Vec3f(-1.2f, 0.2f, -1.2f),
      new Vec3f(1.2f, 1.6f, 1.2f),
      count,
      count,
      2.5f,
      -0.04f,
      0.6f,
      1.4f,
      EnumParticleModel.Quad,
      new EvolvingNatFloat(EnumTransformFunction.LINEAR, -60f),
      new EvolvingNatFloat(EnumTransformFunction.LINEAR, 2.5f)
    );

  /// <summary>
  /// Pale grey gas wisp hissing out of one open connector face (a leak).
  /// <paramref name="intensity"/> (0..1) scales density with the bleed rate.
  /// </summary>
  public static void GasLeak(
    IWorldAccessor world,
    BlockPos pos,
    BlockFacing face,
    float intensity = 1f
  ) {
    float t = GameMath.Clamp(intensity, 0f, 1f);
    Vec3d center = FaceCenter(pos, face);
    Spawn(
      world,
      GasLeakTint,
      center.AddCopy(-0.1, -0.1, -0.1),
      center.AddCopy(0.1, 0.1, 0.1),
      OutVel(face, 1.5f, -0.2f),
      OutVel(face, 2.5f, 0.2f),
      GameMath.Lerp(1f, 6f, t),
      GameMath.Lerp(2f, 12f, t),
      0.5f,
      -0.05f,
      0.2f,
      0.5f,
      EnumParticleModel.Quad,
      new EvolvingNatFloat(EnumTransformFunction.LINEAR, -150f)
    );
  }

  /// <summary>
  /// Gas venting out of a face under pressure (a pressure valve's open output side) -
  /// white for steam, dark for exhaust, nothing at all for plain air.
  /// </summary>
  public static void GasVent(
    IWorldAccessor world,
    BlockPos pos,
    BlockFacing face,
    string gasType
  ) {
    if (GasColor(gasType, ventAir: false) is not int color)
      return;

    Vec3d center = FaceCenter(pos, face);
    Spawn(
      world,
      color,
      center.AddCopy(-0.1, -0.1, -0.1),
      center.AddCopy(0.1, 0.1, 0.1),
      OutVel(face, 0.6f, -0.05f),
      OutVel(face, 1.2f, 0.05f),
      2,
      3,
      2.0f,
      -0.05f,
      0.4f,
      1.2f,
      EnumParticleModel.Quad,
      new EvolvingNatFloat(EnumTransformFunction.LINEAR, -100f),
      new EvolvingNatFloat(EnumTransformFunction.LINEAR, 1.2f)
    );
  }

  /// <summary>
  /// Heavy blue water droplets sprayed out of one open face - a leaking liquid line or a pressure
  /// valve spilling water. Pair with <see cref="ExSounds.SplashSound"/> once per spill.
  /// </summary>
  public static void WaterJet(
    IWorldAccessor world,
    BlockPos pos,
    BlockFacing face,
    float intensity = 1f
  ) {
    float t = GameMath.Clamp(intensity, 0f, 1f);
    Vec3d center = FaceCenter(pos, face);
    Spawn(
      world,
      Water,
      center.AddCopy(-0.1, -0.1, -0.1),
      center.AddCopy(0.1, 0.1, 0.1),
      OutVel(face, 1.2f, -0.15f),
      OutVel(face, 2.0f, 0.15f),
      GameMath.Lerp(1f, 8f, t),
      GameMath.Lerp(3f, 16f, t),
      0.8f,
      1.0f,
      0.18f,
      0.45f,
      EnumParticleModel.Cube,
      shouldDieInLiquid: true
    );
  }

  /// <summary>
  /// Blue water splash pooling out of the top of <paramref name="cell"/> - condensate
  /// (engine outlet) with nowhere to drain.
  /// </summary>
  public static void WaterSpill(IWorldAccessor world, BlockPos cell) {
    var pos = new Vec3d(cell.X + 0.5, cell.Y + 0.1, cell.Z + 0.5);
    Spawn(
      world,
      Water,
      pos.AddCopy(-0.25, 0.0, -0.25),
      pos.AddCopy(0.25, 0.15, 0.25),
      new Vec3f(-0.4f, 0.1f, -0.4f),
      new Vec3f(0.4f, 0.5f, 0.4f),
      7,
      11,
      1.0f,
      0.3f,
      0.2f,
      0.45f,
      EnumParticleModel.Cube,
      shouldDieInLiquid: true
    );
  }

  /// <summary>
  /// Dark dust raining out of the bottom of <paramref name="pos"/> - the hopper bell dropping its
  /// charge into the furnace shaft.
  /// </summary>
  // maxSize is 0, below minSize, and the model stays the Quad default.
  public static void FallingDust(IWorldAccessor world, BlockPos pos) =>
    Spawn(
      world,
      Dust,
      new Vec3d(pos.X + 0.3, pos.Y - 0.2, pos.Z + 0.3),
      new Vec3d(pos.X + 0.7, pos.Y - 0.2, pos.Z + 0.7),
      new Vec3f(-0.2f, -2f, -0.2f),
      new Vec3f(0.2f, -4f, 0.2f),
      20,
      30,
      1.5f,
      0.5f,
      1.2f,
      0f,
      EnumParticleModel.Quad
    );

  /// <summary>Ember sparks off a burning fuel bed in the box from <paramref name="minPos"/> to
  /// <paramref name="maxPos"/>, after the game's forge: a still fire throws the burning coal pile's few
  /// sparks every way; blown above 0.15, the forge's sparks rise at 1 to 4 m/s, thrown along
  /// <paramref name="blow"/>. The air is held, so a blown call throws <c>250 x air^3</c> scaled to the mean tick of a
  /// bellows stroke's decay rather than its peak. Quantities are one 50 ms forge tick's; nothing while replaying.</summary>
  /// <param name="world">The world the particles spawn in.</param>
  /// <param name="minPos">Low corner of the spawn box, world coordinates.</param>
  /// <param name="maxPos">High corner of the spawn box, world coordinates.</param>
  /// <param name="air">Air through the fire, a share from 0 (still) to 1 (full blast, the forge's
  /// <c>extraOxygenRateRender</c> at its cap); clamped to that range.</param>
  /// <param name="blow">Horizontal unit direction the air blows; null blows straight up.</param>
  public static void FireSparks(
    IWorldAccessor world,
    Vec3d minPos,
    Vec3d maxPos,
    float air,
    Vec3f? blow = null
  ) {
    float a = GameMath.Clamp(air, 0f, 1f);
    bool blown = a > BlownAir;
    float bx = blow?.X ?? 0f;
    float bz = blow?.Z ?? 0f;
    SpawnFire(
      world,
      new SimpleParticleProperties(
        blown ? a * a * a * 250f * HeldSparkShare : 0.2f,
        blown ? a * a * a * 250f * HeldSparkShare : 1f,
        Ember,
        minPos,
        maxPos,
        blown ? new Vec3f(bx * 0.5f, 1f, bz * 0.5f) : new Vec3f(-3f, 0.5f, -3f),
        blown ? new Vec3f(bx, 4f, bz) : new Vec3f(3f, 3f, 3f),
        0.1f,
        1f,
        0.2f,
        0.25f,
        EnumParticleModel.Cube
      ) {
        WithTerrainCollision = false,
        VertexFlags = 150,
        SizeEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -0.2f),
      }
    );
  }

  /// <summary>Smoke off a burning fuel bed in the box from <paramref name="minPos"/> to
  /// <paramref name="maxPos"/>, after the game's forge: a still fire smokes as the burning coal pile,
  /// a quarter quad a call drifting up for 2 s; blown above 0.15, the forge's quick puffs, one quad a
  /// call at full blast, rising 0.25 to 0.75 m/s for 0.5 s and drifting along <paramref name="blow"/>.
  /// Nothing while replaying.</summary>
  /// <param name="world">The world the particles spawn in.</param>
  /// <param name="minPos">Low corner of the spawn box, world coordinates.</param>
  /// <param name="maxPos">High corner of the spawn box, world coordinates.</param>
  /// <param name="air">Air through the fire, a share from 0 (still) to 1 (full blast); clamped to that range.</param>
  /// <param name="blow">Horizontal direction the air blows, drifting a blown smoke along it; null blows straight up.
  /// A still fire ignores it.</param>
  public static void FireSmoke(
    IWorldAccessor world,
    Vec3d minPos,
    Vec3d maxPos,
    float air,
    Vec3f? blow = null
  ) {
    float a = GameMath.Clamp(air, 0f, 1f);
    bool blown = a > BlownAir;
    float bx = blow?.X ?? 0f;
    float bz = blow?.Z ?? 0f;
    float quantity = Math.Max(0.25f, a);
    SpawnFire(
      world,
      new SimpleParticleProperties(
        quantity,
        quantity,
        CoalSmoke,
        minPos,
        maxPos,
        blown
          ? new Vec3f(-0.125f + (bx * 0.25f), 0.25f, -0.125f + (bz * 0.25f))
          : new Vec3f(-1 / 32f, 0.1f, -1 / 32f),
        blown
          ? new Vec3f(0.125f + (bx * 0.75f), 0.75f, 0.125f + (bz * 0.75f))
          : new Vec3f(1 / 32f, 0.1f, 1 / 32f),
        blown ? 0.5f : 2f,
        -0.025f / 4,
        0.2f,
        1f,
        EnumParticleModel.Quad
      ) {
        SizeEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -0.25f),
        OpacityEvolve = EvolvingNatFloat.create(
          EnumTransformFunction.QUADRATIC,
          blown ? -16f : -15f
        ),
      }
    );
  }

  private static void SpawnFire(
    IWorldAccessor world,
    SimpleParticleProperties particles
  ) {
    if (FastForward.Replaying)
      return;
    particles.SelfPropelled = true;
    world.SpawnParticles(particles);
  }
}
