using System;
using System.Collections.Concurrent;
using NSubstitute.Core;

namespace ExpandedLib.Testing;

/// <summary>The actions a substitute runs when called, kept by method, so a call is matched only
/// against the actions of its own method. Those that fit run in the order they were added, as in
/// NSubstitute's own.</summary>
/// <remarks>Thread-safe.</remarks>
/// <param name="callInfo">Makes the info an action reads the call's arguments from.</param>
internal sealed class IndexedCallActions(ICallInfoFactory callInfo)
  : ICallActions {
  private sealed record Entry(ICallSpecification Spec, Action<CallInfo> Action);

  private readonly ConcurrentDictionary<object, Entry[]> _byMethod = new();

  public void Add(
    ICallSpecification callSpecification,
    Action<CallInfo> action
  ) {
    var added = new Entry(callSpecification, action);
    _byMethod.AddOrUpdate(
      CallsByMethod.KeyOf(callSpecification.GetMethodInfo()),
      _ => [added],
      (_, earlier) => [.. earlier, added]
    );
  }

  public void Add(ICallSpecification callSpec) => Add(callSpec, _ => { });

  public void MoveActionsForSpecToNewSpec(
    ICallSpecification oldCallSpecification,
    ICallSpecification newCallSpecification
  ) {
    object key = CallsByMethod.KeyOf(oldCallSpecification.GetMethodInfo());
    if (_byMethod.TryGetValue(key, out Entry[]? entries))
      _byMethod[key] = Array.ConvertAll(
        entries,
        e =>
          e.Spec == oldCallSpecification
            ? e with
            {
              Spec = newCallSpecification,
            }
            : e
      );
  }

  public void InvokeMatchingActions(ICall call) {
    if (
      !_byMethod.TryGetValue(
        CallsByMethod.KeyOf(call.GetMethodInfo()),
        out Entry[]? entries
      )
    )
      return;
    CallInfo? info = null;
    foreach (Entry entry in entries)
      if (entry.Spec.IsSatisfiedBy(call)) {
        info ??= callInfo.Create(call);
        entry.Action(info);
        entry.Spec.InvokePerArgumentActions(info);
      }
  }

  public void Clear() => _byMethod.Clear();
}
