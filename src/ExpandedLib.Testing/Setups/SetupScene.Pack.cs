#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Machines;
using ExpandedLib.Scenarios;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace ExpandedLib.Testing;

public sealed partial class SetupScene
{
  private SetupPack? _pack;
  private int _spawnsSeen;
  private readonly HashSet<ItemStack> _given = new(
    ReferenceEqualityComparer.Instance
  );
  private readonly HashSet<ItemStack> _picked = new(
    ReferenceEqualityComparer.Instance
  );

  private void StartPack(System.Func<string, SetupFileModel?>? stages)
  {
    if (Model.Pack == null)
      return;
    try
    {
      _pack = SetupPack.Start(Model, stages ?? (_ => null));
    }
    catch (InvalidOperationException e)
    {
      throw Fail("pack", e.Message);
    }
  }

  private void Draw(string where, string code, int count, string? pin = null)
  {
    if (_pack == null || count <= 0)
      return;
    try
    {
      _pack.Draw(code, count, where, pin);
    }
    catch (InvalidOperationException e)
    {
      throw Fail(where, e.Message);
    }
  }

  private void Draw(string where, ItemStack stack) =>
    Draw(where, stack.Collectible.Code.ToString(), stack.StackSize);

  private void Give(ItemStack? stack)
  {
    if (stack != null)
      _pack?.Give(stack.Collectible.Code.ToString(), stack.StackSize);
  }

  private void DrawBlock(
    string where,
    string code,
    BlockPos at,
    string? pin = null,
    BlockPos? cell = null
  )
  {
    if (_pack is not { DrawsBlocks: true } || _pack.TakeStanding(code, cell))
      return;
    Draw(where, _pack.HeldFor(World.World, code, at), 1, pin);
  }

  private void DrawStages(
    string where,
    ExRightClickConstruction construction,
    string pin,
    BlockPos cell,
    int target,
    IReadOnlyDictionary<string, string> materials
  )
  {
    if (_pack is not { DrawsBlocks: true } || _pack.TookStanding(cell))
      return;
    for (int i = construction.CurrentCompletedStage + 1; i <= target; i++)
    {
      foreach (
        string? tool in new[]
        {
          construction.Stages[i].Tool,
          construction.Stages[i].OffHandTool,
        }
      )
        if (
          tool != null
          && !_pack.HeldKeys.Any(k => WildcardUtil.Match(tool, k))
        )
          throw Fail(
            where,
            $"the pack holds no {tool} for stage {i} of {pin}."
          );
      foreach (
        ExConstructionIngredient need in construction.Stages[i].RequireStacks
          ?? []
      )
        Draw(
          where,
          SetupConstruction.DrawnCode(need.Code.ToString(), materials),
          need.Quantity,
          pin
        );
    }
  }

  private void GiveSpawns()
  {
    List<(ItemStack Stack, Vec3d At)> spawns = World.Spawns;
    if (_pack == null || _laid.Count == 0)
    {
      _spawnsSeen = spawns.Count;
      return;
    }
    var cells = _laid.Concat(
      _placed.Values.SelectMany(p => p.Cells).Select(c => (c.X, c.Y, c.Z))
    );
    int x0 = cells.Min(c => c.X) - 1,
      x1 = cells.Max(c => c.X) + 1;
    int y0 = cells.Min(c => c.Y) - 1,
      y1 = cells.Max(c => c.Y) + 1;
    int z0 = cells.Min(c => c.Z) - 1,
      z1 = cells.Max(c => c.Z) + 1;
    foreach (var (stack, at) in spawns.Skip(_spawnsSeen))
      if (
        Math.Floor(at.X) >= x0
        && Math.Floor(at.X) <= x1
        && Math.Floor(at.Y) >= y0
        && Math.Floor(at.Y) <= y1
        && Math.Floor(at.Z) >= z0
        && Math.Floor(at.Z) <= z1
      )
      {
        Give(stack);
        _given.Add(stack);
      }
    _spawnsSeen = spawns.Count;
  }

  private void DrawMetal(string where, IEnumerable<BlockPos> cells)
  {
    if (_pack == null)
      return;
    foreach (var (metal, units) in MetalIn(cells))
      Draw(where, metal, units);
  }

  private IEnumerable<(string Metal, int Units)> MetalIn(
    IEnumerable<BlockPos> cells
  ) =>
    cells
      .Select(View.MoltenCellAt)
      .OfType<MoltenCellReading>()
      .Where(r => r.Amount > 0)
      .GroupBy(r => SetupPack.MetalCode(r.Metal))
      .Select(g => (g.Key, g.Sum(r => r.Amount)));

  private void DrawBill(
    string where,
    CraftOrder order,
    JObject? with,
    int times
  )
  {
    if (_pack == null)
      return;
    ItemStack[] laid =
    [
      .. order
        .Inputs.Where(i => !i.Ingredient.IsTool)
        .Select(i => Laid(order, i, with, where)),
    ];
    foreach (var bill in laid.GroupBy(s => s.Collectible.Code.ToString()))
      Draw(
        where,
        bill.Key,
        bill.Sum(s => s.StackSize * (CraftBills.Vessel(order, s) ? 1 : times))
      );
    if (
      laid.Any(s => CraftBills.Vessel(order, s))
      && CraftBills.Liquid(order.Grid) is { } liquid
    )
      Draw(
        where,
        liquid.Content.ToString(),
        CraftBills.Portions(World.World, liquid, times)
      );
  }

  private SetupPackRecord? CheckPack()
  {
    if (_pack == null)
      return null;
    BlockPos[] cells =
    [
      .. _placed
        .Values.SelectMany(p => p.Cells)
        .GroupBy(c => (c.X, c.Y, c.Z))
        .Select(g => g.First()),
    ];
    BlockPos[] molten =
    [
      .. _laid
        .Select(c => new BlockPos(c.X, c.Y, c.Z))
        .Concat(cells)
        .GroupBy(c => (c.X, c.Y, c.Z))
        .Select(g => g.First()),
    ];
    foreach (var (metal, units) in MetalIn(molten))
      _pack.Give(metal, units);
    (string Code, BlockPos Cell)[] standing =
    [
      .. cells
        .Select(c => (Block: World.GetBlock(c), Cell: c))
        .Where(b => b.Block.Id != 0)
        .Select(b => (b.Block.Code.ToString(), b.Cell)),
    ];
    try
    {
      _pack.CheckStanding(standing);
      if (!Model.IsVariant)
        _pack.CheckEnds();
    }
    catch (InvalidOperationException e)
    {
      throw Fail("pack", e.Message);
    }
    return _pack.Record(standing);
  }
}
#endif
