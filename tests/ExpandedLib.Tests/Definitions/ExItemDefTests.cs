using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the item-side fluent builder <see cref="ExItemDef"/> against its itemtype JSON output.</summary>
public class ExItemDefTests {
  public ExItemDefTests() => TestModDomain.Register();

  // A stand-in item class for the type-safe Class<T>() overload.
  private sealed class SampleItem : Item { }

  // A stand-in collectible behavior for the type-safe Behavior<T>() overload.
  [ExpandedLib.Registries.CollectibleBehaviorRegister]
  private sealed class FakeBehavior : CollectibleBehavior {
    public FakeBehavior(CollectibleObject collObj)
      : base(collObj) { }
  }

  [Fact]
  public void Location_targets_the_itemtypes_category_and_carries_code() {
    ExItemDef def = ExItemDef.Create("iiex", "slag");
    Assert.Equal("iiex", def.Domain);
    Assert.Equal("slag", def.Code);
    Assert.Equal("iiex", def.Location.Domain);
    Assert.Equal("itemtypes/slag.json", def.Location.Path);
    Assert.Equal("slag", (string?)def.ToJson()["code"]);
  }

  [Fact]
  public void Create_with_asset_name_decouples_the_path_from_the_code() {
    ExItemDef def = ExItemDef.Create("iiex", "slag", "byproduct/slag");
    Assert.Equal("slag", def.Code);
    Assert.Equal("itemtypes/byproduct/slag.json", def.Location.Path);
  }

  [Fact]
  public void Class_generic_binds_the_registered_key_from_the_type() {
    ExItemDef def = ExItemDef.Create("test", "sample").Class<SampleItem>();
    Assert.Equal("test.SampleItem", (string?)def.ToJson()["class"]);
  }

  [Fact]
  public void Scalars_and_held_animations_emit_their_keys() {
    JObject json = ExItemDef
      .Create("iiex", "burden")
      .MaxStackSize(128)
      .MaterialDensity(300)
      .StorageFlags(4)
      .HeldTpIdleAnimation("holdbothhands")
      .HeldRightReadyAnimation("holdbothhands")
      .Shape("game:item/resource/crushed/normal")
      .ToJson();

    Assert.Equal(128, (int)json["maxstacksize"]!);
    Assert.Equal(300, (int)json["materialDensity"]!);
    Assert.Equal(4, (int)json["storageFlags"]!);
    Assert.Equal("holdbothhands", (string?)json["heldTpIdleAnimation"]);
    Assert.Equal("holdbothhands", (string?)json["heldRightReadyAnimation"]);
    Assert.Equal(
      "game:item/resource/crushed/normal",
      (string?)json["shape"]!["base"]
    );
  }

  [Fact]
  public void Texture_and_texture_all_accumulate_under_textures() {
    JObject json = ExItemDef
      .Create("iiex", "largegear")
      .Texture("rusty-iron", "game:block/metal/ingot/{metal}")
      .Texture("gold", "game:block/metal/ingot/{metal}")
      .ToJson();

    Assert.Equal(
      "game:block/metal/ingot/{metal}",
      (string?)json["textures"]!["rusty-iron"]!["base"]
    );
    Assert.Equal(
      "game:block/metal/ingot/{metal}",
      (string?)json["textures"]!["gold"]!["base"]
    );

    JObject all = ExItemDef
      .Create("iiex", "slag")
      .TextureAll("game:x")
      .ToJson();
    Assert.Equal("game:x", (string?)all["textures"]!["all"]!["base"]);
  }

  [Fact]
  public void SpreadAllTexture_writes_the_all_texture_under_every_key_the_shape_declares() {
    ExItemDef def = ExItemDef
      .Create("iiex", "slag")
      .Shape("game:item/ore")
      .Texture("keep", "iiex:own")
      .TextureAll("iiex:item/slag");

    def.SpreadAllTexture(_ => ["ore", "keep"]);

    JObject textures = (JObject)def.ToJson()["textures"]!;
    Assert.Equal("iiex:item/slag", (string?)textures["ore"]!["base"]);
    Assert.Equal("iiex:item/slag", (string?)textures["all"]!["base"]);
    Assert.Equal("iiex:own", (string?)textures["keep"]!["base"]);
  }

