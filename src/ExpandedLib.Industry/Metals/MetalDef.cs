using System.Collections.Generic;

namespace ExpandedLib.Industry.Metals;

/// <summary>One metal or alloy descriptor. Deserialized from
/// <c>assets/&lt;domain&gt;/config/metals/*.json</c> and registered into
/// <see cref="MetalRegistry"/>.</summary>
public class MetalDef {
  /// <summary>Short key - the token the converter / blast furnace uses ("iron", "steel", "slag").</summary>
  public string Code { get; set; } = "";

  /// <summary>The <c>AssetLocation</c> carried in a canal cell / barrel / mold ("game:ingot-iron").</summary>
  public string MoltenItem { get; set; } = "";

  /// <summary>Solid item chipped/broken out. Null -> the vanilla <c>shatteredStack</c> convention
  /// (<c>ingot-X -> metalbit-X</c>, non-ingot items drop as themselves).</summary>
  public string? SolidDrop { get; set; }

  /// <summary>Molten units recovered per solid drop item. Null -> 5 (the shared bit ratio).</summary>
  public int? UnitsPerBit { get; set; }

  /// <summary>Localization key for the player-facing name. Null -> strip <c>ingot-</c> and capitalise,
  /// as <see cref="ExpandedLib.Industry.Molten.MoltenMetal.DisplayName"/> does.</summary>
  public string? DisplayLangKey { get; set; }

  /// <summary>Fraction of the melting point above which this metal flows. Null -> the global
  /// <see cref="IndustryValues.MetalLiquidThreshold"/>.</summary>
  public float? LiquidThreshold { get; set; }

  /// <summary>Fraction of the melting point below which this metal is chisellable. Null -> the global
  /// <see cref="IndustryValues.MetalHardenedThreshold"/>.</summary>
  public float? HardenedThreshold { get; set; }

  /// <summary>True when a sand station gives this metal up at <see cref="IndustryValues.SandShakeoutTemperature"/>
  /// instead of at its hardened threshold (cast iron's structure is fixed under its eutectoid). Null or false ->
  /// hardened.</summary>
  public bool? ShakeoutAtGate { get; set; }

  /// <summary>Temperature (C) below which this metal emits no glow. Null -> the global
  /// <see cref="IndustryValues.MetalGlowMinTemp"/>.</summary>
  public float? GlowMinTemp { get; set; }

  /// <summary>Network media this metal flows in (the bridge to the liquid taxonomy). Null -> <c>["molten"]</c>.</summary>
  public List<string>? Media { get; set; }

  /// <summary>True when this entry is a produced alloy rather than an elemental metal.</summary>
  public bool IsAlloy { get; set; }

  /// <summary>Item code recovered when the solid drop cannot resolve. Null ->
  /// <see cref="MetalRegistry.DefaultRecoveryFallback"/>, which may itself be null.</summary>
  public string? RecoveryFallback { get; set; }

  /// <summary>Domain owning this metal's cast products (the mold's <c>{metal}</c> drops). Null ->
  /// keep the drop template's own domain.</summary>
  public string? CastDomain { get; set; }

  /// <summary>Optional inline alloy ratios, read from the def's JSON. Nothing reads them: no
  /// <c>AlloyRecipe</c> is emitted from them.</summary>
  public MetalAlloySpec? Alloy { get; set; }

  // ---- Item-family generation (opt-in; read only by the family emitter) ----

  /// <summary>Opt-in switch: when true, exlib generates this metal's derived item family
  /// (ingot/plate/rod/nails/bits + tools). Default <c>false</c>.</summary>
  public bool GenerateItemFamily { get; set; }

  /// <summary>Which resource forms to emit when <see cref="GenerateItemFamily"/> is set. Null ->
  /// the emitter's default set.</summary>
  public List<string>? ItemForms { get; set; }

  /// <summary>The forms of <see cref="ItemForms"/> whose storage flags gain the off-hand bit (256), so a
  /// stack of the form can be held in the off hand. Null or empty -> none; a token that is not an emitted
  /// form is ignored.</summary>
  public List<string>? OffHandForms { get; set; }

  /// <summary>The vanilla texture every generated form paints with. Null -> the emitter's
  /// fallback.</summary>
  public string? TexturePath { get; set; }

  /// <summary>Density (kg/m^3) stamped on the generated items (cast iron 7200, vanilla iron 7870). Null ->
  /// the emitter's default.</summary>
  public int? Density { get; set; }

  /// <summary>Melting point (C) written into the generated family's <c>combustibleProps</c>. Null
  /// -> the emitter's default.</summary>
  public int? MeltingPoint { get; set; }

  /// <summary>Anvil tier written as the <c>requiresAnvilTier</c> attribute on the generated ingot and plate,
  /// which vanilla's <c>ItemIngot</c> and <c>ItemMetalPlate</c> read in place of the metal's vanilla tier
  /// (metal tier minus 1: steel 3, bronze 1, copper 0). Null -> the attribute is not written and vanilla's
  /// own lookup applies, which for a metal vanilla does not list is tier 0, any anvil.</summary>
  public int? RequiresAnvilTier { get; set; }

  /// <summary>Tool family to generate for this metal, or null for a feedstock that makes no
  /// tools.</summary>
  public MetalToolSpec? Tools { get; set; }
}

/// <summary>Tool stats for a generated metal family (<see cref="MetalDef.Tools"/>). A named
/// <see cref="Preset"/> fills the baseline; explicit numbers here override just that stat.</summary>
public class MetalToolSpec {
  /// <summary>Named stat baseline ("brittle", "standard", "good", ...). Null -> the emitter's default preset.</summary>
  public string? Preset { get; set; }

  /// <summary>Durability override (hits before breaking). Null -> the preset's value.</summary>
  public int? Durability { get; set; }

  /// <summary>Attack-power override. Null -> the preset's value.</summary>
  public float? AttackPower { get; set; }

  /// <summary>Mining-tier override. Null -> the preset's value.</summary>
  public int? MiningTier { get; set; }

  /// <summary>Which tool types to emit ("pickaxe", "axe", "shovel", "hammer", "saw", "knife", "chisel",
  /// "scythe"). Null -> the preset's default set.</summary>
  public List<string>? ToolTypes { get; set; }
}

/// <summary>Inline alloy ratios for a <see cref="MetalDef"/> (the vanilla <c>AlloyRecipe</c> shape).</summary>
public class MetalAlloySpec {
  /// <summary>The metal ingredients and their min/max ratios that smelt into this alloy.</summary>
  public List<MetalAlloyIngredient> Ingredients { get; set; } = new();
}

/// <summary>One ingredient of a <see cref="MetalAlloySpec"/>: a metal short code and its ratio band.</summary>
public class MetalAlloyIngredient {
  /// <summary>Short code of the ingredient metal ("iron", "manganese").</summary>
  public string Metal { get; set; } = "";

  /// <summary>Minimum ratio of this ingredient in the melt (0..1).</summary>
  public float Min { get; set; }

  /// <summary>Maximum ratio of this ingredient in the melt (0..1).</summary>
  public float Max { get; set; }
}
