using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Catalogues;

/// <summary>One gesture of a <see cref="CraftSequence"/>: a tool held for a time while a hand
/// animation plays.</summary>
/// <param name="Tool">Item code the active-hand stack must match, wildcards allowed; null for bare hands.</param>
/// <param name="Offhand">Item code the off-hand stack must match; null when the off hand is not checked.</param>
/// <param name="Seconds">How long the step is held; above 0 for a timed step, 0 for one counted in Hits.</param>
/// <param name="Animation">Entity animation code played at each stroke; null for the held tool's <see cref="CraftToolDefault"/>.</param>
/// <param name="Help">Lang key of the interaction-help line beside the step's tool; null for none.</param>
/// <param name="At"><see cref="CraftStep.Vice"/>, which waits while the vice is open; null for the top.</param>
/// <param name="Sound">Asset path of the sound played at each stroke; null for the held tool's <see cref="CraftToolDefault"/>.</param>
/// <param name="Hits">Finished swings the step takes, kept when the player lets go; 0 for a timed step.</param>
/// <param name="Uses">Patterns of the laid stacks the step works in, hidden once it is done; null for none.</param>
/// <param name="Draws">Code the work is drawn as from this step's end until a later step names another.</param>
/// <param name="Cuts">True when the step removes metal, so a station may draw chips.</param>
/// <param name="Shape">Asset location of the shape the work shows from this step's end until a later step names another;
/// null for none. A sequence that names it cannot also name <see cref="Draws"/>.</param>
public sealed record CraftStep(
  string? Tool,
  string? Offhand,
  float Seconds,
  string? Animation,
  string? Help,
  string? At,
  string? Sound = null,
  int Hits = 0,
  string[]? Uses = null,
  string? Draws = null,
  bool Cuts = false,
  string? Shape = null
) {
  /// <summary>The patterns of <see cref="CraftStep"/> parameter <c>Uses</c>; empty for none.</summary>
  public string[] Uses { get; init; } = Uses ?? [];

  /// <summary>What a step takes when it declares no time of its own.</summary>
  public const float DefaultSeconds = 1f;

  /// <summary>The <see cref="At"/> value of a step worked in the face vice.</summary>
  public const string Vice = "vice";

  /// <summary>How long holding the step takes.</summary>
  /// <param name="stroke">Seconds of one swing of the held tool; above 0.</param>
  /// <returns><see cref="Seconds"/> for a timed step, <see cref="Hits"/> swings of
  /// <paramref name="stroke"/> for a counted one.</returns>
  public float Duration(float stroke) => Hits > 0 ? Hits * stroke : Seconds;
}

/// <summary>What a held tool does at each stroke of a step that names no animation or sound of its own.</summary>
/// <param name="Tool">Item code the held stack must match, wildcards allowed.</param>
/// <param name="Animation">Entity animation code started on the holder at each stroke; null for none.</param>
/// <param name="Sound">Asset path of the sound played at each stroke; null for none.</param>
/// <param name="Stroke">Seconds from one stroke to the next. Above 0.</param>
/// <param name="Strike">Seconds into a stroke at which the sound plays. From 0 up to <paramref name="Stroke"/>.</param>
public sealed record CraftToolDefault(
  string Tool,
  string? Animation,
  string? Sound,
  float Stroke = CraftToolDefault.DefaultStroke,
  float Strike = CraftToolDefault.DefaultStrike
) {
  /// <summary>The stroke of vanilla's anvil swing: its 30 frames at 1.33 times speed end at 0.73 s and
  /// the clip stays active through its ease-out, and the engine drops a start while the clip is
  /// active.</summary>
  public const float DefaultStroke = 1.05f;

  /// <summary>The strike of vanilla's anvil hit: soundAtFrame 16 over the 1.33 speed, frame 12 of 30, as
  /// ItemHammer reads it.</summary>
  public const float DefaultStrike = 0.3f;

  /// <summary>The hammer's default, vanilla's anvil swing and hit: the default of every registry before
  /// any declaration.</summary>
  public static CraftToolDefault Hammer { get; } =
    new("game:hammer-*", "hammerhit", "sounds/effect/anvilhit");
}

/// <summary>The sound a construction stage plays for a paid material that has no place sound of its own.</summary>
/// <param name="Material">Item or block code the paid stack must match, wildcards allowed.</param>
/// <param name="Sound">Asset location of the sound; a bare path loads from the <c>game</c> domain.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record CraftPlaceDefault(string Material, string Sound);

