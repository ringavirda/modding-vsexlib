namespace ExpandedLib.Catalogues;

/// <summary>
/// One way a collectible is made from another: the unit the process text generator prints
/// <c>Made from</c> and <c>Used for</c> from.
/// </summary>
/// <param name="Input">Full code of what is consumed.</param>
/// <param name="InputCount">How many of <paramref name="Input"/> the process takes. At least one.</param>
/// <param name="Output">Full code of what is made.</param>
/// <param name="OutputCount">How many of <paramref name="Output"/> it yields. At least one.</param>
/// <param name="Source">The <see cref="IProcessTextSource.Id"/> that declared the edge.</param>
/// <param name="Process">Lang key of the verb phrase, formatted with the input's and the output's names.</param>
/// <param name="Station">Lang key of the station or machine the process is worked at, or null when the phrase names it.</param>
/// <param name="Hand">Whether the edge is the hand route that does a machine's job.</param>
/// <param name="Details">Qualifiers appended after the process and station, in order.</param>
/// <param name="Into">Lang key of the whole <c>Used for</c> text, formatted with the output's name, for a process that is not "into" something; null reads the generic form. An edge that sets it prints on the input's side only.</param>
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
  string? Into = null
);
