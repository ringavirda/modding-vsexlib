using System;
using System.Linq;
using System.Runtime.CompilerServices;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The process-wide <see cref="TestLang"/> service keeps no world's assets and a bounded record of its
/// calls.</summary>
public class TestLangTests {
  // Fails under "TestLang without clearing on UseAssetManager": the service's call record then holds the manager.
  [Fact]
  public void Assets_of_a_past_load_are_collected() {
    WeakReference assets = HandAssets();

    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();

    Assert.False(assets.IsAlive);
  }

  // Fails under "TestLang without BoundedCallCollection.Install": the service then keeps every lookup.
  [Fact]
  public void A_long_run_of_lookups_keeps_a_bounded_record() {
    ITranslationService service = TestLang.Service;
    service.ClearReceivedCalls();

    for (int i = 0; i < 3 * BoundedCallCollection.Kept; i++)
      service.Get("key");

    int kept = service.ReceivedCalls().Count();
    service.ClearReceivedCalls();
    Assert.InRange(
      kept,
      BoundedCallCollection.Kept,
      2 * BoundedCallCollection.Kept
    );
  }

  // Hands the service an asset manager as Lang.LoadLanguage does.
  [MethodImpl(MethodImplOptions.NoInlining)]
  private static WeakReference HandAssets() {
    var assets = new AssetManager("", EnumAppSide.Server);
    TestLang.Service.UseAssetManager(assets);
    TestLang.Service.Load(false);
    return new WeakReference(assets);
  }
}
