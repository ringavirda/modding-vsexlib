#if GAME_GE_1_22
using System.Collections.Generic;
using System.Threading;
using ExpandedLib.DevTools;
using NSubstitute;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The client and server halves of a recording stamp from one clock, whatever their worlds' clocks read.</summary>
public sealed class RecordingClockTests
{
  private static ICoreAPI Api(long worldMs)
  {
    ICoreAPI api = Substitute.For<ICoreAPI>();
    api.ObjectCache.Returns(new Dictionary<string, object>());
    IWorldAccessor world = Substitute.For<IWorldAccessor>();
    world.ElapsedMilliseconds.Returns(worldMs);
    api.World.Returns(world);
    return api;
  }

  // Fails when a clock reads its world's ElapsedMilliseconds (mutant: RecordingClock.Read answers it): two worlds 62.5 s apart stamp the same moment 62.5 s apart, and a world that stands still stamps nothing.
  [Fact]
  public void Two_halves_over_worlds_62_seconds_apart_stamp_the_same_moment_alike()
  {
    var client = new RecordingClock(Api(162_500));
    var server = new RecordingClock(Api(100_000));

    Thread.Sleep(60);

    Assert.True(client.Now >= 50, $"{client.Now}");
    Assert.InRange(client.Now - server.Now, -20, 20);
  }
}
#endif
