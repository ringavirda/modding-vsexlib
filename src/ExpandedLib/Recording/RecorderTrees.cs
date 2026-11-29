#if GAME_GE_1_22
using System;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Recording;

/// <summary>Reads a block entity's saved tree as JSON, on either side.</summary>
internal static class RecorderTrees
{
  /// <summary>The block entity at <paramref name="pos"/> as the properties a result entry holds.</summary>
  /// <returns><c>{"tree": ...}</c>; <c>{"treeError": message}</c> when saving or parsing the tree threw;
  /// an empty object when the cell has no block entity.</returns>
  public static JObject Read(IBlockAccessor accessor, BlockPos pos)
  {
    var result = new JObject();
    BlockEntity? be = accessor.GetBlockEntity(pos);
    if (be == null)
      return result;
    try
    {
      var tree = new TreeAttribute();
      be.ToTreeAttributes(tree);
      result["tree"] = JToken.Parse(tree.ToJsonToken());
    }
    catch (Exception e)
    {
      result["treeError"] = e.Message;
    }
    return result;
  }
}
#endif
