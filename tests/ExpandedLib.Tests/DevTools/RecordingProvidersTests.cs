#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using ExpandedLib.DevTools;
using ExpandedLib.Recording;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins <see cref="RecordingProviders"/>: the set each API keeps, a provider listed once, and the
/// arguments it refuses, and what a recording does with a provider that fails.</summary>
public sealed class RecordingProvidersTests : IDisposable
{
  private readonly RecorderRig _rig = new();

  public void Dispose() => _rig.Dispose();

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

  private sealed class Headers(
    System.Func<IEnumerable<KeyValuePair<string, System.Func<JToken>>>> sections
  ) : IRecordingHeaderProvider
  {
    public IEnumerable<string> Owners(ICoreAPI api) => [];

    public IEnumerable<KeyValuePair<string, System.Func<JToken>>> Sections(
      ICoreAPI api
    ) => sections();
  }

  private sealed class Entries(
    System.Func<IRecordingSink, IRecordingSession?> begin
  ) : IRecordingEntryProvider
  {
    public IRecordingSession? Begin(ICoreAPI api, IRecordingSink sink) =>
      begin(sink);
  }

  private sealed class Session(Action tick) : IRecordingSession
  {
    public int Disposed { get; private set; }

    public void Tick() => tick();

    public void Dispose() => Disposed++;
  }

  private JObject Header() =>
    RecorderHeaders.Build(_rig.World.Api, "all", DateTime.UtcNow, null);

  // Fails when a header section that throws is not caught, or the sections after it are left out.
  [Fact]
  public void A_section_that_throws_is_written_as_an_error()
  {
    RecordingProviders.Add(
      _rig.World.Api,
      new Headers(() =>
        [
          new(
            "broken",
            () => throw new InvalidOperationException("no reading")
          ),
          new("fine", () => new JValue(7)),
        ]
      )
    );

    JObject header = Header();

    Assert.Equal("no reading", (string?)header["broken"]!["error"]);
    Assert.Equal(7, (int?)header["fine"]);
    Assert.NotNull(header["harmony"]);
  }

  // Fails when a provider's key replaces one the header already holds.
  [Fact]
  public void A_key_the_header_holds_is_left_out()
  {
    _rig.World.Log.Expect(EnumLogType.Warning, "already held");
    RecordingProviders.Add(
      _rig.World.Api,
      new Headers(() => [new("choice", () => new JValue("taken"))])
    );

    JObject header = Header();

    Assert.Equal("all", (string?)header["choice"]);
  }

  // Fails when the provider sections come after harmony, or the exlib config section is not in the header.
  [Fact]
  public void Provider_sections_come_before_harmony()
  {
    RecordingProviders.Add(
      _rig.World.Api,
      new Headers(() => [new("extra", () => new JValue(1))])
    );

    List<string> keys = [.. Header().Properties().Select(p => p.Name)];

    Assert.True(keys.IndexOf("config") < keys.IndexOf("extra"));
    Assert.True(keys.IndexOf("extra") < keys.IndexOf("harmony"));
  }

  // Fails when a session whose Tick throws is called again, or is not disposed.
  [Fact]
  public void A_session_that_throws_is_dropped_after_the_first_failure()
  {
    _rig.World.Log.Expect(EnumLogType.Error, "tick failed");
    int ticks = 0;
    var session = new Session(() =>
    {
      ticks++;
      throw new InvalidOperationException("tick failed");
    });
    RecordingProviders.Add(_rig.World.Api, new Entries(_ => session));
    _rig.Begin();

    _rig.Pass(3);

    Assert.Equal(1, ticks);
    Assert.Equal(1, session.Disposed);
  }

  // Fails when a provider whose Begin throws stops the recording or the providers after it.
  [Fact]
  public void A_Begin_that_throws_leaves_the_rest_recording()
  {
    _rig.World.Log.Expect(EnumLogType.Error, "begin failed");
    int ticks = 0;
    RecordingProviders.Add(
      _rig.World.Api,
      new Entries(_ => throw new InvalidOperationException("begin failed"))
    );
    RecordingProviders.Add(
      _rig.World.Api,
      new Entries(_ => new Session(() => ticks++))
    );
    _rig.Begin();

    _rig.Pass();

    Assert.True(ticks > 0);
  }

  // Fails when a written entry lacks kind first, t, its fields or a trailing costMs.
  [Fact]
  public void A_written_entry_is_sent_with_kind_t_and_cost()
  {
    IRecordingSink? held = null;
    RecordingProviders.Add(
      _rig.World.Api,
      new Entries(sink =>
      {
        held = sink;
        return new Session(() => { });
      })
    );
    _rig.Begin();

    held!.Write("probe", new JObject { ["value"] = 3 });
    _rig.Pass();

    JObject entry = _rig.Last("probe");
    Assert.Equal(
      ["kind", "t", "value", "costMs"],
      entry.Properties().Select(p => p.Name)
    );
    Assert.Equal(3, (int?)entry["value"]);
  }

  // Fails when a server entry's costMs counts the wait in the queue until the drain.
  [Fact]
  public void A_queued_entry_cost_leaves_out_the_wait_for_the_drain()
  {
    IRecordingSink? held = null;
    RecordingProviders.Add(
      _rig.World.Api,
      new Entries(sink =>
      {
        held = sink;
        return new Session(() => { });
      })
    );
    _rig.Begin();

    held!.Write("probe", new JObject(), Stopwatch.GetTimestamp());
    Thread.Sleep(50);
    _rig.Pass();

    Assert.True((double)_rig.Last("probe")["costMs"]! < 25);
  }

  // Fails when the sink accepts an empty kind, a null body or a field it writes itself.
  [Fact]
  public void The_sink_refuses_what_it_writes_itself()
  {
    IRecordingSink? held = null;
    RecordingProviders.Add(
      _rig.World.Api,
      new Entries(sink =>
      {
        held = sink;
        return null;
      })
    );
    _rig.Begin();

    Assert.Throws<ArgumentException>(() => held!.Write("", []));
    Assert.Throws<ArgumentNullException>(() => held!.Write("probe", null!));
    foreach (string reserved in new[] { "kind", "t", "costMs" })
      Assert.Throws<ArgumentException>(() =>
        held!.Write("probe", new JObject { [reserved] = 1 })
      );
  }
}
#endif
