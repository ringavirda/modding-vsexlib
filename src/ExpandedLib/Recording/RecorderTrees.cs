#if GAME_GE_1_22
using System;
using System.Collections.Generic;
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

  /// <summary>The block entity at <paramref name="pos"/> as its leaves: each leaf's path, the tree's own keys joined
  /// with <c>/</c>, to its JSON text. An array is one leaf, written whole.</summary>
  /// <returns>Null when the cell has no block entity or reading it threw.</returns>
  public static Dictionary<string, string>? Flat(
    IBlockAccessor accessor,
    BlockPos pos
  )
  {
    BlockEntity? be = accessor.GetBlockEntity(pos);
    if (be == null)
      return null;
    try
    {
      var tree = new TreeAttribute();
      be.ToTreeAttributes(tree);
      var leaves = new Dictionary<string, string>();
      Leaves(JToken.Parse(tree.ToJsonToken()), "", leaves);
      return leaves;
    }
    catch (Exception)
    {
      return null;
    }
  }

  private static void Leaves(
    JToken token,
    string path,
    Dictionary<string, string> into
  )
  {
    if (token is JObject obj)
      foreach (JProperty property in obj.Properties())
        Leaves(
          property.Value,
          path.Length == 0 ? property.Name : path + "/" + property.Name,
          into
        );
    else
      into[path] = token.ToString(Newtonsoft.Json.Formatting.None);
  }
}
#endif
