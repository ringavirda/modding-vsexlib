using System.Collections.Generic;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Testing.Live;

/// <summary>What a saved world holds, by code: blocks, block entities and stacks, with every code the
/// loaded mods do not know.</summary>
internal sealed class WorldTally
{
  /// <summary>Chunk columns counted.</summary>
  public int Columns { get; set; }

  /// <summary>Saved map chunks left uncounted, their worldgen unfinished.</summary>
  public int Skipped { get; set; }

  /// <summary>Blocks of the solid, fluid and decor layers, air excluded.</summary>
  public SortedDictionary<string, long> Blocks { get; } =
    new(System.StringComparer.Ordinal);

  /// <summary>Block entities, by the code of the block they stand in.</summary>
  public SortedDictionary<string, long> BlockEntities { get; } =
    new(System.StringComparer.Ordinal);

  /// <summary>Stack sizes summed, keyed <c>item &lt;code&gt;</c> or <c>block &lt;code&gt;</c>.</summary>
  public SortedDictionary<string, long> Stacks { get; } =
    new(System.StringComparer.Ordinal);

  public SortedSet<string> Unknown { get; } =
    new(System.StringComparer.Ordinal);

  /// <summary>Counts <paramref name="count"/> blocks of one kind. Air counts for nothing; a missing
  /// block's placeholder is counted and listed as unknown.</summary>
  public void AddBlock(Block block, long count)
  {
    if (block.Id == 0 || count == 0)
      return;
    string code = block.Code?.ToString() ?? "#" + block.Id;
    if (block.IsMissing || block.Code == null)
      Unknown.Add("block " + code);
    Add(Blocks, code, count);
  }

  public void AddBlockEntity(Block? block) =>
    Add(BlockEntities, block?.Code?.ToString() ?? "(no block)", 1);

  /// <summary>Counts every stack in a tree, those in nested trees and in a stack's own attributes
  /// included. Resolves each stack against <paramref name="world"/>.</summary>
  public void AddStacks(ITreeAttribute tree, IWorldAccessor world)
  {
    foreach (KeyValuePair<string, IAttribute> pair in tree)
      AddStacks(pair.Value, world);
  }

  private void AddStacks(IAttribute attribute, IWorldAccessor world)
  {
    switch (attribute)
    {
      case ItemstackAttribute { value: { } stack }:
        AddStack(stack, world);
        break;
      case ITreeAttribute nested:
        AddStacks(nested, world);
        break;
      case TreeArrayAttribute { value: { } trees }:
        foreach (TreeAttribute nested in trees)
          if (nested != null)
            AddStacks(nested, world);
        break;
    }
  }

  private void AddStack(ItemStack stack, IWorldAccessor world)
  {
    string kind = stack.Class == EnumItemClass.Block ? "block" : "item";
    if (!stack.ResolveBlockOrItem(world) || stack.Collectible.Code == null)
    {
      Unknown.Add($"{kind} #{stack.Id}");
      Add(Stacks, $"{kind} #{stack.Id}", stack.StackSize);
      return;
    }
    string key = $"{kind} {stack.Collectible.Code}";
    if (stack.Collectible.IsMissing)
      Unknown.Add(key);
    Add(Stacks, key, stack.StackSize);
    if (stack.Attributes != null)
      AddStacks(stack.Attributes, world);
  }

  private static void Add(
    SortedDictionary<string, long> counts,
    string key,
    long count
  ) => counts[key] = counts.GetValueOrDefault(key) + count;

  public string ToJson() =>
    JsonConvert.SerializeObject(
      new
      {
        columns = Columns,
        skipped = Skipped,
        blocks = Blocks,
        blockEntities = BlockEntities,
        stacks = Stacks,
        unknown = Unknown,
      },
      Formatting.Indented
    );
}
