#if GAME_GE_1_22
using System;
using ExpandedLib.DevTools;
using ExpandedLib.Recording;
using ExpandedLib.Registries;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Both sides of <see cref="ExpandedLibModSystem"/> list exlib's recording provider. Runs alone: the
/// system patches the game process-wide.</summary>
[Collection(ExHarmonyCollection.Name)]
public sealed class ExlibRecordingRegistrationTests
{
  // Fails when either side's start leaves exlib's provider off the lists of its API.
  [Fact]
  public void Each_side_start_lists_the_exlib_provider()
  {
    using var world = new TestWorld();
    var exlib = new ExpandedLibModSystem();
    ReflectionHelpers.SetProperty(
      exlib,
      nameof(ModSystem.Mod),
      world.Mods.GetMod("exlib")!
    );
    try
    {
      exlib.Start(world.Api);
      Record.Exception(() => exlib.StartServerSide(world.Api));
      Record.Exception(() => exlib.StartClientSide(world.ClientApi));

      Assert.Same(
        ExlibRecordingParts.Instance,
        Assert.Single(RecordingProviders.Headers(world.Api))
      );
      Assert.Same(
        ExlibRecordingParts.Instance,
        Assert.Single(RecordingProviders.Entries(world.Api))
      );
      Assert.Same(
        ExlibRecordingParts.Instance,
        Assert.Single(RecordingProviders.Headers(world.ClientApi))
      );
      Assert.Same(
        ExlibRecordingParts.Instance,
        Assert.Single(RecordingProviders.Entries(world.ClientApi))
      );
    }
    finally
    {
      ExHarmony.UnpatchAll("exlib");
    }
  }

  // Fails when the system start leaves the recorder's switch off the AllowPlayRecorder config value.
  [Fact]
  public void The_system_start_ties_the_recorder_switch_to_the_config()
  {
    using var world = new TestWorld();
    var exlib = new ExpandedLibModSystem();
    ReflectionHelpers.SetProperty(
      exlib,
      nameof(ModSystem.Mod),
      world.Mods.GetMod("exlib")!
    );
    bool before = ExlibValues.AllowPlayRecorder;
    Func<bool> saved = PlayRecorderModSystem.Allowed;
    try
    {
      PlayRecorderModSystem.Allowed = () => true;
      exlib.Start(world.Api);
      ExlibValues.Edit(c => c.AllowPlayRecorder = false);

      Assert.False(PlayRecorderModSystem.Allowed());
    }
    finally
    {
      ExlibValues.Edit(c => c.AllowPlayRecorder = before);
      PlayRecorderModSystem.Allowed = saved;
      ExHarmony.UnpatchAll("exlib");
    }
  }
}
#endif
