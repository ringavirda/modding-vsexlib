using System;
using System.Collections.Concurrent;
using System.Threading;
using NSubstitute.Core;

namespace ExpandedLib.Testing;

/// <summary>The values NSubstitute made up for a substitute's unconfigured calls, kept by method and
/// arguments, so finding one takes as long after many calls as after the first.</summary>
/// <remarks>Thread-safe. A call answers the newest value made for equal arguments or by a specification
/// with argument matchers it fits; an argument changed since its value was made no longer finds it, and
/// the call gets a new value.</remarks>
internal sealed class MadeUpResults : ICallResults {
  private sealed record Entry(
    ICallSpecification Spec,
    ReturnValue Value,
    int Order,
    Entry? Older
  );

  // The call TryGetResult last found nothing for: NSubstitute hands SetResult its specification, which does
  // not show the arguments.
  [ThreadStatic]
  private static ICall? _missed;

  private readonly ConcurrentDictionary<
    (object Method, int Arguments),
    Entry
  > _made = new();

  // The values whose specification is not of one call's arguments, matched against each call of its method.
  private readonly ConcurrentDictionary<object, Entry> _matched = new();

  private int _order;

  private static (object Method, int Arguments) KeyOf(ICall call) {
    var hash = new HashCode();
    foreach (object? argument in call.GetOriginalArguments())
      hash.Add(argument);
    return (CallsByMethod.KeyOf(call.GetMethodInfo()), hash.ToHashCode());
  }

  /// <summary>Keeps <paramref name="result"/> for the calls <paramref name="callSpecification"/> fits:
  /// by arguments when it is of the call this thread last found nothing for and that call named no argument
  /// matchers.</summary>
  /// <param name="callSpecification">The specification NSubstitute made of the call.</param>
  /// <param name="result">A <see cref="ReturnValue"/>.</param>
  /// <exception cref="InvalidCastException"><paramref name="result"/> is not a plain value.</exception>
  public void SetResult(ICallSpecification callSpecification, IReturn result) {
    var value = (ReturnValue)result;
    int order = Interlocked.Increment(ref _order);
    ICall? call = _missed;
    _missed = null;
    if (
      call != null
      && call.GetArgumentSpecifications().Count == 0
      && callSpecification.IsSatisfiedBy(call)
    )
      _made.AddOrUpdate(
        KeyOf(call),
        _ => new Entry(callSpecification, value, order, null),
        (_, older) => new Entry(callSpecification, value, order, older)
      );
    else
      _matched.AddOrUpdate(
        CallsByMethod.KeyOf(callSpecification.GetMethodInfo()),
        _ => new Entry(callSpecification, value, order, null),
        (_, older) => new Entry(callSpecification, value, order, older)
      );
  }

  public bool TryGetResult(ICall call, out object? result) {
    result = null;
    if (call.GetReturnType() == typeof(void))
      return false;
    _made.TryGetValue(KeyOf(call), out Entry? made);
    _matched.TryGetValue(
      CallsByMethod.KeyOf(call.GetMethodInfo()),
      out Entry? matched
    );
    Entry? exact = Fitting(made, call);
    Entry? fitted = Fitting(matched, call);
    Entry? newest =
      exact == null || fitted?.Order > exact.Order ? fitted : exact;
    if (newest == null) {
      _missed = call;
      return false;
    }
    result = newest.Value.GetReturnValue();
    return true;
  }

  private static Entry? Fitting(Entry? entry, ICall call) {
    while (entry != null && !entry.Spec.IsSatisfiedBy(call))
      entry = entry.Older;
    return entry;
  }

  public void Clear() {
    _made.Clear();
    _matched.Clear();
  }
}
