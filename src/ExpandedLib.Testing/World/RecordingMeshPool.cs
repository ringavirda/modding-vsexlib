#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace ExpandedLib.Testing;

/// <summary>An <see cref="ITerrainMeshPool"/> that keeps every mesh it is handed instead of
/// uploading it. A mesh with a face whose texture is not on the block atlas throws
/// <see cref="RetryTesselationException"/>, as the chunk tesselator does when the texture matches
/// none of its pools.</summary>
internal sealed class RecordingMeshPool : ITerrainMeshPool
{
  private readonly List<PooledMesh> _meshes = [];

  internal IReadOnlyList<PooledMesh> Meshes => _meshes;

  public void AddMeshData(MeshData data, int lodLevel = 1) =>
    _meshes.Add(new PooledMesh(OnBlockAtlas(data), lodLevel, false));

  public void AddMeshData(MeshData data, float[] tfMatrix, int lodLevel = 1) =>
    _meshes.Add(
      new PooledMesh(
        OnBlockAtlas(data).Clone().MatrixTransform(tfMatrix),
        lodLevel,
        false
      )
    );

  public void AddMeshData(
    MeshData data,
    ColorMapData colorMapData,
    int lodLevel = 1
  ) => _meshes.Add(new PooledMesh(OnBlockAtlas(data), lodLevel, false));

  internal void AddBlockMesh(MeshData data) =>
    _meshes.Add(new PooledMesh(OnBlockAtlas(data), 1, true));

  // JsonTesselator.AddJsonModelDataToMesh reads each face's texture as TextureIds[TextureIndices[face]].
  private static MeshData OnBlockAtlas(MeshData data)
  {
    if (data?.TextureIds == null || data.TextureIndices == null)
      return data!;
    int faces = Math.Min(data.XyzFacesCount, data.TextureIndicesCount);
    for (int face = 0; face < faces; face++)
    {
      int id = data.TextureIds[data.TextureIndices[face]];
      if (id != DrawTextures.BlockAtlasId)
        throw new RetryTesselationException(
          $"textureid {id} did not yet match an atlas pool"
        );
    }
    return data;
  }
}
#endif
