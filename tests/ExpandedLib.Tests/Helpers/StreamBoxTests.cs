using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Helpers;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// <see cref="StreamRenderer.StreamBox"/> and <see cref="StreamRenderer.StreamMesh"/>: the spout's opening
/// carried down a pour, from the slope foot's stream (x 7.25-8.75, z 8-9, lip 17.83 down to the basin metal
/// at 14.4 in the north frame), and the still, necked column a renderer uploads for it.
/// </summary>
public class StreamBoxTests {
  private static readonly Vec3f Lip = new(8f, 17.83f, 8.5f);

  // Fails when the rotation sign is flipped: 90 and 270 trade places.
  [Theory]
  [InlineData(0f, 7.25f, 8f, 8.75f, 9f)]
  [InlineData(90f, 8f, 7.25f, 9f, 8.75f)]
  [InlineData(180f, 7.25f, 7f, 8.75f, 8f)]
  [InlineData(270f, 7f, 7.25f, 8f, 8.75f)]
  public void StreamBox_TurnsWithBlock(
    float rotation,
    float x1,
    float z1,
    float x2,
    float z2
  ) {
    Cuboidf box = StreamRenderer.StreamBox(
      Lip,
      14.4f,
      1.5f,
      1f,
      rotation * GameMath.DEG2RAD
    );

    Assert.Equal(x1, box.X1, 3);
    Assert.Equal(z1, box.Z1, 3);
    Assert.Equal(x2, box.X2, 3);
    Assert.Equal(z2, box.Z2, 3);
    Assert.Equal(14.4f, box.Y1, 3);
    Assert.Equal(17.83f, box.Y2, 3);
  }

  // Fails when width and depth swap: x would span the depth.
  [Fact]
  public void StreamBox_WidthAndDepth() {
    Cuboidf box = StreamRenderer.StreamBox(Lip, 14.4f, 3f, 1f, 0f);

    Assert.Equal(3f, box.X2 - box.X1, 3);
    Assert.Equal(1f, box.Z2 - box.Z1, 3);
  }

  private sealed class TestStream(
    BlockPos pos,
    ICoreClientAPI api,
    float rotationY,
    bool bind = false
  ) : StreamRenderer(pos, api, Lip, 14.4f, 1.5f, 1f, rotationY) {
    public override double RenderOrder => 0.5;

    protected override void ConfigureShader(
      IStandardShaderProgram shader,
      IRenderAPI render
    ) { }

    protected override bool BindStreamTexture(IRenderAPI render) => bind;
  }

  private static MeshData UploadedMesh(float rotationY) {
    ICoreClientAPI api = Substitute.For<ICoreClientAPI>();
    MeshData? uploaded = null;
    api.Render.UploadMesh(Arg.Do<MeshData>(m => uploaded = m));
    _ = new TestStream(new BlockPos(0, 0, 0), api, rotationY);
    return uploaded!;
  }

  // Fails when the vertex colour is left at zero: the shader multiplies it in and discards alpha 0.
  [Fact]
  public void Mesh_VertexColourOpaqueWhite() {
    MeshData mesh = UploadedMesh(0f);

    Assert.Equal(mesh.VerticesCount * 4, mesh.Rgba.Length);
    Assert.All(mesh.Rgba, b => Assert.Equal(byte.MaxValue, b));
  }

  // The x and z spans, in voxels, of the mesh's vertices at each height, from the landing up.
  private static List<(float Y, float X, float Z)> Rings(MeshData mesh) {
    var byHeight = new SortedDictionary<float, List<(float X, float Z)>>();
    for (int i = 0; i < mesh.VerticesCount; i++) {
      float y = MathF.Round(mesh.xyz[i * 3 + 1] * 16f, 3);
      if (!byHeight.TryGetValue(y, out var points))
        byHeight[y] = points = [];
      points.Add((mesh.xyz[i * 3] * 16f, mesh.xyz[i * 3 + 2] * 16f));
    }
    return byHeight
      .Select(kv =>
        (
          kv.Key,
          kv.Value.Max(p => p.X) - kv.Value.Min(p => p.X),
          kv.Value.Max(p => p.Z) - kv.Value.Min(p => p.Z)
        )
      )
      .ToList();
  }

  // Fails when the body is drawn at the spout's width (mutant: CoreVoxels 1.5) or the neck takes its full 2 voxels of
  // a 3.43 voxel fall (mutant: no third cap): the body is 1 x 1 voxel from 15.4 up to 16.687.
  [Fact]
  public void Mesh_BodyIsOneVoxelSquare() {
    List<(float Y, float X, float Z)> rings = Rings(UploadedMesh(0f));

    Assert.Equal(4, rings.Count);
    Assert.Equal(15.4f, rings[1].Y, 3);
    Assert.Equal(1f, rings[1].X, 3);
    Assert.Equal(1f, rings[1].Z, 3);
    Assert.Equal(16.687f, rings[2].Y, 3);
    Assert.Equal(1f, rings[2].X, 3);
    Assert.Equal(1f, rings[2].Z, 3);
  }

