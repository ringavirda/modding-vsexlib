using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Storage;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The storage law over itemtypes stored, exempt, neither, and stored for some variants
/// only.</summary>
public class StorageLawTests {
  private static BlockLaws.Law Run(params ExItemDef[] defs) =>
    StorageLaw.Run(defs.Select(d => d.ToJson()), "test");

  private static ExItemDef Stored(string code) =>
    ExItemDef
      .Create("test", code)
      .Behavior(
        "GroundStorable",
        ExStorage.GroundProps(
          ExStorage.Classify(new StorageFacts(8, 8, 2, 1, 1))
        )
      );

  // Fails when the law finds nothing (mutant: the finding for a variant neither stored nor exempt
  // dropped).
  [Fact]
  [PlantedDefect(typeof(StorageLaw), nameof(StorageLaw.Run))]
  public void An_item_neither_stored_nor_exempt_is_named() {
    BlockLaws.Law law = Run(
      Stored("pig"),
      ExStorage.Exempt(ExItemDef.Create("test", "workitem"), "a work item"),
      ExItemDef.Create("test", "loose")
    );
    Assert.Equal(3, law.Blocks);
    Assert.Equal(3, law.Cases);
    Assert.Equal(
      ["test:loose is neither GroundStorable nor exempt with a reason"],
      law.Findings
    );
  }

  // Fails when variants are not resolved one by one (mutant: solveByType skipped, so the by-type
  // behaviour is read for none), or skipVariants is ignored.
  [Fact]
  public void Each_variant_is_judged_by_its_own_keys() {
    ExItemDef def = ExItemDef
      .Create("test", "bar")
      .VariantGroup("size", "short", "long", "huge")
      .SkipVariants("bar-huge")
      .RootKeyByType(
        "behaviorsByType",
        "bar-short",
        new JArray(
          new JObject {
            ["name"] = "GroundStorable",
            ["properties"] = new JObject(),
          }
        )
      );
    BlockLaws.Law law = Run(def);
    Assert.Equal(2, law.Cases);
    Assert.Equal(
      ["test:bar-long is neither GroundStorable nor exempt with a reason"],
      law.Findings
    );
  }

  // Fails when a blank reason passes (mutant: the blank check dropped) or a group with no states is
  // skipped silently.
  [Fact]
  public void A_blank_reason_and_an_unexpandable_group_are_named() {
    BlockLaws.Law law = Run(
      ExItemDef.Create("test", "blank").Attribute(ExStorage.ExemptKey, ""),
      ExItemDef
        .Create("test", "metal")
        .VariantGroupFromProperties("metal", "block/metal")
    );
    Assert.Equal(
      [
        "test:blank is exempt with a blank reason",
        "test:metal has variant groups with no states the law can expand",
      ],
      law.Findings
    );
  }
}