  [Fact]
  public void SpreadAllTexture_leaves_an_item_without_TextureAll_alone() {
    ExItemDef def = ExItemDef
      .Create("iiex", "slag")
      .Shape("game:item/ore")
      .Texture("all", "iiex:item/slag");

    def.SpreadAllTexture(_ => ["ore"]);

    Assert.Null(def.ToJson()["textures"]!["ore"]);
  }

  [Fact]
  public void VariantGroup_and_VariantStates_round_trip() {
    ExItemDef def = ExItemDef
      .Create("iiex", "gear")
      .VariantGroup("metal", "iron", "steel");
    Assert.Equal(["iron", "steel"], def.VariantStates("metal"));

    var groups = (JArray)def.ToJson()["variantgroups"]!;
    Assert.Single(groups);
    Assert.Equal("metal", (string?)groups[0]["code"]);
  }

  [Fact]
  public void CreativeTab_accumulates_and_CreativeCommon_derives_the_mod_tab() {
    JObject tabs = ExItemDef
      .Create("iiex", "slag")
      .CreativeTab("general", "*")
      .CreativeTab("items", "*")
      .ToJson();
    Assert.Equal(
      "*",
      (string?)((JArray)tabs["creativeinventory"]!["general"]!)[0]
    );
    Assert.Equal(
      "*",
      (string?)((JArray)tabs["creativeinventory"]!["items"]!)[0]
    );

    JObject common = ExItemDef
      .Create("iiex", "slag")
      .CreativeCommon("*")
      .ToJson();
    // general + the domain-derived mod tab, no hand-copied mod name.
    Assert.NotNull(common["creativeinventory"]!["general"]);
    Assert.NotNull(common["creativeinventory"]!["iiex"]);
  }

  [Fact]
  public void Transforms_take_a_poco_and_land_at_the_root_transform_keys() {
    JObject json = ExItemDef
      .Create("iiex", "slag")
      .GuiTransform(
        new {
          rotation = new {
            x = 150,
            y = -38,
            z = 0,
          },
          scale = 3.8,
        }
      )
      .TpHandTransform(new { scale = 0.6 })
      .GroundTransform(new { scale = 4.5 })
      .ToJson();

    Assert.Equal(150, (int)json["guiTransform"]!["rotation"]!["x"]!);
    Assert.Equal(3.8, (double)json["guiTransform"]!["scale"]!);
    Assert.Equal(0.6, (double)json["tpHandTransform"]!["scale"]!);
    Assert.Equal(4.5, (double)json["groundTransform"]!["scale"]!);
  }

  [Fact]
  public void CombustibleProps_and_GrindingProps_land_at_the_root() {
    JObject json = ExItemDef
      .Create("iiex", "slag")
      .CombustibleProps(new { meltingPoint = 720 })
      .GrindingProps(
        new { groundStack = new { type = "item", code = "iiex:powderedslag" } }
      )
      .ToJson();

    Assert.Equal(720, (int)json["combustibleProps"]!["meltingPoint"]!);
    Assert.Equal(
      "iiex:powderedslag",
      (string?)json["grindingProps"]!["groundStack"]!["code"]
    );
  }

  [Fact]
  public void Attribute_and_Attributes_populate_the_attributes_object() {
    JObject json = ExItemDef
      .Create("iiex", "slag")
      .Attribute("shatteredStack", new { type = "item", code = "iiex:slag" })
      .Attributes(
        new { dissolveInWater = true, fertilizerTextureCode = "potash" }
      )
      .ToJson();

    Assert.Equal(
      "iiex:slag",
      (string?)json["attributes"]!["shatteredStack"]!["code"]
    );
    Assert.True((bool)json["attributes"]!["dissolveInWater"]!);
    Assert.Equal(
      "potash",
      (string?)json["attributes"]!["fertilizerTextureCode"]
    );
  }

