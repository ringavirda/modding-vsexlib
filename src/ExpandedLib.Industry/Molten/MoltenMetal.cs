using System;
using System.Collections.Generic;
using ExpandedLib.FastForwarding;
using ExpandedLib.Helpers;
using ExpandedLib.Industry.Metals;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Molten;

/// <summary>
/// Coarse thermal state of a metal stack relative to its melting point.
/// </summary>
public enum MoltenState {
  /// <summary>Above the liquid threshold (default 80% of the melting point): flows freely.</summary>
  Liquid,

  /// <summary>Between the hardened and liquid thresholds: no longer flows, still hot.</summary>
  Cooling,

  /// <summary>Below the hardened threshold (default 30% of the melting point): chisellable.</summary>
  Hardened,
}

/// <summary>
/// Single source of truth for treating an <see cref="ItemStack"/> as a carrier of molten metal:
/// creating the temperature-tracked stack, reading/writing temperature, classifying thermal state,
/// the incandescent block-light scale, and player-facing metal/state formatting.
/// </summary>
public static class MoltenMetal {
  /// <summary>Fraction of the melting point above which metal counts as liquid.</summary>
  public static float LiquidThreshold => IndustryValues.MetalLiquidThreshold;

  /// <summary>Fraction of the melting point below which metal counts as fully hardened.</summary>
  public static float HardenedThreshold =>
    IndustryValues.MetalHardenedThreshold;

  /// <summary>Below this temperature ( deg C) hot metal emits no block light.</summary>
  public static float GlowMinTemp => IndustryValues.MetalGlowMinTemp;

  /// <summary>Cooldown speed ( deg C per game hour) vanilla stamps on metal poured into a tool mold
  /// or an ingot mold (<c>BlockEntityToolMold.ReceiveLiquidMetal</c>,
  /// <c>BlockEntityIngotMold.ReceiveLiquidMetal</c>).</summary>
  public const float VanillaMoldCooldownSpeed = 300f;

  /// <summary>Creates a single-item temperature carrier for <paramref name="itemCode"/> at
  /// <paramref name="temperature"/> deg C; returns <c>null</c> when the item does not resolve.</summary>
  public static ItemStack? CreateStack(
    IWorldAccessor world,
    string itemCode,
    float temperature,
    float? cooldownSpeed = null
  ) {
    Item? item =
      itemCode.Length > 0 ? world.GetItem(new AssetLocation(itemCode)) : null;
    if (item == null)
      return null;
    var stack = new ItemStack(item, 1);
    // SetTemperature first: creates the "temperature" tree SetCooldownSpeed writes into.
    SetTemperature(world, stack, temperature);
    SetCooldownSpeed(
      stack,
      cooldownSpeed ?? IndustryValues.MoltenCooldownDefault
    );
    return stack;
  }

  /// <summary>Sets the VS time-based cooldown speed on an existing temperature carrier.</summary>
  public static void SetCooldownSpeed(ItemStack stack, float cooldownSpeed) =>
    (stack.Attributes["temperature"] as ITreeAttribute)?.SetFloat(
      "cooldownSpeed",
      cooldownSpeed
    );

  /// <summary>Re-stamps the cooldown rate on an already-stamped stack; call once per tick on standing
  /// molten content so a live rate change reaches metal already cast.</summary>
  /// <param name="world">World whose calendar the temperature is read against.</param>
  /// <param name="stack">Temperature carrier; mutated only when its rate changes.</param>
  /// <param name="cooldownSpeed">Target rate ( deg C per game hour), or <c>null</c> for
  /// <see cref="IndustryValues.MoltenCooldownDefault"/>.</param>
  /// <remarks>When the stamped <c>cooldownSpeed</c> already equals the target the stack is left
  /// untouched, so the game's own cooldown runs from its last update. Otherwise the temperature is
  /// rebased to its current value and the new rate stamped.</remarks>
  public static void SyncCooldownSpeed(
    IWorldAccessor world,
    ItemStack stack,
    float? cooldownSpeed = null
  ) {
    float target = cooldownSpeed ?? IndustryValues.MoltenCooldownDefault;
    if (
      stack.Attributes["temperature"] is ITreeAttribute tree
      && tree.HasAttribute("cooldownSpeed")
      && tree.GetFloat("cooldownSpeed") == target
    )
      return;
    SetTemperature(world, stack, GetTemperature(world, stack));
    SetCooldownSpeed(stack, target);
  }

