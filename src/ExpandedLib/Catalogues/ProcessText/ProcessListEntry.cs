namespace ExpandedLib.Catalogues;

/// <summary>One route of a collectible's handbook list: the line that names it and the lines that qualify it.</summary>
/// <param name="Head">The translated route, as the tooltip's summary line words one route without its details.</param>
/// <param name="Details">Each detail of the route as its own translated line, its leading separator removed.</param>
/// <param name="Codes">Full codes of the collectibles the head names besides the one the list is of; shown as icons.</param>
public sealed record ProcessListEntry(
  string Head,
  string[] Details,
  string[] Codes
);