  [Fact]
  public void ToJson_returns_an_independent_clone() {
    ExItemDef def = ExItemDef.Create("iiex", "slag");
    JObject first = def.ToJson();
    first["code"] = "mutated";
    Assert.Equal("slag", (string?)def.ToJson()["code"]);
  }

  [Fact]
  public void VariantGroupFromProperties_codeless_omits_the_code_key() {
    JObject json = ExItemDef
      .Create("d", "c")
      .VariantGroupFromProperties("game:abstract/metal")
      .ToJson();

    var group = (JObject)((JArray)json["variantgroups"]!)[0]!;
    Assert.Null(group["code"]);
    Assert.Equal("game:abstract/metal", (string?)group["loadFromProperties"]);
  }

  [Fact]
  public void SkipVariants_emits_a_wildcard_array() {
    JObject json = ExItemDef
      .Create("d", "c")
      .SkipVariants("gear-waxedcheddar-*", "gear-blue-*")
      .ToJson();
    Assert.Equal(
      ["gear-waxedcheddar-*", "gear-blue-*"],
      json["skipVariants"]!.ToObject<string[]>()!
    );
  }

  [Fact]
  public void ShapeByType_emits_base_plus_only_the_set_rotations() {
    JObject json = ExItemDef
      .Create("d", "c")
      .ShapeByType("*-iron", "iiex:item/gear")
      .ShapeByType("*-steel", "iiex:item/gear", rotateY: 90)
      .ToJson();

    var byType = (JObject)json["shapebytype"]!;
    Assert.Equal("iiex:item/gear", (string?)byType["*-iron"]!["base"]);
    Assert.Null(byType["*-iron"]!["rotateY"]);
    Assert.Equal(90, (int)byType["*-steel"]!["rotateY"]!);
  }

  [Fact]
  public void TextureByType_maps_a_wildcard_to_a_texture_key_base() {
    JObject json = ExItemDef
      .Create("d", "c")
      .TextureByType("*-iron", "iron4", "game:block/metal/sheet-plain/iron4")
      .ToJson();
    Assert.Equal(
      "game:block/metal/sheet-plain/iron4",
      (string?)json["texturesByType"]!["*-iron"]!["iron4"]!["base"]
    );
  }

  [Fact]
  public void TextureByType_emits_overlays_when_supplied() {
    JObject json = ExItemDef
      .Create("d", "c")
      .TextureByType(
        "*",
        "front1",
        "game:block/clay/brick/four/running/cream1",
        "game:block/clay/brick/four/running/{brick}1"
      )
      .ToJson();

    var tex = json["texturesByType"]!["*"]!["front1"]!;
    Assert.Equal(
      "game:block/clay/brick/four/running/cream1",
      (string?)tex["base"]
    );
    Assert.Equal(
      ["game:block/clay/brick/four/running/{brick}1"],
      tex["overlays"]!.ToObject<string[]>()!
    );
  }

  [Fact]
  public void Behavior_by_name_by_type_and_with_properties() {
    JObject json = ExItemDef
      .Create("test", "c")
      .Behavior("GroundStorable")
      .Behavior<FakeBehavior>()
      .Behavior("GroundStorable", new { layout = "SingleCenter" })
      .ToJson();

    var behaviors = (JArray)json["behaviors"]!;
    Assert.Equal("GroundStorable", (string?)behaviors[0]!["name"]);
    // Typed overload resolves the registered {modid}.{ClassName} key, same as the class binding.
    Assert.Equal("test.FakeBehavior", (string?)behaviors[1]!["name"]);
    Assert.Equal(
      "SingleCenter",
      (string?)behaviors[2]!["properties"]!["layout"]
    );
  }

