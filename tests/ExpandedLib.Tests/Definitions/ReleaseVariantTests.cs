using System;
using System.Linq;
using ExpandedLib.Definitions;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A withheld variant lands in <c>skipVariants</c> and
/// <see cref="ExReleases.WithheldCodes"/>; its siblings and a shipped release's variants do
/// not.</summary>
[Collection("ExDefinitions")]
public class ReleaseVariantTests : IDisposable {
  private const string Domain = "relvar";
  private readonly ReleaseScope _scope = new();

  public ReleaseVariantTests() =>
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);

  public void Dispose() => _scope.Dispose();

  private static ExBlockDef Wheel() =>
    ExBlockDef
      .Create(Domain, "wheel")
      .VariantGroup("size", "small", "large")
      .VariantGroup("type", "wood", "iron");

  [Fact]
  public void A_withheld_variant_is_skipped_and_listed_and_its_sibling_is_not() {
    ExBlockDef def = Wheel()
      .SkipVariants("*-small-iron")
      .ReleaseVariants("later", "*-large-*");
    ExDefinitions.RegisterBlock(def);

    Assert.Equal(
      ["*-small-iron", "*-large-*"],
      def.ToJson()["skipVariants"]!.Select(t => (string)t!)
    );
    Assert.Equal(
      ["relvar:wheel-large-iron", "relvar:wheel-large-wood"],
      ExReleases.WithheldCodes.Order()
    );
    Assert.Single(ExDefinitions.Blocks);
  }

  [Fact]
  public void A_variant_of_the_shipped_release_adds_nothing() {
    ExBlockDef def = Wheel().ReleaseVariants("alpha", "*-large-*");
    ExDefinitions.RegisterBlock(def);

    Assert.Null(def.ToJson()["skipVariants"]);
    Assert.Empty(ExReleases.WithheldCodes);
  }

  [Fact]
  public void A_domain_qualified_wildcard_of_another_domain_matches_nothing() {
    ExDefinitions.RegisterBlock(
      Wheel().ReleaseVariants("later", "other:wheel-*")
    );

    Assert.Empty(ExReleases.WithheldCodes);
  }

  [Fact]
  public void A_domain_qualified_wildcard_of_the_def_domain_matches() {
    ExDefinitions.RegisterBlock(
      Wheel().ReleaseVariants("later", "relvar:wheel-small-*")
    );

    Assert.Equal(
      ["relvar:wheel-small-iron", "relvar:wheel-small-wood"],
      ExReleases.WithheldCodes.Order()
    );
  }

  [Fact]
  public void A_withheld_item_lists_every_code_of_its_expansion() {
    ExDefinitions.RegisterItem(
      ExItemDef
        .Create(Domain, "ingot")
        .VariantGroup("metal", "tin", "lead")
        .Release("later")
    );

    Assert.Equal(
      ["relvar:ingot-lead", "relvar:ingot-tin"],
      ExReleases.WithheldCodes.Order()
    );
  }

  [Fact]
  public void A_withheld_def_without_variants_lists_its_own_code() {
    ExDefinitions.RegisterItem(
      ExItemDef.Create(Domain, "plain").Release("later")
    );

    Assert.Equal(["relvar:plain"], ExReleases.WithheldCodes);
  }

  [Fact]
  public void A_code_the_def_skips_itself_is_not_listed() {
    ExDefinitions.RegisterItem(
      ExItemDef
        .Create(Domain, "ingot")
        .VariantGroup("metal", "tin", "lead")
        .SkipVariants("*-lead")
        .Release("later")
    );

    Assert.DoesNotContain("relvar:ingot-lead", ExReleases.WithheldCodes);
    Assert.Contains("relvar:ingot-tin", ExReleases.WithheldCodes);
  }
}
