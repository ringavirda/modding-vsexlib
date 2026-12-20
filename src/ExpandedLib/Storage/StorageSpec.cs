namespace ExpandedLib.Storage;

/// <summary>
/// The ground-storage layout <see cref="ExStorage.Classify"/> gives an item variant.
/// </summary>
/// <param name="Class">The class.</param>
/// <param name="Layout">The vanilla layout name, or null for <see cref="StorageClass.Kept"/> and
/// <see cref="StorageClass.Exempt"/>.</param>
/// <param name="Capacity">Items one block holds; 0 where the class has no layout of its own.</param>
/// <param name="CollisionY2">Height of the collision box of one layer, in blocks: one over
/// <paramref name="Layers"/> for a pile.</param>
/// <param name="ItemsPerLayer">Items in one pile layer; 0 outside <see cref="StorageClass.Pile"/>.</param>
/// <param name="CbScaleYByLayer">The <c>cbScaleYByLayer</c> property; 0 outside a pile.</param>
/// <param name="Reason">Why the item is exempt; null otherwise.</param>
/// <param name="Layers">Layers of a full pile; 0 outside <see cref="StorageClass.Pile"/>.</param>
/// <param name="Crossed">Each pile layer lies a quarter turn from the one below.</param>
/// <param name="UpSolid">A full pile carries a block set on it; true for every
/// <see cref="StorageClass.Pile"/> only.</param>
public sealed record StorageSpec(
  StorageClass Class,
  string? Layout,
  int Capacity,
  double CollisionY2,
  int ItemsPerLayer = 0,
  double CbScaleYByLayer = 0,
  string? Reason = null,
  int Layers = 0,
  bool Crossed = false,
  bool UpSolid = false
);
