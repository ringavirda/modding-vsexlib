using System.Collections.Generic;
using ExpandedLib.Testing;
using NSubstitute;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The key a printed info line is the text of.</summary>
public class InfoKeysTests {
  // Fails when a line that is a key is looked up as text, or a template's holes are not read.
  [Fact]
  public void A_line_is_named_by_its_own_key_or_by_the_template_it_fits() {
    TestLang.Init();
    var entries = new Dictionary<string, string> {
      ["test:rolled"] = "<i>Rolled</i> {0} of {1:F0} passes",
      ["test:bare"] = "{0}",
      ["game:vanilla"] = "Rolled 2 of 5 passes",
      ["test:other"] = "Cooled to {0}",
    };
    TestLang.Service.GetAllEntries().Returns(entries);
    try {
      Assert.Equal(["test:given-key"], InfoKeys.Of("test:given-key"));
      Assert.Equal(["test:rolled"], InfoKeys.Of("Rolled 2 of 5 passes"));
      Assert.Empty(InfoKeys.Of("Rolled twice"));
    } finally {
      TestLang
        .Service.GetAllEntries()
        .Returns(new Dictionary<string, string>());
    }
  }
}
