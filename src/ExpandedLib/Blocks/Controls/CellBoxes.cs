using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Blocks;

/// <summary>The build stages at which a box stands: from <see cref="From"/> up to, not including,
/// <see cref="Until"/>. A stage is a construction's <c>CurrentCompletedStage</c>, 0 once placed.</summary>
/// <param name="From">The first stage the box stands at, 0 or more.</param>
/// <param name="Until">The first stage the box is gone at; <see cref="int.MaxValue"/> is never.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct StageSpan(int From, int Until) {
  /// <summary>The span of a box that stands at every stage.</summary>
  public static readonly StageSpan Always = new(0, int.MaxValue);

  /// <summary>Whether the box stands at <paramref name="stage"/>.</summary>
  public bool Holds(int stage) => stage >= From && stage < Until;
}

/// <summary>A control placed in one cell: its id and its selection box. On 1.22 the box in the
/// cell's <see cref="CellBoxes.Selection"/> that it names carries the id as vanilla's
/// <c>CuboidfWithId</c>; on 1.21 and 1.20 the id rides only here.</summary>
/// <param name="Id">The control id, non-empty; it matches a <see cref="BlockControl.Id"/>.</param>
/// <param name="Box">Cell units 0..1, north frame. When the cell has a Selection, the same instance as
/// the entry it names; Compose and Turned rely on that identity.</param>
public sealed record ControlBox(string Id, Cuboidf Box) {
  /// <summary>The stages the box stands at; every stage by default.</summary>
  public StageSpan Span { get; init; } = StageSpan.Always;
}

/// <summary>The leaves of one door in one cell. All boxes are cell units 0..1, north frame.</summary>
/// <param name="Control">The id of the door's control, non-empty.</param>
/// <param name="Shut">The leaf boxes while the door is shut.</param>
/// <param name="Open">The leaf boxes while the door is open.</param>
/// <param name="Opening">The opening the door clears; it documents the plan and is not used at runtime.</param>
/// <param name="OpenCollides">True when the open leaves still collide; false when they only select.</param>
public sealed record DoorLeaf(
  string Control,
  Cuboidf[] Shut,
  Cuboidf[] Open,
  Cuboidf[] Opening,
  bool OpenCollides
) {
  /// <summary>The id of the door this one is set in, or null for none. While that door is not
  /// <see cref="ControlState.Shown"/> (shut) these leaves neither select nor collide, whatever this door's
  /// own state.</summary>
  public string? Within { get; init; }
}

/// <summary>The pieces a cell carries over another cell that is not part of its structure's layout (a free
/// cell): selected and collided with as the carrying cell's own boxes, though they stand in the reached
/// cell. Read from a row's <c>reach</c> array, one entry per reached cell.</summary>
/// <param name="Offset">The reached cell from the carrying cell, north frame, at any distance; never
/// (0, 0, 0).</param>
/// <param name="Boxes">The pieces in the reached cell's units 0..1, north frame, each meant to lie inside that
/// cell. A null <see cref="CellBoxes.Collision"/> is no collision here, not the full cube; its own
/// <see cref="CellBoxes.Reaches"/> are ignored.</param>
public sealed record CellReach(Vec3i Offset, CellBoxes Boxes);

