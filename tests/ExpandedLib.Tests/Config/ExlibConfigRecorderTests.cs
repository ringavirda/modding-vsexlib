using ExpandedLib.Config;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The <see cref="ExlibConfig.AllowPlayRecorder"/> switch. Fails when its default is false.</summary>
public class ExlibConfigRecorderTests {
  [Fact]
  public void Recorder_switch_defaults_to_on_in_the_config_and_in_ExlibValues_before_Load() {
    Assert.True(new ExlibConfig().AllowPlayRecorder);
    Assert.True(ExlibValues.AllowPlayRecorder);
  }
}
