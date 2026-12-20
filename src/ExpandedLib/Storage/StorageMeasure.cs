namespace ExpandedLib.Storage;

/// <summary>
/// What a shape file gives of one item variant: the input of <see cref="StorageFacts"/>.
/// </summary>
/// <param name="A">Longest posed extent in voxels (16 is one block).</param>
/// <param name="B">Middle posed extent in voxels.</param>
/// <param name="C">Thinnest posed extent in voxels.</param>
/// <param name="Fill">Share of the A x B x C box the drawn elements cover, voxelised at a quarter
/// voxel, 0 to 1.</param>
/// <param name="Texture">The variant's first texture as a qualified asset location, or null when it
/// names none.</param>
public sealed record StorageMeasure(
  double A,
  double B,
  double C,
  double Fill,
  string? Texture
);
