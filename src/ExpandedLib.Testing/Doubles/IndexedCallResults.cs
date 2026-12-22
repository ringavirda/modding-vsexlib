using System.Collections.Concurrent;
using System.Reflection;
using NSubstitute.Core;

namespace ExpandedLib.Testing;

/// <summary>The configured results of a substitute, kept by method, so a call is matched only against
/// the results of its own method. The newest result that fits a call answers it, as in NSubstitute's
/// own.</summary>
/// <remarks>Thread-safe.</remarks>
/// <param name="callInfo">Makes the info a result's function reads the call's arguments from.</param>
internal sealed class IndexedCallResults(ICallInfoFactory callInfo)
  : ICallResults {
  private sealed record Entry(
    ICallSpecification Spec,
    IReturn Result,
    Entry? Older
  );

  private readonly ConcurrentDictionary<object, Entry> _newest = new();

  public void SetResult(ICallSpecification callSpecification, IReturn result) {
    MethodInfo method = callSpecification.GetMethodInfo();
    // A call without arguments fits every specification of its method, so an older one never answers.
    bool only = !method.IsGenericMethod && method.GetParameters().Length == 0;
    _newest.AddOrUpdate(
      CallsByMethod.KeyOf(method),
      _ => new Entry(callSpecification, result, null),
      (_, older) => new Entry(callSpecification, result, only ? null : older)
    );
  }

  public bool TryGetResult(ICall call, out object? result) {
    result = null;
    if (
      call.GetReturnType() == typeof(void)
      || !_newest.TryGetValue(
        CallsByMethod.KeyOf(call.GetMethodInfo()),
        out Entry? entry
      )
    )
      return false;
    for (; entry != null; entry = entry.Older)
      if (entry.Spec.IsSatisfiedBy(call)) {
        result = entry.Result is ReturnValue value
          ? value.GetReturnValue()
          : entry.Result.ReturnFor(callInfo.Create(call));
        return true;
      }
    return false;
  }

  public void Clear() => _newest.Clear();
}