/// <summary>A stack a craft sheds beside its product.</summary>
/// <param name="Type"><c>item</c> or <c>block</c>.</param>
/// <param name="Code">Collectible code.</param>
/// <param name="Quantity">How many. At least one.</param>
public sealed record CraftByproduct(string Type, string Code, int Quantity);

/// <summary>The labour for one grid recipe: an ordered list of steps and the byproducts the craft sheds.</summary>
/// <param name="Recipe">The grid recipe's asset name, the key the sequence is filed under.</param>
/// <param name="Steps">The gestures, in order. At least one.</param>
/// <param name="Byproducts">Stacks shed beside the product; empty for none.</param>
/// <param name="Chips">Code of the collectible a chip pile is drawn as; null to use the first byproduct.</param>
public sealed record CraftSequence(
  string Recipe,
  CraftStep[] Steps,
  CraftByproduct[] Byproducts,
  string? Chips = null
) {
  /// <summary>The collectible code a chip pile is drawn as.</summary>
  /// <returns><see cref="Chips"/> when set, else the code of the first byproduct, else null.</returns>
  public string? ChipsCode => Chips ?? Byproducts.FirstOrDefault()?.Code;

  /// <summary>Teeth the sequence cuts, from the gear's drawing; 0 for a sequence that cuts none. A progress line
  /// of a step that names its teeth shares the step's hits evenly over them.</summary>
  public int Teeth { get; init; }

  /// <summary>The patterns of the steps already done.</summary>
  /// <param name="reached">Steps completed; clamped to 0 up to the step count.</param>
  /// <returns>Each completed step's <see cref="CraftStep.Uses"/> in step order; empty when none is
  /// completed or none names a pattern.</returns>
  public IEnumerable<string> UsedBefore(int reached) =>
    Steps.Take(Clamp(reached)).SelectMany(s => s.Uses);

  /// <summary>The collectible the work is drawn as after the steps already done.</summary>
  /// <param name="reached">Steps completed; clamped to 0 up to the step count.</param>
  /// <returns><see cref="CraftStep.Draws"/> of the latest completed step that has one; null when no
  /// completed step does.</returns>
  public string? DrawnBefore(int reached) =>
    Steps.Take(Clamp(reached)).LastOrDefault(s => s.Draws != null)?.Draws;

  /// <summary>The shape the work shows after the steps already done.</summary>
  /// <param name="reached">Steps completed; clamped to 0 up to the step count.</param>
  /// <returns><see cref="CraftStep.Shape"/> of the latest completed step that has one; null when no
  /// completed step does.</returns>
  public string? ShapeBefore(int reached) =>
    Steps.Take(Clamp(reached)).LastOrDefault(s => s.Shape != null)?.Shape;

  /// <summary>How many steps already done removed metal without drawing a shape of their own.</summary>
  /// <param name="reached">Steps completed; clamped to 0 up to the step count.</param>
  /// <returns>The completed steps with <see cref="CraftStep.Cuts"/> set and no
  /// <see cref="CraftStep.Draws"/>; 0 when none.</returns>
  public int CutsBefore(int reached) =>
    Steps.Take(Clamp(reached)).Count(s => s.Cuts && s.Draws == null);

  private int Clamp(int reached) => Math.Clamp(reached, 0, Steps.Length);
}

