using System.Linq;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace ExpandedLib.Tests;

/// <summary>A world of grade ladder members: an iron ladder of three grades (durability 1.00, 1.15,
/// 1.30; speed and attack 1.00, 1.05, 1.10) over <c>test:*-iron</c>, a steel ladder of two over
/// <c>test:*-steel</c>, and items on and off them. Loads the shared ladders and clears them on dispose.</summary>
internal sealed class GradeFixture : System.IDisposable {
  public const string IronJson = """
    {
      "code": "iron",
      "grades": [
        { "grade": 1, "name": "test:grade-iron-1", "durability": 1.0, "speed": 1.0, "attack": 1.0 },
        { "grade": 2, "name": "test:grade-iron-2", "durability": 1.15, "speed": 1.05, "attack": 1.05 },
        { "grade": 3, "name": "test:grade-iron-3", "durability": 1.3, "speed": 1.1, "attack": 1.1 }
      ],
      "members": [ "test:*-iron" ]
    }
    """;

  public const string SteelJson = """
    {
      "code": "steel",
      "grades": [
        { "grade": 1, "name": "test:grade-steel-1", "durability": 1.0, "speed": 1.0, "attack": 1.0 },
        { "grade": 2, "name": "test:grade-steel-2", "durability": 1.2, "speed": 1.2, "attack": 1.2 }
      ],
      "members": [ "test:*-steel" ]
    }
    """;

  public TestWorld World { get; } = new();

  public Item Ingot { get; }
  public Item Head { get; }
  public Item Pickaxe { get; }
  public Item Armour { get; }
  public Item SteelIngot { get; }
  public Item Stick { get; }

  public GradeFixture(bool attach = true) {
    Ingot = World.RegisterItem("test:ingot-iron");
    Head = World.RegisterItem("test:pickaxehead-iron");
    Head.AttackPower = 2f;
    Pickaxe = World.RegisterItem("test:pickaxe-iron");
    Pickaxe.Durability = 1000;
    Pickaxe.AttackPower = 2f;
    Armour = new ItemWearable {
      Code = new AssetLocation("test:armorbody-iron"),
      ItemId = 900,
      Durability = 500,
      AttackPower = 3f,
    };
    World.Register(Armour);
    SteelIngot = World.RegisterItem("test:ingot-steel");
    Stick = World.RegisterItem("test:stick");

    GradeLadders.Shared.Clear();
    GradeLadderLoader.Load(
      [
        ("test:config/gradeladders/iron.json", IronJson),
        ("test:config/gradeladders/steel.json", SteelJson),
      ],
      GradeLadders.Shared
    );
    GradeLadders.Shared.Resolve(World.Api.World.Collectibles);
    if (attach)
      CollectibleBehaviorGrade.Attach(World.Api);
  }

  public static ItemStack Stack(Item item, int grade = 1) {
    var stack = new ItemStack(item);
    if (grade > 1)
      stack.Attributes.SetInt(Grades.Attribute, grade);
    return stack;
  }

  public CollectibleBehaviorGrade Behaviour(Item item) =>
    item.CollectibleBehaviors.OfType<CollectibleBehaviorGrade>().Single();

  public void Dispose() {
    GradeLadders.Shared.Clear();
    World.Dispose();
  }
}