  [Fact]
  public void Handbook_sets_the_attributes_handbook_groupBy() {
    JObject json = ExItemDef
      .Create("d", "c")
      .Handbook("gear-iron-*", "gear-steel-*")
      .ToJson();
    Assert.Equal(
      ["gear-iron-*", "gear-steel-*"],
      json["attributes"]!["handbook"]!["groupBy"]!.ToObject<string[]>()!
    );
  }

  [Fact]
  public void HandbookExclude_sets_the_nested_handbook_exclude_flag() {
    JObject json = ExItemDef.Create("d", "c").HandbookExclude().ToJson();
    Assert.True((bool)json["attributes"]!["handbook"]!["exclude"]!);
    Assert.Null(json["handbook"]); // the handbook system reads attributes.handbook, not a top-level key
  }

  [Fact]
  public void AttributeByType_accumulates_a_typed_byType_map_under_attributes() {
    JObject json = ExItemDef
      .Create("d", "c")
      .AttributeByType("widthByType", "*-large", 2)
      .AttributeByType("widthByType", "*-small", 1)
      .ToJson();

    var byType = (JObject)json["attributes"]!["widthByType"]!;
    Assert.Equal(2, (int)byType["*-large"]!);
    Assert.Equal(1, (int)byType["*-small"]!);
  }

  [Fact]
  public void RootKeyByType_accumulates_a_top_level_byType_map() {
    JObject json = ExItemDef
      .Create("d", "c")
      .RootKeyByType("tpHandTransformByType", "*-large", new { scale = 0.6 })
      .RootKeyByType("tpHandTransformByType", "*-small", new { scale = 1.2 })
      .ToJson();

    var byType = (JObject)json["tpHandTransformByType"]!;
    Assert.Equal(0.6, (double)byType["*-large"]!["scale"]!);
    Assert.Equal(1.2, (double)byType["*-small"]!["scale"]!);
  }

  // Fails when RootKeyByType takes a key the game does not resolve per variant.
  [Fact]
  public void RootKeyByType_refuses_a_key_not_ending_in_ByType() {
    Assert.Throws<ArgumentException>(() =>
      ExItemDef.Create("d", "c").RootKeyByType("combustibleProps", "*-raw", 1)
    );
    ExItemDef
      .Create("d", "c")
      .RootKeyByType("combustiblepropsbytype", "*-raw", 1);
  }

  [Fact]
  public void Positional_transforms_emit_translation_rotation_origin_and_scale() {
    JObject json = ExItemDef
      .Create("d", "c")
      .GuiTransform(0, 3, 0, 0, 90, 0, 0.5, 0, 0.5, 1.33)
      .FpHandTransform(-0.87, -0.01, -0.56, -90, 0, 0, 0, 0, 0, 0.8)
      .TpHandTransform(-0.87, -0.01, -0.56, -90, 0, 0, 0.5, 0, 0.5, 0.8)
      .GroundTransform(0, 0, 0, 0, 0, 0, 0, 0, 0, 2.5)
      .ToJson();

    Assert.Equal(3, (int)json["guiTransform"]!["translation"]!["y"]!);
    Assert.Equal(90, (int)json["guiTransform"]!["rotation"]!["y"]!);
    Assert.Equal(0.5, (double)json["guiTransform"]!["origin"]!["x"]!);
    Assert.Equal(1.33, (double)json["guiTransform"]!["scale"]!);

    Assert.Equal(0.8, (double)json["fpHandTransform"]!["scale"]!);
    Assert.Equal(-90, (int)json["fpHandTransform"]!["rotation"]!["x"]!);

    Assert.Equal(0.5, (double)json["tpHandTransform"]!["origin"]!["x"]!);
    Assert.Equal(0.8, (double)json["tpHandTransform"]!["scale"]!);

    Assert.Equal(2.5, (double)json["groundTransform"]!["scale"]!);
  }

  #region Parity with the block builder

  // A method's signature: name plus parameter types, in declaration order. A property's name alone.
  private static string Signature(MethodInfo m) =>
    $"{m.Name}({string.Join(",", m.GetParameters().Select(p => TypeName(p.ParameterType)))})";

