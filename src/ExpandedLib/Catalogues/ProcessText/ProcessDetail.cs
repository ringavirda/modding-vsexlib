namespace ExpandedLib.Catalogues;

/// <summary>One qualifier of a <see cref="ProcessEdge"/>, a lang key with its arguments.</summary>
/// <param name="Key">Full lang key. Its text carries its own leading separator, so details join with none.</param>
/// <param name="Args">Format arguments. An argument written <c>item:&lt;code&gt;</c> is replaced by that
/// collectible's name; <c>item:&lt;code&gt;|&lt;code&gt;</c> by the names of several, any one of which will do.</param>
public sealed record ProcessDetail(string Key, params string[] Args);
