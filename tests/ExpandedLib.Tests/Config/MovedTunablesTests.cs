using ExpandedLib.Industry;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests.Config;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MovedTunablesCollection {
  public const string Name = "MovedTunables";
}

/// <summary>The tunables <see cref="ExlibValues"/> keeps for mods built against 0.8.</summary>
[Collection(MovedTunablesCollection.Name)] // edits the process-wide Industry values
public class MovedTunablesTests {
  // A singleplayer client: the module loads its values and resets no registry.
  private static ICoreClientAPI Client() {
    var api = Substitute.For<ICoreClientAPI>();
    api.Side.Returns(EnumAppSide.Client);
    api.IsSinglePlayer.Returns(true);
    return api;
  }

#pragma warning disable CS0618
  [Fact]
  public void The_kept_getters_start_at_the_Industry_defaults() {
    var coded = new IndustryConfig();
    Assert.Equal(
      (
        coded.LitresPerPipe,
        coded.GasLeakRate,
        coded.LiquidLeakRate,
        coded.EvaporationLitresPerDay
      ),
      (
        ExlibValues.LitresPerPipeSource(),
        ExlibValues.GasLeakRateSource(),
        ExlibValues.LiquidLeakRateSource(),
        ExlibValues.EvaporationLitresPerDaySource()
      )
    );
  }

  [Fact]
  public void The_kept_getters_answer_from_the_Industry_section() {
    new IndustryModule().StartPre(Client());
    try {
      IndustryValues.Edit(c => {
        c.LitresPerPipe = 31f;
        c.GasLeakRate = 9f;
        c.LiquidLeakRate = 11f;
        c.EvaporationLitresPerDay = 51f;
      });
      Assert.Equal(
        (31f, 9f, 11f, 51f),
        (
          ExlibValues.LitresPerPipe,
          ExlibValues.GasLeakRate,
          ExlibValues.LiquidLeakRate,
          ExlibValues.EvaporationLitresPerDay
        )
      );
    } finally {
      IndustryValues.Load(Client()); // the edit is cached on the first client's document
    }
  }
#pragma warning restore CS0618
}
