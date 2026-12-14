using System;
using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Industry;
using ExpandedLib.Industry.Helpers;
using ExpandedLib.Machines;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Xunit;
using Scene = ExpandedLib.Tests.HandAssemblyFixTests.Scene;

namespace ExpandedLib.Tests;

/// <summary>The core library's own one-shots (a held step's strike, a hand-assembly action, a paid
/// construction stage) scaled by <see cref="ExSounds.MachineVolume"/> once the industry module has
/// installed its sound seam.</summary>
[Collection(ExSoundsCollection.Name)]
public class MachineSoundTests : IDisposable {
  public MachineSoundTests() => IndustryModule.InstallMachineSound();

  public void Dispose() {
    MachineSound.Player = null;
    ExSounds.MachineVolume = 1f;
  }

  private static float PlayedVolume(TestWorld world) {
    object?[] args = Assert.Single(
      world
        .World.ReceivedCalls()
        .Where(c =>
          c.GetMethodInfo().Name == nameof(IWorldAccessor.PlaySoundAt)
        )
        .Select(c => c.GetArguments())
    );
    return (float)args[^1]!;
  }

#if GAME_GE_1_22
  // Fails when the strike skips MachineVolume (the seam is not used, or the factor is dropped).
  [Fact]
  public void A_strike_is_scaled_by_the_machine_volume()
  {
    using var world = new TestWorld();
    world.World.Side.Returns(EnumAppSide.Client);
    var holder = new EntityItem { World = world.World };
    ExSounds.MachineVolume = 0.5f;

    new EntityCraftEffects(holder).Strike("sounds/effect/anvilhit");

    Assert.Equal(0.175f, PlayedVolume(world), 3);
  }
#endif

  // Fails when a hand-assembly action's sound skips MachineVolume.
  [Fact]
  public void A_hand_assembly_sound_is_scaled_by_the_machine_volume() {
    var scene = Scene.Standing(["ns"]);
    scene.Bolts(10);
    scene.World.World.Side.Returns(EnumAppSide.Client);
    ExSounds.MachineVolume = 0.5f;
    scene.World.World.ClearReceivedCalls();

    Assert.Null(scene.Fix("ns", new BlockPos(64, 15, 64, 0), BlockFacing.UP));

    Assert.Equal(0.5f, PlayedVolume(scene.World), 3);
  }

  // Fails when a paid construction stage's place sound skips MachineVolume.
  [Fact]
  public void A_construction_place_sound_is_scaled_by_the_machine_volume() {
    var world = new TestWorld();
    world.World.Side.Returns(EnumAppSide.Client);
    ExSounds.MachineVolume = 0.5f;

    ConstructionTests.PayPlanks(world);

    Assert.Equal(0.5f, PlayedVolume(world), 3);
  }

#if GAME_GE_1_22
  // Fails when a muted machine volume still plays the strike.
  [Fact]
  public void A_muted_machine_volume_silences_the_strike()
  {
    using var world = new TestWorld();
    world.World.Side.Returns(EnumAppSide.Client);
    var holder = new EntityItem { World = world.World };
    ExSounds.MachineVolume = 0f;

    new EntityCraftEffects(holder).Strike("sounds/effect/anvilhit");

    Assert.Empty(
      world
        .World.ReceivedCalls()
        .Where(c =>
          c.GetMethodInfo().Name == nameof(IWorldAccessor.PlaySoundAt)
        )
    );
  }
#endif
}