  private static string TypeName(Type t) =>
    t.IsGenericType
      ? $"{t.Name[..t.Name.IndexOf('`')]}<{string.Join(",", t.GetGenericArguments().Select(TypeName))}>"
      : t.Name;

  // Every public method and property this type declares: methods by name+parameters, properties by name.
  private static IEnumerable<string> PublicMembers(Type t) =>
    t.GetMethods(
        BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static
      )
      .Where(m => !m.IsSpecialName) // drop property accessors (get_Domain, get_Code, ...)
      .Select(Signature)
      .Concat(
        t.GetProperties(
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static
          )
          .Select(p => p.Name)
      )
      .Distinct();

  // Signatures only ExBlockDef has, one reason per name, repeated across its overloads.
  private static readonly Dictionary<string, string> BlockOnlySignatures = new() {
    // No block-entity analogue: items carry no BlockEntity.
    ["EntityClass()"] = "no block-entity analogue: items carry no BlockEntity",
    ["EntityClass(String)"] =
      "no block-entity analogue: items carry no BlockEntity",
    ["EntityBehavior()"] =
      "no block-entity analogue: items carry no BlockEntity",
    ["EntityBehavior(String)"] =
      "no block-entity analogue: items carry no BlockEntity",
    ["EntityBehavior(JObject)"] =
      "no block-entity analogue: items carry no BlockEntity",
    ["EntityBehavior(String,JObject)"] =
      "no block-entity analogue: items carry no BlockEntity",
    // The guide line is written for blocks only.
    ["HandbookPage(String)"] =
      "the guide line is written for blocks only: HandbookSections reads the page of a block",
    // Hand assembly is placing a block.
    ["HandAssembly(String,String,Int32,String,Int32,String)"] =
      "hand assembly is a block placement behaviour: items are not placed",
    ["HandLaid(String)"] =
      "a laid part is placed by hand assembly as a block; items are not placed",
    // BlockType-only fields (verified absent from CollectibleType/ItemType).
    ["Material(EnumBlockMaterial)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["Resistance(Single)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["Replaceable(Int32)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["WalkSpeedMultiplier(Double)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["MiningTier(Int32)"] =
      "requiredMiningTier; an item's ToolTier is a different, unmirrored concept",
    ["SoundsFromMaterial()"] =
      "BlockType-only field: Sounds is absent from CollectibleType/ItemType",
    ["SoundsFromMaterial(String)"] =
      "BlockType-only field: Sounds is absent from CollectibleType/ItemType",
    ["SoundsFromMaterial(String,Boolean)"] =
      "BlockType-only field: Sounds is absent from CollectibleType/ItemType",
    ["ParticleTexture(String)"] =
      "a placed block's break particles, named by one of the block's texture keys",
    ["ParticleTexture(String,String)"] =
      "a placed block's break particles, added under every texturesByType entry",
    ["LightAbsorption(Int32)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["NoDrops()"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["Drop(String,String,Nullable<Int32>)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["CollisionBox(Single,Single,Single,Single,Single,Single)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["SelectionBox(Single,Single,Single,Single,Single,Single)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["SingleCollisionBox(Single,Single,Single,Single,Single,Single)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["SingleSelectionBox(Single,Single,Single,Single,Single,Single)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["SideSolid(Boolean)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["SideSolid(Object)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["SideOpaque(Boolean)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["SideOpaque(Object)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["SideAo(Boolean)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["EmitSideAo(Boolean)"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["NonSolid()"] = "derived from SideSolid/SideOpaque, both BlockType-only",
    ["SolidNonOpaque()"] =
      "BlockType-only field, absent from CollectibleType/ItemType",
    ["RenderPass(String)"] =
      "no shipped itemtype sets renderpass; a placed-block concept",
    ["RenderPass(EnumChunkRenderPass)"] =
      "no shipped itemtype sets renderpass; a placed-block concept",
    ["FaceCullMode(String)"] =
      "culls a placed block's faces against its neighbours; no itemtype equivalent",
    ["FaceCullMode(EnumFaceCullMode)"] =
      "culls a placed block's faces against its neighbours; no itemtype equivalent",
    ["DrawType(String)"] =
      "selects how a placed block is meshed in the chunk; no itemtype equivalent",
    ["DrawType(EnumDrawType)"] =
      "selects how a placed block is meshed in the chunk; no itemtype equivalent",
    // sounds.* is a BlockType-only field (an item's HeldSounds is a separate, unrelated key).
    ["Sound(String,String)"] =
      "sounds.* is BlockType-only; an item's HeldSounds is separate",
    ["Sounds(String,String,String,String)"] =
      "sounds.* is BlockType-only; an item's HeldSounds is separate",
    ["MetalSounds()"] =
      "sounds.* is BlockType-only; an item's HeldSounds is separate",
    ["SoundByTool(EnumTool,String,String)"] =
      "sounds.* is BlockType-only; an item's HeldSounds is separate",
    ["SoundByType(String,String,String)"] =
      "sounds.* is BlockType-only; an item's HeldSounds is separate",
    // World placement/orientation: items are never placed with a facing side.
    ["ShapeRotateYByType(String,Int32)"] =
      "items are never placed with a facing side",
    ["ShapeSpunPerOrientation(String,Int32)"] =
      "items are never placed with a facing side",
    ["ShapeByTypePerOrientation(String,Int32)"] =
      "items are never placed with a facing side",
    ["SideVariant()"] = "items are never placed with a facing side",
    ["NetworkOriented()"] = "items are never placed with a facing side",
    // MineTool is a dead no-op on the block builder; mineTool is not a key the loader reads.
    ["MineTool(EnumTool)"] =
      "dead no-op on the block builder; never had an item counterpart",
    // Rendered/variant code: items carry no variantgroups key.
    ["QualifiedCode"] =
      "no variantgroups key; items have no rendered code to qualify",
    ["VariantGroups"] =
      "no variantgroups key; items carry no variant-group grammar",
    ["Any"] = "no variantgroups key; items have no rendered code to wildcard",
    ["WithVariant(String,String)"] =
      "no variantgroups key; items have no rendered code to pin",
    // Megablocks are blocks; items cannot be (part of) a multiblock structure.
    ["FillerOffsets(IEnumerable<FillerCellSpec>)"] =
      "megablocks are blocks; items cannot be part of one",
    ["FillerOffsetsByType(String,IEnumerable<FillerCellSpec>)"] =
      "megablocks are blocks; items cannot be part of one",
    ["Layout(String)"] =
      "a layout file holds a placed block's cells, boxes, controls and stages; items have none",
    ["LayoutByType(String,String)"] =
      "a layout file holds a placed block's cells, boxes, controls and stages; items have none",
    ["PrincipalCell(CellBoxes)"] =
      "a principal's cell boxes; items have no cells",
    ["PrincipalCellByType(String,CellBoxes)"] =
      "a principal's cell boxes; items have no cells",
    ["Controls(BlockControl[])"] =
      "controls are boxes on a placed block; items have none",
    ["ControlsByType(String,BlockControl[])"] =
      "controls are boxes on a placed block; items have none",
    ["Construction(Action<ConstructionStages>)"] =
      "megablocks are blocks; items cannot be part of one",
    ["Multiblock(Action<MultiblockBuilder>)"] =
      "megablocks are blocks; items cannot be part of one",
    ["MultiblockLayout(Action<MultiblockLayoutBuilder>)"] =
      "megablocks are blocks; items cannot be part of one",
    ["ClipAction(ClipAction)"] =
      "clip actions drive a block entity's animator; items have none",
    ["ClipActionByType(String,ClipAction)"] =
      "clip actions drive a block entity's animator; items have none",
    ["Views(ItemViewKind,Vec3d)"] =
      "a block has no working end; the item builder's Views also takes a tip",
    // Emits { translation, rotation, scale }, no origin.
    ["TpHandTransform(Double,Double,Double,Double,Double,Double,Double)"] =
      "the no-origin shape; the item builder has no seven-double overload",
  };

  // Signatures only ExItemDef has.
  private static readonly Dictionary<string, string> ItemOnlySignatures = new() {
    ["Views(ItemViewKind,String,Vec3d,Nullable<ValueTuple<Vec3d,Vec3d>>)"] =
      "the tip names a working end; the block builder's Views takes the kind and the rotation only",
    ["Views(ItemViewKind,String,Vec3d)"] =
      "the tip names a working end; the block builder's Views takes the kind and the rotation only",
    ["HandGrip(Vec3d)"] =
      "the point a one-handed tool is held by; a block is held whole",
    ["GrindingProps(Object)"] =
      "the quern grinding recipe; blocks are never ground",
  };

  [Fact]
  public void Every_block_builder_member_that_applies_to_items_exists_on_the_item_builder() {
    var blockMembers = PublicMembers(typeof(ExBlockDef)).ToList();

    // An allowlist entry naming a member ExBlockDef does not have is dead weight.
    var stale = BlockOnlySignatures
      .Keys.Where(s => !blockMembers.Contains(s))
      .ToList();
    Assert.True(
      stale.Count == 0,
      "BlockOnlySignatures names a member ExBlockDef does not have: "
        + string.Join(", ", stale)
    );

    var itemMembers = PublicMembers(typeof(ExItemDef)).ToHashSet();

    var missing = blockMembers
      .Except(BlockOnlySignatures.Keys)
      .Where(s => !itemMembers.Contains(s))
      .ToList();
    Assert.True(
      missing.Count == 0,
      "ExItemDef is missing a member for: " + string.Join(", ", missing)
    );
  }

  [Fact]
  public void Views_keeps_the_signature_without_grips_that_built_mods_call() {
    var method = typeof(ExItemDef).GetMethod(
      "Views",
      [typeof(ItemViewKind), typeof(string), typeof(Vec3d)]
    );
    Assert.NotNull(method);
    Assert.True(method.IsPublic);
    Assert.Equal(typeof(ExItemDef), method.ReturnType);
  }

  [Fact]
  public void Every_item_builder_member_that_applies_to_blocks_exists_on_the_block_builder() {
    var itemMembers = PublicMembers(typeof(ExItemDef)).ToList();

    var stale = ItemOnlySignatures
      .Keys.Where(s => !itemMembers.Contains(s))
      .ToList();
    Assert.True(
      stale.Count == 0,
      "ItemOnlySignatures names a member ExItemDef does not have: "
        + string.Join(", ", stale)
    );

    var blockMembers = PublicMembers(typeof(ExBlockDef)).ToHashSet();

    var missing = itemMembers
      .Except(ItemOnlySignatures.Keys)
      .Where(s => !blockMembers.Contains(s))
      .ToList();
    Assert.True(
      missing.Count == 0,
      "ExBlockDef is missing a member for: " + string.Join(", ", missing)
    );
  }

  #endregion

  [Fact]
  public void Selective_elements_reach_every_by_type_shape_that_names_none() {
    JObject json = ExItemDef
      .Create("d", "c")
      .ShapeSelectiveElements("Base/*")
      .ShapeByType("*-n", "d:x", rotateY: 0)
      .ShapeByType("*-e", "d:x", rotateY: 90)
      .ToJson();
    foreach (string side in new[] { "*-n", "*-e" })
      Assert.Equal(
        "Base/*",
        (string?)json["shapebytype"]![side]!["selectiveElements"]![0]
      );
  }

  [Fact]
  public void By_type_shapes_stay_bare_without_a_plain_selective_list() {
    JObject json = ExItemDef
      .Create("d", "c")
      .ShapeByType("*-n", "d:x")
      .ToJson();
    Assert.Null(json["shapebytype"]!["*-n"]!["selectiveElements"]);
  }
}