  /// <summary>Sets the stack temperature without delaying the cooldown (the mod-wide convention). Inside a fast-forward replay step the cooldown clock is stamped with the step's time, not the calendar's.</summary>
  public static void SetTemperature(
    IWorldAccessor world,
    ItemStack stack,
    float temperature
  ) {
    if (!FastForward.Replaying) {
      stack.Collectible.SetTemperature(
        world,
        stack,
        temperature,
        delayCooldown: false
      );
      return;
    }

    if (stack.Attributes["temperature"] is not ITreeAttribute tree)
      stack.Attributes["temperature"] = tree = new TreeAttribute();
    tree.SetDouble("temperatureLastUpdate", FastForward.CursorHours);
    tree.SetFloat("temperature", temperature);
  }

#if GAME_GE_1_22
  private static float DefaultTemperature =>
    GlobalConstants.CollectibleDefaultTemperature;
#else
  /// <summary>The temperature ( deg C) a stack with none recorded reads as; games before 1.22 fix it at 20.</summary>
  private static float DefaultTemperature => 20f;
#endif

  /// <summary>Current stack temperature ( deg C). Inside a fast-forward replay step the stack cools only to the step's time, by the game's own formula (a stack frozen in time, or with no temperature, reads as the game reads it).</summary>
  public static float GetTemperature(IWorldAccessor world, ItemStack stack) {
    if (!FastForward.Replaying)
      return stack.Collectible.GetTemperature(world, stack);

    if (stack.Attributes["temperature"] is not ITreeAttribute tree)
      return DefaultTemperature;

    float temperature = (float)
      tree.GetDecimal("temperature", DefaultTemperature);
    if (stack.Attributes.GetBool("timeFrozen"))
      return temperature;

    double now = FastForward.CursorHours;
    double elapsed = now - tree.GetDecimal("temperatureLastUpdate");
    if (elapsed >= 1.0 / 150.0 && temperature > 0f) {
      float velocity =
        tree.GetFloat("cooldownSpeed", 120f) * Math.Max(1f, temperature / 200f);
      temperature = Math.Max(
        0f,
        temperature - Math.Max(0f, (float)elapsed * velocity)
      );
      tree.SetFloat("temperature", temperature);
      tree.SetDouble("temperatureLastUpdate", now);
    }
    return temperature;
  }

  /// <summary>The stack's melting point ( deg C), resolved through a dummy slot.</summary>
  public static float MeltingPointOf(IWorldAccessor world, ItemStack stack) =>
    stack.Collectible.GetMeltingPoint(world, null, new DummySlot(stack));

  /// <summary>Classifies the stack against its melting point (liquid / cooling / hardened).</summary>
  public static MoltenState StateOf(IWorldAccessor world, ItemStack stack) =>
    Classify(
      GetTemperature(world, stack),
      MeltingPointOf(world, stack),
      stack.Collectible.Code
    );

  /// <summary>Classifies a metal at <paramref name="temperature"/> ( deg C) against its
  /// <paramref name="meltingPoint"/> using the thresholds registered for <paramref name="moltenItem"/>.</summary>
  public static MoltenState Classify(
    float temperature,
    float meltingPoint,
    AssetLocation moltenItem
  ) {
    if (
      temperature
      > MetalRegistry.LiquidThresholdOf(moltenItem) * meltingPoint
    )
      return MoltenState.Liquid;
    if (
      temperature
      < MetalRegistry.HardenedThresholdOf(moltenItem) * meltingPoint
    )
      return MoltenState.Hardened;
    return MoltenState.Cooling;
  }

