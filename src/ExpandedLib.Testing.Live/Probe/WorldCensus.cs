using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using HarmonyLib;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Common;
using Vintagestory.Common.Database;
using Vintagestory.Server;

namespace ExpandedLib.Testing.Live;

/// <summary>Counts a saved world: loads every finished chunk column of the save through the game, tallies
/// its blocks, block entities and stacks, unloads it, then adds the players' inventories and writes
/// <c>&lt;dataPath&gt;/probe/worldcounts.json</c>. Run it with no player online.</summary>
internal sealed class WorldCensus
{
  private const int ChunkSize = 32;
  private const int InFlight = 32;

  private readonly ICoreServerAPI _api;
  private readonly GameDatabase _database;
  private readonly List<Vec2i> _columns = [];
  private readonly WorldTally _tally = new();
  private readonly Dictionary<int, long> _blockIds = [];
  private readonly long _listener;
  private int _next;
  private int _pending;

  /// <summary>Whether columns are still being counted; false once the report is written or the run
  /// failed.</summary>
  public bool Active { get; private set; } = true;

  /// <summary>Reads the saved columns and starts loading them. Call on the main thread.</summary>
  public WorldCensus(ICoreServerAPI api)
  {
    _api = api;
    // The server keeps its save connection internal.
    _database = Traverse
      .Create(api.World)
      .Field("chunkThread")
      .Field("gameDatabase")
      .GetValue<GameDatabase>();
    foreach (DbChunk saved in _database.GetAllMapChunks())
    {
      if (
        ServerMapChunk.FromBytes(saved.Data).CurrentIncompletePass
        < EnumWorldGenPass.Done
      )
        _tally.Skipped++;
      else
        _columns.Add(new Vec2i(saved.Position.X, saved.Position.Z));
    }
    _listener = api.Event.RegisterGameTickListener(Tick, 20);
  }

  private void Tick(float dt)
  {
    if (!Active)
      return;
    try
    {
      while (_pending < InFlight && _next < _columns.Count)
        Load(_columns[_next++]);
      if (_pending == 0 && _next == _columns.Count)
        Finish();
    }
    catch (Exception e)
    {
      Fail(e);
    }
  }

  private void Load(Vec2i column)
  {
    _pending++;
    _api.WorldManager.LoadChunkColumnPriority(
      column.X,
      column.Y,
      new ChunkLoadOptions
      {
        OnLoaded = () =>
        {
          try
          {
            Count(column.X, column.Y);
            _api.WorldManager.UnloadChunkColumn(column.X, column.Y);
          }
          catch (Exception e)
          {
            Fail(e);
          }
          _pending--;
        },
      }
    );
  }

  private void Count(int cx, int cz)
  {
    int layers = _api.WorldManager.MapSizeY / ChunkSize;
    for (int cy = 0; cy < layers; cy++)
    {
      IServerChunk chunk =
        _api.WorldManager.GetChunk(cx, cy, cz)
        ?? throw new InvalidOperationException(
          $"column {cx} {cz} did not load"
        );
      chunk.Unpack_ReadOnly();
      CountBlocks(chunk);
      foreach (BlockEntity entity in chunk.BlockEntities.Values)
      {
        _tally.AddBlockEntity(entity.Block);
        var tree = new TreeAttribute();
        entity.ToTreeAttributes(tree);
        _tally.AddStacks(tree, _api.World);
      }
      foreach (Entity? entity in chunk.Entities ?? [])
      {
        if (entity == null)
          continue;
        _tally.AddStacks(entity.WatchedAttributes, _api.World);
        _tally.AddStacks(entity.Attributes, _api.World);
      }
    }
    _tally.Columns++;
  }

  private void CountBlocks(IServerChunk chunk)
  {
    IChunkBlocks data = chunk.Data;
    data.TakeBulkReadLock();
    try
    {
      for (int i = 0; i < data.Length; i++)
      {
        AddId(data.GetBlockIdUnsafe(i));
        AddId(data.GetFluid(i));
      }
    }
    finally
    {
      data.ReleaseBulkReadLock();
    }
    if (chunk is WorldChunk { Decors: { } decors })
      foreach (Block decor in decors.Values)
        AddId(decor.Id);
  }

  private void AddId(int id)
  {
    if (id != 0)
      _blockIds[id] = _blockIds.GetValueOrDefault(id) + 1;
  }

  /// <summary>The inventories of every player the save holds; none of them is online to be
  /// asked.</summary>
  private void CountPlayers()
  {
    var connection = Traverse
      .Create(_database)
      .Field("conn")
      .Field("sqliteConn")
      .GetValue<DbConnection>();
    var inventories = AccessTools.Field(
      typeof(ServerWorldPlayerData),
      "inventoriesSerialized"
    );
    using DbCommand command = connection.CreateCommand();
    command.CommandText = "SELECT data FROM playerdata";
    using DbDataReader reader = command.ExecuteReader();
    while (reader.Read())
    {
      using var saved = new MemoryStream((byte[])reader["data"]);
      var player = Serializer.Deserialize<ServerWorldPlayerData>(saved);
      if (
        inventories.GetValue(player)
        is not Dictionary<string, byte[]> serialized
      )
        continue;
      foreach (byte[] bytes in serialized.Values)
      {
        var tree = new TreeAttribute();
        tree.FromBytes(new BinaryReader(new MemoryStream(bytes)));
        _tally.AddStacks(tree, _api.World);
      }
    }
  }

  private void Finish()
  {
    Active = false;
    _api.Event.UnregisterGameTickListener(_listener);
    CountPlayers();
    foreach ((int id, long count) in _blockIds)
      _tally.AddBlock(_api.World.Blocks[id], count);
    string dir = Path.Combine(GamePaths.DataPath, "probe");
    Directory.CreateDirectory(dir);
    string path = Path.Combine(dir, "worldcounts.json");
    File.WriteAllText(path, _tally.ToJson());
    _api.Logger.Notification("[probe] counts done: {0}", path);
  }

  private void Fail(Exception e)
  {
    if (!Active)
      return;
    Active = false;
    _api.Event.UnregisterGameTickListener(_listener);
    _api.Logger.Error("[probe] counts failed: {0}", e);
  }
}
