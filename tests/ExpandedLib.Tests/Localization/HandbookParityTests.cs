using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Parity guard over the handbook page files under <c>assets/{domain}/handbook/</c>. See
/// <see cref="HandbookFiles"/>.</summary>
public class HandbookParityTests {
  // A plain Fact, not [Theory]/[MemberData]: exlib's own case list is legitimately empty.
  [Fact]
  public void Every_handbook_page_is_whole_in_every_language() {
    var problems = new List<string>();
    foreach (string domain in HandbookFiles.Domains())
      problems.AddRange(HandbookFiles.Problems(domain));

    Assert.True(problems.Count == 0, string.Join("\n", problems));
  }
}