/// <summary>
/// The boxes of one cell as data: collision, selection, controls and doors, read from a
/// <c>fillerOffsets</c> row or <c>principalCell</c> attribute. Ids ride the selection boxes on 1.22
/// only (<c>CuboidfWithId</c>).
/// </summary>
/// <param name="Collision">Cell units 0..1 (a principal cell may pass them), north frame. Null is the
/// full cube; an empty array is no collision.</param>
/// <param name="Selection">Null selects one box over the collision boxes and shut door leaves, none when there
/// are neither; an empty array leaves the cell unselectable.</param>
/// <param name="Controls">Null is none.</param>
/// <param name="Doors">Null is none.</param>
/// <remarks><see cref="ParticleCollision"/> is not a constructor parameter; set it with an initializer.</remarks>
public sealed record CellBoxes(
  Cuboidf[]? Collision = null,
  Cuboidf[]? Selection = null,
  IReadOnlyList<ControlBox>? Controls = null,
  IReadOnlyList<DoorLeaf>? Doors = null
) {
  private const float Tolerance = 1e-4f;

  /// <summary>The boxes particles collide with, cell units 0..1, north frame. Null gives particles the
  /// cell's collision; an empty array lets them pass.</summary>
  public Cuboidf[]? ParticleCollision { get; init; }

  /// <summary>The stages each <see cref="Collision"/> box stands at, index for index; null is every box at
  /// every stage.</summary>
  public StageSpan[]? CollisionStages { get; init; }

  /// <summary>The stages each <see cref="Selection"/> box stands at, index for index; null is every box at
  /// every stage.</summary>
  public StageSpan[]? SelectionStages { get; init; }

  /// <summary>The stages each <see cref="ParticleCollision"/> box stands at, index for index; null is every
  /// box at every stage.</summary>
  public StageSpan[]? ParticleStages { get; init; }

  /// <summary>The pieces the cell carries over free cells, served after its own boxes on 1.22; null is
  /// none.</summary>
  public IReadOnlyList<CellReach>? Reaches { get; init; }

  /// <summary>Whether any box stands at fewer than every stage, a reached cell's included.</summary>
  public bool IsStaged =>
    CollisionStages != null
    || SelectionStages != null
    || ParticleStages != null
    || (Controls?.Any(c => c.Span != StageSpan.Always) ?? false)
    || (Reaches?.Any(r => r.Boxes.IsStaged) ?? false);

  /// <summary>The highest stage at which a box starts or stops standing, 0 when none is staged; the cell is
  /// the same at this stage and every stage above it.</summary>
  public int LastChange {
    get {
      int top = 0;
      foreach (StageSpan span in AllSpans())
        top = Math.Max(
          top,
          Math.Max(span.From, span.Until == int.MaxValue ? 0 : span.Until)
        );
      foreach (CellReach reach in Reaches ?? [])
        top = Math.Max(top, reach.Boxes.LastChange);
      return top;
    }
  }

  private IEnumerable<StageSpan> AllSpans() =>
    (CollisionStages ?? [])
      .Concat(SelectionStages ?? [])
      .Concat(ParticleStages ?? [])
      .Concat((Controls ?? []).Select(c => c.Span));

  /// <summary>
  /// The cell as it stands at <paramref name="stage"/>: the boxes and controls whose span holds it. A list
  /// that ends up empty is an empty array, never null, so an unbuilt cell has no collision and no selection.
  /// </summary>
  /// <param name="stage">A construction's built stage, 0 or more.</param>
  /// <returns>This cell when no box is staged; otherwise a cell with no stage arrays.</returns>
  public CellBoxes At(int stage) {
    if (!IsStaged)
      return this;
    return new CellBoxes(
      Standing(Collision, CollisionStages, stage),
      Standing(Selection, SelectionStages, stage),
      Controls?.Where(c => c.Span.Holds(stage)).ToArray(),
      Doors
    ) {
      ParticleCollision = Standing(ParticleCollision, ParticleStages, stage),
      Reaches = Reaches
        ?.Select(r => r with { Boxes = Reached(r).At(stage) })
        .ToArray(),
    };
  }

  /// <summary>A copy in which every box stands from <paramref name="stage"/> on, for a hand-written table of
  /// a staged block. A null collision becomes the full cube so that it can be staged.</summary>
  /// <param name="stage">The first stage the boxes stand at, 0 or more.</param>
  /// <returns>This cell when <paramref name="stage"/> is 0.</returns>
  public CellBoxes From(int stage) {
    if (stage <= 0)
      return this;
    StageSpan[] Spans(Cuboidf[] boxes) =>
      [.. boxes.Select(_ => new StageSpan(stage, int.MaxValue))];
    Cuboidf[] collision = Collision ?? [new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f)];
    return this with {
      Collision = collision,
      CollisionStages = Spans(collision),
      SelectionStages = Selection == null ? null : Spans(Selection),
      ParticleStages =
        ParticleCollision == null ? null : Spans(ParticleCollision),
      Controls = Controls
        ?.Select(c => c with { Span = new StageSpan(stage, int.MaxValue) })
        .ToArray(),
      Reaches = Reaches
        ?.Select(r => r with { Boxes = Reached(r).From(stage) })
        .ToArray(),
    };
  }

  /// <summary>Whether a box of the cell reaches past its faces, a door's leaves open or shut and the boxes of every
  /// stage counted; <see cref="Reaches"/> is not.</summary>
  internal bool Overhang =>
    CellSplitBlocks.Overhangs(Collision)
    || CellSplitBlocks.Overhangs(Selection)
    || (Controls ?? []).Any(c => CellSplitBlocks.Overhangs([c.Box]))
    || (Doors ?? []).Any(d =>
      CellSplitBlocks.Overhangs(d.Shut) || CellSplitBlocks.Overhangs(d.Open)
    );

  /// <summary>The boxes of <paramref name="reach"/> as a cell of their own: no collision for a null one and no
  /// further reaches.</summary>
  internal static CellBoxes Reached(CellReach reach) =>
    reach.Boxes.Collision != null && reach.Boxes.Reaches == null
      ? reach.Boxes
      : reach.Boxes with {
        Collision = reach.Boxes.Collision ?? [],
        Reaches = null,
      };

  private static Cuboidf[]? Standing(
    Cuboidf[]? boxes,
    StageSpan[]? spans,
    int stage
  ) {
    if (boxes == null || spans == null)
      return boxes;
    var standing = new List<Cuboidf>(boxes.Length);
    for (int i = 0; i < boxes.Length; i++)
      if (i >= spans.Length || spans[i].Holds(stage))
        standing.Add(boxes[i]);
    return [.. standing];
  }

  /// <summary>
  /// Reads a row's box keys. A control box equal within 1e-4 to a selection entry of the same
  /// <see cref="StageSpan"/> names it; any other is appended, or dropped when the row has no <c>selectionBoxes</c>.
  /// </summary>
  /// <remarks>A box object may carry <c>stage</c> and <c>until</c>. A <c>reach</c> entry is an offset
  /// <c>x</c>, <c>y</c>, <c>z</c> beside the box keys of the reached cell; one at (0, 0, 0), one with no box
  /// keys and a nested <c>reach</c> are skipped.</remarks>
  /// <returns>Null when the row has none of the box keys.</returns>
  public static CellBoxes? Read(JsonObject row) {
    if (
      !row["collisionBoxes"].Exists
      && !row["collisionBox"].Exists
      && !row["selectionBoxes"].Exists
      && !row["controls"].Exists
      && !row["doors"].Exists
      && !row["particleCollisionBoxes"].Exists
      && !row["reach"].Exists
    )
      return null;

    Cuboidf[]? collision = StructureFillers.ReadBoxes(
      row,
      out StageSpan[]? collisionStages
    );
    (Cuboidf[] Boxes, StageSpan[] Spans)? read = row["selectionBoxes"].Exists
      ? ReadSpanned(row["selectionBoxes"])
      : null;
    List<Cuboidf>? selection = read == null ? null : [.. read.Value.Boxes];
    List<StageSpan>? selectionSpans =
      read == null ? null : [.. read.Value.Spans];

    var controls = new List<ControlBox>();
    var named = new HashSet<int>();
    foreach (JsonObject node in row["controls"].AsArray() ?? []) {
      string id = node["id"].AsString() ?? "";
      Cuboidf box = node["box"].AsObject<Cuboidf>() ?? new Cuboidf();
      StageSpan span = SpanOf(node["box"]);
      if (selection != null) {
        int at = -1;
        for (int i = 0; i < selection.Count && at < 0; i++)
          if (
            !named.Contains(i)
            && selectionSpans![i] == span
            && Near(selection[i], box)
          )
            at = i;
        if (at < 0) {
          selection.Add(box);
          selectionSpans!.Add(span);
          at = selection.Count - 1;
        }
        named.Add(at);
        selection[at] = WithId(selection[at], id);
        box = selection[at];
      }
      controls.Add(new ControlBox(id, box) { Span = span });
    }

    var doors = new List<DoorLeaf>();
    foreach (JsonObject node in row["doors"].AsArray() ?? [])
      doors.Add(
        new DoorLeaf(
          node["control"].AsString() ?? "",
          ReadArray(node["shut"]),
          ReadArray(node["open"]),
          ReadArray(node["opening"]),
          node["openCollides"].AsBool(false)
        ) {
          Within = node["within"].AsString(),
        }
      );

    (Cuboidf[] Boxes, StageSpan[] Spans)? particles = row[
      "particleCollisionBoxes"
    ].Exists
      ? ReadSpanned(row["particleCollisionBoxes"])
      : null;
    var reaches = new List<CellReach>();
    foreach (JsonObject node in row["reach"].AsArray() ?? []) {
      var offset = new Vec3i(
        node["x"].AsInt(),
        node["y"].AsInt(),
        node["z"].AsInt()
      );
      if (offset.X == 0 && offset.Y == 0 && offset.Z == 0)
        continue;
      if (Read(node) is { } reached)
        reaches.Add(new CellReach(offset, reached with { Reaches = null }));
    }

    return new CellBoxes(collision, selection?.ToArray(), controls, doors) {
      ParticleCollision = particles?.Boxes,
      CollisionStages = collisionStages,
      SelectionStages = Staged(selectionSpans?.ToArray()),
      ParticleStages = Staged(particles?.Spans),
      Reaches = reaches.Count > 0 ? reaches : null,
    };
  }

  /// <summary>Writes the box keys into <paramref name="row"/> in the keys <see cref="Read"/> takes: one
  /// collision box as <c>collisionBox</c>, several or none as <c>collisionBoxes</c>, no key for a null or
  /// empty member, a <c>reach</c> entry per reach with its offset, and <c>stage</c> and <c>until</c> on a box
  /// that does not stand at every stage.</summary>
  public void WriteTo(JObject row) {
    if (Collision is { Length: 1 })
      row["collisionBox"] = Spanned(Collision[0], CollisionStages, 0);
    else if (Collision != null)
      row["collisionBoxes"] = Corners(Collision, CollisionStages);
    if (Selection != null)
      row["selectionBoxes"] = Corners(Selection, SelectionStages);
    if (ParticleCollision != null)
      row["particleCollisionBoxes"] = Corners(
        ParticleCollision,
        ParticleStages
      );
    if (Controls is { Count: > 0 })
      row["controls"] = new JArray(
        Controls.Select(c => new JObject {
          ["id"] = c.Id,
          ["box"] = Spanned(c.Box, c.Span),
        })
      );
    if (Doors is { Count: > 0 })
      row["doors"] = new JArray(
        Doors.Select(d => {
          var door = new JObject {
            ["control"] = d.Control,
            ["opening"] = Corners(d.Opening),
            ["open"] = Corners(d.Open),
            ["shut"] = Corners(d.Shut),
            ["openCollides"] = d.OpenCollides,
          };
          if (d.Within != null)
            door["within"] = d.Within;
          return door;
        })
      );
    if (Reaches is { Count: > 0 })
      row["reach"] = new JArray(
        Reaches.Select(r => {
          var entry = new JObject {
            ["x"] = r.Offset.X,
            ["y"] = r.Offset.Y,
            ["z"] = r.Offset.Z,
          };
          Reached(r).WriteTo(entry);
          return entry;
        })
      );
  }

  /// <summary>A copy turned by <paramref name="angle"/> degrees around the cell centre, the way
  /// <see cref="ExOrientation.RotateBoxes"/> turns a cell's collision. Ids and stage spans are kept; each
  /// reach's offset turns with <see cref="ExOrientation.RotateOffset(Vec3i, int)"/>.</summary>
  public CellBoxes Turned(int angle) =>
    Turned(box => ExOrientation.RotateBoxes([box], angle)[0]);

  /// <summary>A copy with every box passed through <paramref name="turn"/>, for a node's 3D rotation.
  /// <paramref name="turn"/> may drop the id (<c>Cuboidf.RotatedCopy</c> does); it is re-attached by
  /// position. <paramref name="turn"/> pivots on the cell centre: a reach's offset is where it takes the unit
  /// cell at that offset.</summary>
  public CellBoxes Turned(Func<Cuboidf, Cuboidf> turn) {
    Cuboidf[]? selection = Selection
      ?.Select(b => TurnKeepingId(b, turn))
      .ToArray();
    return new CellBoxes(
      Collision?.Select(turn).ToArray(),
      selection,
      Controls
        ?.Select(c => {
          int at = Selection == null ? -1 : IndexOfSame(Selection, c.Box);
          return c with {
            Box = at >= 0 ? selection![at] : TurnKeepingId(c.Box, turn),
          };
        })
        .ToArray(),
      Doors
        ?.Select(d =>
          d with {
            Shut = [.. d.Shut.Select(turn)],
            Open = [.. d.Open.Select(turn)],
            Opening = [.. d.Opening.Select(turn)],
          }
        )
        .ToArray()
    ) {
      ParticleCollision = ParticleCollision?.Select(turn).ToArray(),
      CollisionStages = CollisionStages,
      SelectionStages = SelectionStages,
      ParticleStages = ParticleStages,
      Reaches = Reaches
        ?.Select(r => new CellReach(
          TurnOffset(r.Offset, turn),
          r.Boxes.Turned(turn)
        ))
        .ToArray(),
    };
  }

  private static Vec3i TurnOffset(Vec3i offset, Func<Cuboidf, Cuboidf> turn) {
    Cuboidf cell = turn(
      new Cuboidf(
        offset.X,
        offset.Y,
        offset.Z,
        offset.X + 1,
        offset.Y + 1,
        offset.Z + 1
      )
    );
    return new Vec3i(
      (int)MathF.Round(Math.Min(cell.X1, cell.X2)),
      (int)MathF.Round(Math.Min(cell.Y1, cell.Y2)),
      (int)MathF.Round(Math.Min(cell.Z1, cell.Z2))
    );
  }

  private static int IndexOfSame(Cuboidf[] boxes, Cuboidf box) {
    for (int i = 0; i < boxes.Length; i++)
      if (ReferenceEquals(boxes[i], box))
        return i;
    return -1;
  }

  private static Cuboidf TurnKeepingId(Cuboidf box, Func<Cuboidf, Cuboidf> turn) {
    Cuboidf turned = turn(box);
#if GAME_GE_1_22
    if (box is CuboidfWithId { Id: { } id })
      return new CuboidfWithId(turned) { Id = id };
#endif
    return turned;
  }

  private static Cuboidf WithId(Cuboidf box, string id) {
#if GAME_GE_1_22
    return new CuboidfWithId(box) { Id = id };
#else
    return box;
#endif
  }

  private static Cuboidf[] ReadArray(JsonObject node) {
    var boxes = new List<Cuboidf>();
    foreach (JsonObject item in node.AsArray() ?? [])
      if (item.AsObject<Cuboidf>() is { } box)
        boxes.Add(box);
    return [.. boxes];
  }

  internal static StageSpan SpanOf(JsonObject node) =>
    new(
      node["stage"].Exists ? Math.Max(node["stage"].AsInt(0), 0) : 0,
      node["until"].Exists ? node["until"].AsInt(int.MaxValue) : int.MaxValue
    );

  internal static StageSpan[]? Staged(StageSpan[]? spans) =>
    spans != null && spans.Any(s => s != StageSpan.Always) ? spans : null;

  private static (Cuboidf[] Boxes, StageSpan[] Spans) ReadSpanned(
    JsonObject node
  ) {
    var boxes = new List<Cuboidf>();
    var spans = new List<StageSpan>();
    foreach (JsonObject item in node.AsArray() ?? [])
      if (item.AsObject<Cuboidf>() is { } box) {
        boxes.Add(box);
        spans.Add(SpanOf(item));
      }
    return ([.. boxes], [.. spans]);
  }

  private static JObject Spanned(Cuboidf box, StageSpan span) {
    JObject corners = ExBlockDef.Corners(box);
    if (span.From != 0)
      corners["stage"] = span.From;
    if (span.Until != int.MaxValue)
      corners["until"] = span.Until;
    return corners;
  }

  private static JObject Spanned(Cuboidf box, StageSpan[]? spans, int at) =>
    Spanned(
      box,
      spans != null && at < spans.Length ? spans[at] : StageSpan.Always
    );

  private static JArray Corners(Cuboidf[] boxes, StageSpan[]? spans = null) =>
    new(boxes.Select((box, at) => Spanned(box, spans, at)));

  private static bool Near(Cuboidf a, Cuboidf b) =>
    Math.Abs(a.X1 - b.X1) <= Tolerance
    && Math.Abs(a.Y1 - b.Y1) <= Tolerance
    && Math.Abs(a.Z1 - b.Z1) <= Tolerance
    && Math.Abs(a.X2 - b.X2) <= Tolerance
    && Math.Abs(a.Y2 - b.Y2) <= Tolerance
    && Math.Abs(a.Z2 - b.Z2) <= Tolerance;
}
