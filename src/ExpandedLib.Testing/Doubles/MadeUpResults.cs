using System;
using System.Collections.Concurrent;
using NSubstitute.Core;

namespace ExpandedLib.Testing;

/// <summary>The values NSubstitute made up for a substitute's unconfigured calls, kept by method and
/// arguments, so finding one takes as long after many calls as after the first.</summary>
/// <remarks>Thread-safe. A call answers the value made for equal arguments; an argument changed since the
/// value was made no longer finds it, and the call gets a new value.</remarks>
internal sealed class MadeUpResults : ICallResults {
  private sealed record Entry(
    ICallSpecification Spec,
    ReturnValue Value,
    Entry? Older
  );

  // The call TryGetResult last found nothing for: NSubstitute hands SetResult its specification, which does
  // not show the arguments.
  [ThreadStatic]
  private static ICall? _missed;

  private readonly ConcurrentDictionary<(object Method, int Arguments), Entry> _made =
    new();

  private static (object Method, int Arguments) KeyOf(ICall call) {
    var hash = new HashCode();
    foreach (object? argument in call.GetOriginalArguments())
      hash.Add(argument);
    return (CallsByMethod.KeyOf(call.GetMethodInfo()), hash.ToHashCode());
  }

  /// <summary>Keeps <paramref name="result"/> for the call this thread last found nothing for.</summary>
  /// <exception cref="InvalidOperationException"><paramref name="callSpecification"/> is not of that call, or
  /// <paramref name="result"/> is not a plain value.</exception>
  public void SetResult(ICallSpecification callSpecification, IReturn result) {
    if (
      _missed is not { } call
      || !callSpecification.IsSatisfiedBy(call)
      || result is not ReturnValue value
    )
      throw new InvalidOperationException(
        $"no made-up value is awaited for {callSpecification}."
      );
    _missed = null;
    _made.AddOrUpdate(
      KeyOf(call),
      _ => new Entry(callSpecification, value, null),
      (_, older) => new Entry(callSpecification, value, older)
    );
  }

  public bool TryGetResult(ICall call, out object? result) {
    result = null;
    if (call.GetReturnType() == typeof(void))
      return false;
    _made.TryGetValue(KeyOf(call), out Entry? entry);
    for (; entry != null; entry = entry.Older)
      if (entry.Spec.IsSatisfiedBy(call)) {
        result = entry.Value.GetReturnValue();
        return true;
      }
    _missed = call;
    return false;
  }

  public void Clear() => _made.Clear();
}
