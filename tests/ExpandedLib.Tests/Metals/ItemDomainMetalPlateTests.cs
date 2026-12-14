using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A plate emitted in a non-game domain finds its ingot and work item in that domain, so the
/// handbook's smithing lookup and the anvil's placement do not throw.</summary>
public class ItemDomainMetalPlateTests {
  private static readonly MetalDef Foo = new() {
    Code = "foo",
    MoltenItem = "mymod:ingot-foo",
    GenerateItemFamily = true,
    ItemForms = ["ingot", "plate"],
  };

  private static TestWorld NewWorld() {
    var world = new TestWorld();
    world.RegisterVanillaClasses();
    world.RegisterClasses(typeof(MetalFamilyEmitter).Assembly);
    return world;
  }

  private static Item DefinePlate(TestWorld world) {
    List<ExItemDef> defs = MetalFamilyEmitter.Emit([Foo]).ToList();
    return world
      .DefineItems(defs.Where(d => d.Code == "metalplate"))
      .Single(i => i.Code.Path == "metalplate-foo");
  }

  [Fact]
  public void The_emitted_plate_names_the_domain_plate_class() {
    // Fails when the emitter's plate goes back to vanilla's ItemMetalPlate class.
    ExItemDef plate = MetalFamilyEmitter
      .Emit([Foo])
      .Single(d => d.Code == "metalplate");

    Assert.Equal(
      "exlib.ItemDomainMetalPlate",
      (string?)plate.ToJson()["class"]
    );
    Assert.IsType<ItemDomainMetalPlate>(DefinePlate(NewWorld()));
  }

  [Fact]
  public void A_plate_with_no_ingot_in_its_domain_has_no_recipes_and_places_nothing() {
    // Fails when the ingot or work item is read from the game domain: the lookup returns null and
    // the stack constructor throws.
    TestWorld world = NewWorld();
    var plate = (IAnvilWorkable)DefinePlate(world);
    var stack = new ItemStack((Item)plate);

    Assert.Empty(plate.GetMatchingRecipes(stack));
    Assert.Null(plate.TryPlaceOn(stack, null!));
  }

  [Fact]
  public void A_plate_whose_ingot_exists_matches_the_recipes_that_take_that_ingot() {
    // Fails when the ingot is read from the game domain: the plate then finds no ingot and no recipe.
    TestWorld world = NewWorld();
    var plate = (IAnvilWorkable)DefinePlate(world);
    Item ingot = world.RegisterItem("mymod:ingot-foo");
    Item pin = world.RegisterItem("mymod:pin");
    var registry = new RecipeRegistrySystem();
    registry.StartPre(world.Api);
    world.Mods.Register(registry);
    var ingredient = new CraftingRecipeIngredient {
      Type = EnumItemClass.Item,
      Code = ingot.Code,
    };
    ingredient.ResolvedItemStack = new ItemStack(ingot);
    registry.SmithingRecipes.Add(
      new SmithingRecipe {
        Ingredient = ingredient,
        Output = new JsonItemStack { ResolvedItemstack = new ItemStack(pin) },
      }
    );

    List<SmithingRecipe> found = plate.GetMatchingRecipes(
      new ItemStack((Item)plate)
    );

    Assert.Equal(
      "mymod:pin",
      Assert.Single(found).Output.ResolvedItemstack.Collectible.Code.ToString()
    );
  }
}
