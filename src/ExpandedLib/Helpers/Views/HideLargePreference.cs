using System.Collections.Generic;
using System.ComponentModel;
using ExpandedLib.Registries;

namespace ExpandedLib.Helpers;

/// <summary>Whether collectibles longer than a long item are hidden in the hand, applied to
/// <see cref="ItemViewsPass"/>, which fills the held views again at once.</summary>
[PreferenceRegister]
[EditorBrowsable(EditorBrowsableState.Never)]
internal sealed class HideLargePreference : IExPreference {
  public string Key => "hidelarge";

  public IReadOnlyList<string> Options { get; } = ["off", "on"];

  public string Default => "off";

  public void Apply(string value) => ItemViewsPass.SetHideLarge(value == "on");
}
