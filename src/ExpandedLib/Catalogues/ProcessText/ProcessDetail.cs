namespace ExpandedLib.Catalogues;

/// <summary>One qualifier of a <see cref="ProcessEdge"/>, a lang key with its arguments.</summary>
/// <param name="Key">Full lang key. Its text carries its own leading separator, so details join with none.</param>
/// <param name="Args">Format arguments. An argument written <c>item:&lt;code&gt;</c> is replaced by that collectible's name.</param>
public sealed record ProcessDetail(string Key, params string[] Args);
