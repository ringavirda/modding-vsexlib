using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Testing;
using Newtonsoft.Json;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The forge draws a family ingot with vanilla's <c>game:ingotpile</c> texture for its metal.</summary>
public class IngotPileTexturesTests {
  private static MetalDef Shipped(string metal) =>
    JsonConvert.DeserializeObject<MetalDef>(
      File.ReadAllText(
        Path.Combine(
          DefinitionGoldens.RepoRoot(),
          "tests",
          "ExpandedLib.Tests",
          "Metals",
          "Fixtures",
          $"{metal}.json"
        )
      )
    )!;

  private static Block Pile() =>
    new() {
      Textures = new Dictionary<string, CompositeTexture> {
        ["iron"] = new CompositeTexture(
          new AssetLocation("game:block/metal/ingot/iron")
        ),
      },
    };

  [Fact]
  public void The_pile_holds_a_texture_for_every_emitted_family_ingot() {
    MetalDef[] metals =
    [
      Shipped("castiron"),
      Shipped("pigiron"),
      Shipped("bessemersteel"),
    ];
    Block pile = Pile();

    IngotPileTextures.Apply(pile, metals);

    foreach (MetalDef metal in MetalFamilyEmitter.IngotMetals(metals)) {
      Assert.True(pile.Textures.ContainsKey(metal.Code!), metal.Code);
      Assert.Equal(
        MetalFamilyEmitter.TextureOf(metal),
        pile.Textures[metal.Code!].Base.ToString()
      );
    }
    Assert.Equal(
      ["bessemersteel", "castiron", "iron", "pigiron"],
      pile.Textures.Keys.Order().ToArray()
    );
  }

  [Fact]
  public void A_metal_with_no_ingot_form_or_no_family_gets_no_texture() {
    MetalDef noIngot = Shipped("castiron");
    noIngot.ItemForms = ["plate"];
    MetalDef noFamily = Shipped("pigiron");
    noFamily.GenerateItemFamily = false;
    Block pile = Pile();

    IngotPileTextures.Apply(pile, [noIngot, noFamily]);

    Assert.Equal(["iron"], pile.Textures.Keys.ToArray());
  }

  [Fact]
  public void A_texture_the_pile_already_has_is_kept() {
    MetalDef iron = Shipped("castiron");
    iron.Code = "iron";
    Block pile = Pile();

    IngotPileTextures.Apply(pile, [iron]);

    Assert.Equal(
      "game:block/metal/ingot/iron",
      pile.Textures["iron"].Base.ToString()
    );
  }
}
