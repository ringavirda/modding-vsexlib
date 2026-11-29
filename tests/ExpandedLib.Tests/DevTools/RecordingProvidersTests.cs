#if GAME_GE_1_22
using System;
using ExpandedLib.DevTools;
using NSubstitute;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins <see cref="RecordingProviders"/>: the set each API keeps, a provider listed once, and the
/// arguments it refuses.</summary>
public sealed class RecordingProvidersTests
{
  // Fails when the providers of every API share one list.
  [Fact]
  public void Two_APIs_keep_separate_sets()
  {
    var server = Substitute.For<ICoreAPI>();
    var client = Substitute.For<ICoreAPI>();
    var headerA = Substitute.For<IRecordingHeaderProvider>();
    var headerB = Substitute.For<IRecordingHeaderProvider>();
    var entryA = Substitute.For<IRecordingEntryProvider>();
    var entryB = Substitute.For<IRecordingEntryProvider>();

    RecordingProviders.Add(server, headerA);
    RecordingProviders.Add(server, entryA);
    RecordingProviders.Add(client, headerB);
    RecordingProviders.Add(client, entryB);

    Assert.Same(headerA, Assert.Single(RecordingProviders.Headers(server)));
    Assert.Same(headerB, Assert.Single(RecordingProviders.Headers(client)));
    Assert.Same(entryA, Assert.Single(RecordingProviders.Entries(server)));
    Assert.Same(entryB, Assert.Single(RecordingProviders.Entries(client)));
    Assert.Empty(RecordingProviders.Headers(Substitute.For<ICoreAPI>()));
    Assert.Empty(RecordingProviders.Entries(Substitute.For<ICoreAPI>()));
  }

  // Fails when an instance added twice is listed twice.
  [Fact]
  public void The_same_instance_added_twice_is_listed_once()
  {
    var api = Substitute.For<ICoreAPI>();
    var header = Substitute.For<IRecordingHeaderProvider>();
    var other = Substitute.For<IRecordingHeaderProvider>();
    var entry = Substitute.For<IRecordingEntryProvider>();

    RecordingProviders.Add(api, header);
    RecordingProviders.Add(api, other);
    RecordingProviders.Add(api, header);
    RecordingProviders.Add(api, entry);
    RecordingProviders.Add(api, entry);

    Assert.Equal([header, other], RecordingProviders.Headers(api));
    Assert.Single(RecordingProviders.Entries(api));
  }

  // Fails when a provider is added to a snapshot already taken, or the snapshot is the live list.
  [Fact]
  public void A_snapshot_does_not_follow_later_additions()
  {
    var api = Substitute.For<ICoreAPI>();
    RecordingProviders.Add(api, Substitute.For<IRecordingHeaderProvider>());
    var before = RecordingProviders.Headers(api);

    RecordingProviders.Add(api, Substitute.For<IRecordingHeaderProvider>());

    Assert.Single(before);
    Assert.Equal(2, RecordingProviders.Headers(api).Count);
  }

  // Fails when either argument goes unchecked.
  [Fact]
  public void A_null_argument_throws()
  {
    var api = Substitute.For<ICoreAPI>();
    var header = Substitute.For<IRecordingHeaderProvider>();
    var entry = Substitute.For<IRecordingEntryProvider>();

    Assert.Throws<ArgumentNullException>(() =>
      RecordingProviders.Add(null!, header)
    );
    Assert.Throws<ArgumentNullException>(() =>
      RecordingProviders.Add(api, (IRecordingHeaderProvider)null!)
    );
    Assert.Throws<ArgumentNullException>(() =>
      RecordingProviders.Add(null!, entry)
    );
    Assert.Throws<ArgumentNullException>(() =>
      RecordingProviders.Add(api, (IRecordingEntryProvider)null!)
    );
  }
}
#endif