  /// <summary>True when the stack has cooled below the hardened threshold (chisellable).</summary>
  public static bool IsHardened(IWorldAccessor world, ItemStack stack) =>
    StateOf(world, stack) == MoltenState.Hardened;

  /// <summary>True when the stack is hot enough to flow (above the liquid threshold).</summary>
  public static bool IsLiquid(IWorldAccessor world, ItemStack stack) =>
    StateOf(world, stack) == MoltenState.Liquid;

  /// <summary>Incandescent block-light level (0-24) for metal at <paramref name="temperature"/>.</summary>
  public static byte GlowLevel(float temperature) =>
    temperature > GlowMinTemp
      ? (byte)GameMath.Clamp((temperature - GlowMinTemp) / 30f, 0, 24)
      : (byte)0;

  /// <summary>The molten-item code of slag, as a cell reports it in <see cref="IMoltenCell.CellMetalType"/>.</summary>
  internal static string SlagCode =>
    MetalRegistry.MoltenItemOf("slag").ToString();

  /// <summary>Whether <paramref name="metalType"/> is the molten-item code of slag.</summary>
  /// <param name="metalType">A molten-item code such as "game:ingot-slag"; empty is not slag.</param>
  public static bool IsSlag(string metalType) =>
    metalType.Length > 0 && metalType == SlagCode;

  /// <summary>Whether metal of one type pushes the other out of a canal cell: both codes are
  /// non-empty and exactly one is slag. Two metals, two slags and an empty cell never displace.</summary>
  /// <param name="pusher">Molten-item code of the metal arriving from upstream.</param>
  /// <param name="pushed">Molten-item code of the metal standing in the cell.</param>
  public static bool Displaces(string pusher, string pushed) =>
    Displaces(pusher, pushed, SlagCode);

  internal static bool Displaces(string pusher, string pushed, string slag) =>
    pusher.Length > 0
    && pushed.Length > 0
    && (pusher == slag) != (pushed == slag);

  /// <summary>Human-readable metal name from an item code ("game:ingot-iron" -> "Iron"); delegates to
  /// <see cref="MetalRegistry.DisplayName"/>.</summary>
  public static string DisplayName(string metalItemCode) =>
    MetalRegistry.DisplayName(metalItemCode);

  // Declared before TemperatureFormatter, whose initializer reads it.
  private static readonly System.Func<float, string> DefaultFormatter = t =>
    ExMeasure.Temperature(t);

  /// <summary>Formats a molten temperature for display, honouring the player's metric/imperial
  /// preference; the simulation itself stays metric. Set back to that default when a world starts
  /// loading.</summary>
  public static System.Func<float, string> TemperatureFormatter { get; set; } =
    DefaultFormatter;

  /// <summary>Restores the default <see cref="TemperatureFormatter"/>; run when a world starts
  /// loading.</summary>
  internal static void ResetForWorld() =>
    TemperatureFormatter = DefaultFormatter;

  /// <summary>"Cold" below room temperature, otherwise the formatted temperature.</summary>
  public static string FormatTemperature(float temperature) =>
    temperature < 21f
      ? Lang.Get("exlib:metalstate-cold")
      : TemperatureFormatter(temperature);

  /// <summary>Every smelted-crucible block as an <see cref="ItemStack"/>, matched by code path
  /// (<c>crucible-*-smelted</c>); scans every loaded block, call once and cache the result.</summary>
  public static ItemStack[] SmeltedCrucibleStacks(IWorldAccessor world) {
    var stacks = new List<ItemStack>();
    foreach (Block block in world.Blocks) {
      if (
        block.Code != null
        && block.Code.Path.StartsWith("crucible-")
        && block.Code.Path.EndsWith("-smelted")
      )
        stacks.Add(new ItemStack(block));
    }
    return stacks.ToArray();
  }
}
