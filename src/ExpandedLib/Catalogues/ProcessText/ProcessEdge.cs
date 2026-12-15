using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>One way a collectible is made from another: the unit tooltips and the handbook lists print from.</summary>
/// <param name="Input">Full code of what is consumed.</param>
/// <param name="InputCount">How many of <paramref name="Input"/> the process takes. At least one.</param>
/// <param name="Output">Full code of what is made. Empty for a note: an action line with nothing after the colon.</param>
/// <param name="OutputCount">How many of <paramref name="Output"/> it yields. At least one.</param>
/// <param name="Source">The <see cref="IProcessTextSource.Id"/> that declared the edge.</param>
/// <param name="Process">Lang key of the verb phrase, formatted with the input's and the output's names. Empty for an edge that only <see cref="ProcessText.Lines"/> reads: the handbook lists and the wiki export skip it.</param>
/// <param name="Station">Lang key of the station or machine the process is worked at, or null when the phrase names it.</param>
/// <param name="Hand">Whether the edge is the hand route that does a machine's job.</param>
/// <param name="Details">Qualifiers appended after the process and station, in order.</param>
/// <param name="Into">Lang key of the whole <c>Used for</c> text, formatted with the output's name, for a process that is not "into" something; null reads the generic form. An edge that sets it prints on the input's side only.</param>
/// <param name="Action">Full lang key of the whole action as a tooltip line says it ("Cut at the shear"), formatted with <paramref name="ActionArgs"/>; null for an edge with no tooltip line.</param>
/// <param name="ActionArgs">Arguments of <paramref name="Action"/>; null for none.</param>
/// <param name="Takes">Whether a stack of <paramref name="Input"/> can take the action; null for always.</param>
/// <param name="HandbookOnly">True for an edge the tooltip lines skip and the handbook list keeps.</param>
/// <param name="FullName">True for an edge whose output prints by its whole name; false drops the words at either end that the input's name shares.</param>
public sealed record ProcessEdge(
  string Input,
  int InputCount,
  string Output,
  int OutputCount,
  string Source,
  string Process,
  string? Station,
  bool Hand,
  ProcessDetail[] Details,
  string? Into = null,
  string? Action = null,
  object[]? ActionArgs = null,
  System.Func<ItemStack, bool>? Takes = null,
  bool HandbookOnly = false,
  bool FullName = false
);
