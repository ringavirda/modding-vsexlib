using System.Collections.Generic;
using ExpandedLib.Industry.Machining;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests.Machining;

/// <summary>The turn a mounted piece's renderer holds between frames.</summary>
public sealed class MountedPieceRendererTests {
  // Fails when the angle advances while the machine is not cutting, as it would on IsRunning.
  [Fact]
  public void The_piece_turns_only_while_cutting() {
    float cutting = MountedPieceRenderer.Step(1f, 90f, 0.5f, true);
    float idle = MountedPieceRenderer.Step(1f, 90f, 0.5f, false);

    Assert.Equal(1f + System.MathF.PI / 4f, cutting, 4);
    Assert.Equal(1f, idle);
  }

  // Fails when Next ignores the driven angle and steps instead (mutant: Next returns Step(...)).
  [Fact]
  public void A_driven_spindle_angle_overrides_the_step() {
    Assert.Equal(1.0f, MountedPieceRenderer.Next(1.0f, 0f, 180f, 1f, true));
  }

#if GAME_GE_1_22
  private sealed class SourceItem : Item, IContainedMeshSource
  {
    public int Generated;

    public MeshData GenMesh(
      ItemSlot slot,
      ITextureAtlasAPI targetAtlas,
      BlockPos atBlockPos
    )
    {
      Generated++;
      return new MeshData(4, 6);
    }

    public string GetMeshCacheKey(ItemSlot slot) =>
      "stage-" + slot.Itemstack.Attributes.GetInt("stage");
  }

  // Fails when the piece mesh is keyed by item code alone (mutant: key by code only).
  [Fact]
  public void Mounted_piece_keys_by_its_mesh_source()
  {
    ICoreClientAPI capi = Substitute.For<ICoreClientAPI>();
    ((ICoreAPI)capi).ObjectCache.Returns([]);
    var item = new SourceItem { Code = new AssetLocation("walk:blank") };
    ItemStack Stage(int stage)
    {
      var stack = new ItemStack(item);
      stack.Attributes.SetInt("stage", stage);
      return stack;
    }

    MeshData? one = MachineToolRenderer.PieceMesh(capi, null!, Stage(1));
    MeshData? two = MachineToolRenderer.PieceMesh(capi, null!, Stage(2));
    MeshData? oneAgain = MachineToolRenderer.PieceMesh(capi, null!, Stage(1));

    Assert.NotSame(one, two);
    Assert.Same(one, oneAgain);
    Assert.Equal(2, item.Generated);
  }
#endif
}
