using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Assembling;

/// <summary>What a block declares under <c>attributes.handAssembly</c>: the tool that fixes it, the fasteners each joint spends and the cap that closes an open crossing.</summary>
/// <param name="Tool">Item code of the tool held in the off hand, wildcards allowed.</param>
/// <param name="Fastener">Item code of the fastener a joint spends; empty for a laid part, which spends none.</param>
/// <param name="PerJoint">Count of <paramref name="Fastener"/> items one joint spends, at least 1; 0 for a laid part.</param>
/// <param name="Cap">Item code of the cap held in the main hand, with the tool in the off hand, to close an open crossing of the part, wildcards allowed; null when the part takes no cap.</param>
/// <param name="PerFit">Count of <paramref name="Fastener"/> items one fit onto the placed part spends through <see cref="IHandFitTarget"/>; 0 for a fit that spends none, though it still asks the tool.</param>
/// <param name="TakeOff">Item code of the tool held in the main hand to take the part off, wildcards allowed; null, the default, for <paramref name="Tool"/>. Caps are not parts: a cap fits and comes off with <paramref name="Tool"/>.</param>
public sealed record HandAssemblySpec(
  string Tool,
  string Fastener,
  int PerJoint,
  string? Cap = null,
  int PerFit = 0,
  string? TakeOff = null
) {
  /// <summary>Whether the part is laid: set with the tool alone, spending no fastener, and never taken off, turned by a wrench or broken loose by a neighbour's change.</summary>
  public bool Laid { get; init; }

  /// <summary>The attribute key the spec is stored under.</summary>
  public const string AttributeKey = "handAssembly";

  /// <summary>The tool held in the main hand to take a part off: <see cref="TakeOff"/> when set, else <see cref="Tool"/>.</summary>
  public string TakeOffTool => TakeOff ?? Tool;

  /// <summary>Reads the spec a block declares.</summary>
  /// <param name="block">The block to read; its <c>Attributes</c> may be null.</param>
  /// <returns>The spec, or null when the block has no <c>handAssembly</c> attribute or it names no tool. A spec that names no fastener has an empty <see cref="Fastener"/> and a <see cref="PerJoint"/> of 0.</returns>
  public static HandAssemblySpec? Of(Block block) {
    var attribute = block.Attributes?[AttributeKey];
    if (attribute == null || !attribute.Exists)
      return null;

    string? tool = attribute["tool"].AsString();
    string fastener = attribute["fastener"].AsString() ?? "";
    if (string.IsNullOrEmpty(tool))
      return null;
    string? cap = attribute["cap"].AsString();
    string? takeOff = attribute["takeOff"].AsString();
    return new HandAssemblySpec(
      tool,
      fastener,
      attribute["perJoint"].AsInt(fastener.Length == 0 ? 0 : 1),
      string.IsNullOrEmpty(cap) ? null : cap,
      attribute["perFit"].AsInt(0),
      string.IsNullOrEmpty(takeOff) ? null : takeOff
    ) {
      Laid = attribute["laid"].AsBool(false),
    };
  }

  /// <summary>Whether the block's own declaration lays it; read from the block, never from a placed piece's record.</summary>
  internal static bool IsLaid(Block block) => Of(block)?.Laid == true;

  /// <summary>One stack per registered item the tool pattern matches, for interaction-help icons. Computed once per pattern and world, then read from the world's object cache.</summary>
  /// <param name="world">The world whose items are matched.</param>
  /// <param name="pattern">Item code of the tool, wildcards allowed.</param>
  /// <returns>The stacks; empty when no item matches.</returns>
  internal static ItemStack[] ToolStacks(IWorldAccessor world, string pattern) {
    string key = "exlib:handAssemblyTool:" + pattern;
    if (
      world.Api.ObjectCache.TryGetValue(key, out object? cached)
      && cached is ItemStack[] stacks
    )
      return stacks;

    ItemStack[] built =
    [
      .. world
        .Items.Where(i =>
          i is { Code: not null }
          && WildcardUtil.Match(pattern, i.Code.ToString())
        )
        .Select(i => new ItemStack(i)),
    ];
    world.Api.ObjectCache[key] = built;
    return built;
  }
}
