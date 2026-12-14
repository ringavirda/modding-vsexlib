using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Industry.Metals;

/// <summary>
/// The merged catalogue of grade ladders and the items each covers. A ladder is declared by code, then
/// <see cref="Resolve"/> matches its member patterns against the loaded items. World-free apart from
/// the items it is handed; runs headless.
/// </summary>
public sealed class GradeLadders {
  /// <summary>The process-wide catalogue, repopulated at <c>AssetsFinalize</c>.</summary>
  public static GradeLadders Shared { get; } = new();

  /// <summary>Code contributions to <see cref="Shared"/>, invoked by the loader after its JSON read on
  /// every load; emptied when a world starts loading.</summary>
  public static CatalogueContributors Contributors { get; } = new();

  /// <summary>Empties <see cref="Shared"/> and drops every contributor; run when a world starts
  /// loading.</summary>
  internal static void ResetForWorld() {
    Shared.Clear();
    Contributors.Clear();
  }

  private readonly Dictionary<string, GradeLadder> _byCode = new(
    StringComparer.OrdinalIgnoreCase
  );
  private readonly Dictionary<string, GradeLadder> _byMember = new(
    StringComparer.OrdinalIgnoreCase
  );

  /// <summary>Every declared ladder.</summary>
  public IReadOnlyCollection<GradeLadder> All => _byCode.Values;

  /// <summary>Declares <paramref name="ladder"/>. A code already declared keeps its first declaration.
  /// Members apply from the next <see cref="Resolve"/>.</summary>
  /// <returns>One message per ignored declaration; empty when it was taken.</returns>
  public IReadOnlyList<string> Register(GradeLadder ladder) {
    if (_byCode.TryAdd(ladder.Code, ladder))
      return [];
    return
    [
      $"grade ladder '{ladder.Code}' is already declared, so this declaration is ignored; the first declaration stands",
    ];
  }

  /// <summary>Matches every ladder's member patterns against the items of <paramref name="collectibles"/>
  /// and replaces the membership with the result. Blocks never match.</summary>
  /// <param name="collectibles">The loaded collectibles; null entries and blocks are skipped.</param>
  /// <returns>One message per item code two ladders both cover, naming both; the first ladder declared keeps the item.</returns>
  public List<string> Resolve(IEnumerable<CollectibleObject?> collectibles) {
    _byMember.Clear();
    var errors = new List<string>();
    var items = collectibles.OfType<Item>().Where(i => i.Code != null).ToList();
    foreach (GradeLadder ladder in _byCode.Values)
      foreach (Item item in items) {
        string code = item.Code.ToString();
        if (!ladder.Members.Any(m => WildcardUtil.Match(m, code)))
          continue;
        if (!_byMember.TryGetValue(code, out GradeLadder? held)) {
          _byMember[code] = ladder;
          continue;
        }
        errors.Add(
          $"item '{code}' is a member of both grade ladders '{held.Code}' and '{ladder.Code}'; '{held.Code}' keeps it"
        );
      }
    return errors;
  }

  /// <summary>The ladder <paramref name="collectible"/> belongs to as of the last <see cref="Resolve"/>,
  /// or null when it belongs to none or is null.</summary>
  public GradeLadder? For(CollectibleObject? collectible) =>
    collectible?.Code != null
    && _byMember.TryGetValue(collectible.Code.ToString(), out GradeLadder? l)
      ? l
      : null;

  /// <summary>Drops every ladder and every membership. The loader clears before repopulating on each world load.</summary>
  public void Clear() {
    _byCode.Clear();
    _byMember.Clear();
  }
}