  // Fails when the lip ring is drawn at the body's section (mutant: rings[0] at CoreVoxels): the stream then leaves a
  // 1.5 x 1 spout as a 1 x 1 bar with no taper.
  [Fact]
  public void Mesh_TapersFromTheSpoutAtTheLip() {
    List<(float Y, float X, float Z)> rings = Rings(UploadedMesh(0f));

    Assert.Equal(17.83f, rings[^1].Y, 3);
    Assert.Equal(1.5f, rings[^1].X, 3);
    Assert.Equal(1f, rings[^1].Z, 3);
  }

  // Fails when the top face is dropped (mutant: no top quad in StreamMesh): at the lip height 17.83 an upward face
  // must cover the 1.5 x 1 opening, x 7.25-8.75 and z 8-9.
  [Fact]
  public void Mesh_TopFaceCoversTheOpening() {
    MeshData mesh = UploadedMesh(0f);

    List<int> top = [];
    for (int i = 0; i < mesh.VerticesCount; i++)
      if (MathF.Abs(mesh.xyz[i * 3 + 1] * 16f - 17.83f) < 0.001f)
        top.Add(i);
    var up = new List<int[]>();
    for (int t = 0; t + 2 < mesh.IndicesCount; t += 3) {
      int[] tri = [mesh.Indices[t], mesh.Indices[t + 1], mesh.Indices[t + 2]];
      if (tri.All(top.Contains) && Normal(mesh, tri) > 0.001f)
        up.Add(tri);
    }

    float area = up.Sum(tri => Normal(mesh, tri)) / 2f * 256f;
    Assert.Equal(1.5f, area, 3);
  }

  // Y component of the triangle's cross product, in block units squared.
  private static float Normal(MeshData mesh, int[] tri) {
    float ax = mesh.xyz[tri[1] * 3] - mesh.xyz[tri[0] * 3],
      az = mesh.xyz[tri[1] * 3 + 2] - mesh.xyz[tri[0] * 3 + 2],
      bx = mesh.xyz[tri[2] * 3] - mesh.xyz[tri[0] * 3],
      bz = mesh.xyz[tri[2] * 3 + 2] - mesh.xyz[tri[0] * 3 + 2];
    return az * bx - ax * bz;
  }

  // Fails when the foot is drawn at the body's section (mutant: FootVoxels 1): the stream then lands as thin as it
  // falls.
  [Fact]
  public void Mesh_ThickensWhereItLands() {
    List<(float Y, float X, float Z)> rings = Rings(UploadedMesh(0f));

    Assert.Equal(14.4f, rings[0].Y, 3);
    Assert.Equal(2f, rings[0].X, 3);
    Assert.Equal(2f, rings[0].Z, 3);
  }

  // Fails when a short fall keeps the full neck and spread (mutant: no third-of-the-fall cap): on a 1.5 voxel drop the
  // neck ring would stand under the foot's top.
  [Fact]
  public void Mesh_ShortFallSplitsInThirds() {
    MeshData mesh = StreamRenderer.StreamMesh(
      new Vec3f(8f, 3f, 8f),
      1.5f,
      1.5f,
      1f,
      0f
    );

    List<float> heights = Rings(mesh).Select(r => r.Y).ToList();

    Assert.Equal([1.5f, 2f, 2.5f, 3f], heights);
  }

  // Fails when the lip ring ignores the turn (mutant: Ring passes 0 for the rotation): at a quarter turn the 1.5 x 1
  // opening spans x 8-9 and z 7.25-8.75, as StreamBox turns it.
  [Fact]
  public void Mesh_LipRingFollowsRotation() {
    MeshData mesh = UploadedMesh(MathF.PI / 2f);

    List<(float X, float Z)> lip = [];
    for (int i = 0; i < mesh.VerticesCount; i++)
      if (MathF.Abs(mesh.xyz[i * 3 + 1] * 16f - 17.83f) < 0.001f)
        lip.Add((mesh.xyz[i * 3] * 16f, mesh.xyz[i * 3 + 2] * 16f));

    Assert.Equal(8f, lip.Min(p => p.X), 3);
    Assert.Equal(9f, lip.Max(p => p.X), 3);
    Assert.Equal(7.25f, lip.Min(p => p.Z), 3);
    Assert.Equal(8.75f, lip.Max(p => p.Z), 3);
  }

  // Fails when the texture scroll returns (mutant: OnRenderFrame writes the UVs from ElapsedMilliseconds and calls
  // UpdateMesh): a drawn frame 0.4 s later must leave the uploaded mesh alone.
  [Fact]
  public void Frame_HasNoTimeTerm() {
    ICoreClientAPI api = Substitute.For<ICoreClientAPI>();
    MeshData? uploaded = null;
    api.Render.UploadMesh(Arg.Do<MeshData>(m => uploaded = m));
    api.World.Player.Entity.Returns(Substitute.For<EntityPlayer>());
    var stream = new TestStream(new BlockPos(0, 0, 0), api, 0f, bind: true) {
      Visible = true,
    };
    float[] before = uploaded!.Uv.ToArray();

    api.ElapsedMilliseconds.Returns(400L);
    stream.OnRenderFrame(0.016f, EnumRenderStage.Opaque);
    api.ElapsedMilliseconds.Returns(800L);
    stream.OnRenderFrame(0.016f, EnumRenderStage.Opaque);

    api.Render.Received(2).RenderMesh(Arg.Any<MeshRef>());
    api.Render.DidNotReceiveWithAnyArgs().UpdateMesh(default!, default!);
    Assert.Equal(before, uploaded.Uv);
  }
}