/// <summary>Every sequence one machine works, as a mod declares them. Merged into
/// <see cref="CraftSequenceRegistry"/>.</summary>
/// <param name="Schema">Schema version of the declaration.</param>
/// <param name="Machine">The machine these sequences belong to, e.g. <c>workbench</c>.</param>
/// <param name="Sequences">The sequences, in declaration order.</param>
/// <param name="Tools">The per-tool stroke defaults the file declares; null for none.</param>
/// <param name="Places">The per-material place sounds the file declares; null for none.</param>
public sealed record CraftSequenceSet(
  int Schema,
  string Machine,
  CraftSequence[] Sequences,
  CraftToolDefault[]? Tools = null,
  CraftPlaceDefault[]? Places = null
) {
  /// <summary>The schema this parser writes and reads up to.</summary>
  public const int CurrentSchema = SpecSchema.First;

  /// <summary>Parses and validates one sequence-set declaration. Returns false with a human-readable
  /// <paramref name="error"/> on any malformed field.</summary>
  public static bool TryParse(
    JsonObject? node,
    out CraftSequenceSet? set,
    out string? error
  ) {
    set = null;
    error = null;

    if (node is not { Exists: true }) {
      error = "missing sequence-set declaration";
      return false;
    }
    if (!SpecSchema.TryRead(node, CurrentSchema, out int schema, out error))
      return false;

    string machine = node["machine"].AsString("");
    if (string.IsNullOrWhiteSpace(machine)) {
      error =
        "missing 'machine' (the key the registry files these sequences under)";
      return false;
    }

    var sequences = new List<CraftSequence>();
    foreach (JsonObject sequenceNode in node["sequences"].AsArray() ?? []) {
      string recipe = sequenceNode["recipe"].AsString("");
      if (string.IsNullOrWhiteSpace(recipe)) {
        error = $"{machine}: a sequence names no 'recipe'";
        return false;
      }
      if (
        !TryParseSequence(
          machine,
          recipe,
          sequenceNode,
          out CraftSequence? sequence,
          out error
        )
      )
        return false;
      sequences.Add(sequence!);
    }

    var tools = new List<CraftToolDefault>();
    foreach (JsonObject toolNode in node["tools"].AsArray() ?? []) {
      string tool = toolNode["tool"].AsString("");
      if (string.IsNullOrWhiteSpace(tool)) {
        error = $"{machine}: a tool default names no 'tool'";
        return false;
      }
      string? animation = Blank(toolNode["animation"].AsString(""));
      string? sound = Blank(toolNode["sound"].AsString(""));
      if (animation == null && sound == null) {
        error =
          $"{machine}: the tool default of '{tool}' names no animation or sound";
        return false;
      }
      float stroke = toolNode["stroke"].AsFloat(CraftToolDefault.DefaultStroke);
      float strike = toolNode["strike"].AsFloat(CraftToolDefault.DefaultStrike);
      if (stroke <= 0f || strike < 0f || strike >= stroke) {
        error =
          $"{machine}: the tool default of '{tool}' strikes at {strike} seconds of a {stroke} second stroke";
        return false;
      }
      tools.Add(new CraftToolDefault(tool, animation, sound, stroke, strike));
    }

    var places = new List<CraftPlaceDefault>();
    foreach (JsonObject placeNode in node["places"].AsArray() ?? []) {
      string? material = Blank(placeNode["material"].AsString(""));
      if (material == null) {
        error = $"{machine}: a place sound names no 'material'";
        return false;
      }
      string? sound = Blank(placeNode["sound"].AsString(""));
      if (sound == null) {
        error = $"{machine}: the place sound of '{material}' names no 'sound'";
        return false;
      }
      places.Add(new CraftPlaceDefault(material, sound));
    }

    set = new CraftSequenceSet(
      schema,
      machine,
      [.. sequences],
      [.. tools],
      [.. places]
    );
    return true;
  }

  /// <summary>Parses and validates one sequence: its <c>steps</c>, <c>byproducts</c>, <c>chips</c> and
  /// <c>teeth</c>, filed under <paramref name="recipe"/>. The grammar a craft-sequence file and a job's
  /// <c>work</c> block share.</summary>
  /// <param name="machine">The machine the sequence belongs to, for the error text.</param>
  /// <param name="recipe">The key the sequence is filed under: a grid recipe's name or a job's id.</param>
  /// <param name="sequenceNode">The node holding the sequence's keys.</param>
  /// <param name="sequence">The sequence; null on failure.</param>
  /// <param name="error">Why the node is refused; null on success.</param>
  /// <returns>True when the node is a valid sequence.</returns>
  public static bool TryParseSequence(
    string machine,
    string recipe,
    JsonObject sequenceNode,
    out CraftSequence? sequence,
    out string? error
  ) {
    sequence = null;
    error = null;

    var steps = new List<CraftStep>();
    foreach (JsonObject stepNode in sequenceNode["steps"].AsArray() ?? []) {
      bool timed = stepNode["seconds"].Exists;
      bool counted = stepNode["hits"].Exists;
      if (timed && counted) {
        error =
          $"{machine}: a step of '{recipe}' names both 'seconds' and 'hits'";
        return false;
      }
      int hits = counted ? stepNode["hits"].AsInt(0) : 0;
      if (counted && hits < 1) {
        error =
          $"{machine}: a step of '{recipe}' takes {hits} hits, which is not a count";
        return false;
      }
      float seconds = counted
        ? 0f
        : stepNode["seconds"].AsFloat(CraftStep.DefaultSeconds);
      if (!counted && seconds <= 0f) {
        error =
          $"{machine}: a step of '{recipe}' holds for {seconds} seconds, which is not a time";
        return false;
      }
      string? at = Blank(stepNode["at"].AsString(""));
      if (at != null && at != CraftStep.Vice) {
        error =
          $"{machine}: a step of '{recipe}' works at '{at}', not '{CraftStep.Vice}'";
        return false;
      }
      string[] uses = [];
      if (stepNode["uses"].Exists) {
        if (!stepNode["uses"].IsArray()) {
          error =
            $"{machine}: a step of '{recipe}' names a 'uses' that is not a list";
          return false;
        }
        if (
          stepNode["uses"]
            .AsArray()
            .Any(u => u.Token?.Type != JTokenType.String)
        ) {
          error =
            $"{machine}: a step of '{recipe}' names a 'uses' entry that is not a string";
          return false;
        }
        uses = [.. stepNode["uses"].AsArray().Select(u => u.AsString(""))];
        if (uses.Any(string.IsNullOrWhiteSpace)) {
          error = $"{machine}: a step of '{recipe}' names a blank 'uses' entry";
          return false;
        }
      }
      string? draws = Blank(stepNode["draws"].AsString(""));
      if (stepNode["draws"].Exists && draws == null) {
        error = $"{machine}: a step of '{recipe}' names a blank 'draws'";
        return false;
      }
      if (
        stepNode["cuts"].Exists
        && stepNode["cuts"].Token?.Type != JTokenType.Boolean
      ) {
        error =
          $"{machine}: a step of '{recipe}' names a 'cuts' that is not true or false";
        return false;
      }
      string? shape = Blank(stepNode["shape"].AsString(""));
      if (stepNode["shape"].Exists && shape == null) {
        error = $"{machine}: a step of '{recipe}' names a blank 'shape'";
        return false;
      }
      steps.Add(
        new CraftStep(
          Blank(stepNode["tool"].AsString("")),
          Blank(stepNode["offhand"].AsString("")),
          seconds,
          Blank(stepNode["animation"].AsString("")),
          Blank(stepNode["help"].AsString("")),
          at,
          Blank(stepNode["sound"].AsString("")),
          hits,
          uses,
          draws,
          stepNode["cuts"].AsBool(false),
          shape
        )
      );
    }
    if (steps.Count == 0) {
      error = $"{machine}: the sequence of '{recipe}' has no steps";
      return false;
    }

    var byproducts = new List<CraftByproduct>();
    foreach (JsonObject byNode in sequenceNode["byproducts"].AsArray() ?? []) {
      string code = byNode["code"].AsString("");
      if (string.IsNullOrWhiteSpace(code)) {
        error = $"{machine}: a byproduct of '{recipe}' names no 'code'";
        return false;
      }
      int quantity = byNode["quantity"].AsInt(1);
      if (quantity < 1) {
        error =
          $"{machine}: the byproduct '{code}' of '{recipe}' has a 'quantity' of {quantity}";
        return false;
      }
      byproducts.Add(
        new CraftByproduct(byNode["type"].AsString("item"), code, quantity)
      );
    }

    string? chips = Blank(sequenceNode["chips"].AsString(""));
    if (sequenceNode["chips"].Exists && chips == null) {
      error = $"{machine}: the sequence of '{recipe}' names a blank 'chips'";
      return false;
    }
    int teeth = sequenceNode["teeth"].Exists
      ? sequenceNode["teeth"].AsInt(0)
      : 0;
    if (sequenceNode["teeth"].Exists && teeth < 1) {
      error = $"{machine}: the sequence of '{recipe}' names 'teeth' below 1";
      return false;
    }
    var parsed = new CraftSequence(recipe, [.. steps], [.. byproducts], chips) {
      Teeth = teeth,
    };
    if (
      parsed.Steps.Any(s => s.Draws != null)
      && parsed.Steps.Any(s => s.Shape != null)
    ) {
      error =
        $"{machine}: the sequence of '{recipe}' names both 'draws' and 'shape'";
      return false;
    }
    if (parsed.Steps.Any(s => s.Cuts) && parsed.ChipsCode == null) {
      error =
        $"{machine}: a step of '{recipe}' cuts, but the sequence names no 'chips' and sheds no byproduct";
      return false;
    }
    sequence = parsed;
    return true;
  }

  private static string? Blank(string? value) =>
    string.IsNullOrWhiteSpace(value) ? null : value;
}
