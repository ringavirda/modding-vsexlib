using ExpandedLib.Config;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The <see cref="ExlibConfig.AllowPlayRecorder"/> switch. Fails when its default is true.</summary>
public class ExlibConfigRecorderTests {
  [Fact]
  public void Recorder_switch_defaults_to_off_in_the_config_and_in_ExlibValues_before_Load() {
    Assert.False(new ExlibConfig().AllowPlayRecorder);
    Assert.False(ExlibValues.AllowPlayRecorder);
  }
}
