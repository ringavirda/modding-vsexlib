using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Structures;
using Vintagestory.API.Common;

namespace ExpandedLib.Blocks;

/// <summary>The block info lines a blocktype declares it may print: its <c>infoLines</c> attribute,
/// an array of full lang keys (under <c>attributesByType</c> where variants differ). A writer shared
/// across blocks asks <see cref="Writes(Block, string)"/> before it appends a line, so a block
/// prints only what it declares.</summary>
public static class InfoLines {
  /// <summary>The blocktype attribute that holds the declared lang keys.</summary>
  public const string AttributeKey = "infoLines";

  /// <summary>The lang keys <paramref name="block"/> declares.</summary>
  /// <param name="block">The block whose <c>infoLines</c> attribute is read.</param>
  /// <returns>The keys, in declaration order; null when the block declares no <c>infoLines</c>
  /// attribute at all.</returns>
  public static IReadOnlyList<string>? Of(Block block) {
    ArgumentNullException.ThrowIfNull(block);
    Vintagestory.API.Datastructures.JsonObject? attribute = block
      .Attributes
      ?[AttributeKey];
    return attribute is { Exists: true }
      ? attribute.AsArray<string>() ?? []
      : null;
  }

  /// <summary>The lang keys the block at <paramref name="entity"/> declares: its own, or, for a
  /// structure filler cell, those of the principal it belongs to.</summary>
  /// <param name="entity">The block entity whose info is being written.</param>
  /// <returns>The keys; null when the block, or the filler's principal, declares no
  /// <c>infoLines</c> attribute, or the entity has no block yet, or the filler has no principal.</returns>
  public static IReadOnlyList<string>? Of(BlockEntity entity) {
    ArgumentNullException.ThrowIfNull(entity);
    if (entity is not BlockEntityStructureFiller filler)
      return entity.Block is null ? null : Of(entity.Block);
    if (filler.Principal is not { } principal || entity.Api is null)
      return null;
    return Of(entity.Api.World.BlockAccessor.GetBlock(principal));
  }

  /// <summary>Whether <paramref name="block"/> may print the line of <paramref name="key"/>.</summary>
  /// <param name="block">The block whose entity writes the info.</param>
  /// <param name="key">The full lang key of the line.</param>
  /// <returns>True when the block declares the key, and when it declares no <c>infoLines</c>
  /// attribute at all; false when it declares others only.</returns>
  public static bool Writes(Block block, string key) =>
    Of(block) is not { } declared
    || declared.Contains(key, StringComparer.Ordinal);

  /// <summary>Whether the block at <paramref name="entity"/> may print the line of
  /// <paramref name="key"/>, a structure filler cell answering with its principal's declaration.</summary>
  /// <param name="entity">The block entity, or the entity of a behaviour, that writes the info.</param>
  /// <param name="key">The full lang key of the line.</param>
  /// <returns>True when the declaring block declares the key, and when it declares no
  /// <c>infoLines</c> attribute at all.</returns>
  public static bool Writes(BlockEntity entity, string key) =>
    Of(entity) is not { } declared
    || declared.Contains(key, StringComparer.Ordinal);
}
