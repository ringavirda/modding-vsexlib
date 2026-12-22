using System;
using System.Linq;
using System.Reflection;
using NSubstitute.Core;

namespace ExpandedLib.Testing;

/// <summary>Has a substitute keep its configured results, made-up values and call actions by method,
/// where NSubstitute matches every call against all of them.</summary>
internal static class CallsByMethod {
  /// <summary>What the calls of <paramref name="method"/> are kept under: the method, or for a generic
  /// one its name, since a specification may fit other type arguments than its own.</summary>
  internal static object KeyOf(MethodInfo method) =>
    method.IsGenericMethod ? method.Name : method;

  /// <summary>Gives <paramref name="substitute"/> an <see cref="IndexedCallResults"/> for its results and
  /// one for its made-up values, and <see cref="IndexedCallActions"/>. What was configured before is
  /// dropped.</summary>
  /// <param name="substitute">An NSubstitute substitute.</param>
  /// <exception cref="InvalidOperationException">NSubstitute's internals no longer hold what this
  /// replaces where it looks for it.</exception>
  internal static void Install(object substitute) {
    ICallRouter router = SubstitutionContext.Current.GetCallRouterFor(
      substitute
    );
    var state = (ISubstituteState)
      BoundedCallCollection
        .FieldOf<ISubstituteState>(router)
        .GetValue(router)!;
    IConfigureCall configure = state.ConfigureCall;
    object spec = BoundedCallCollection
      .FieldOf<IGetCallSpec>(configure)
      .GetValue(configure)!;
    var infos = new CallInfoFactory();
    var results = new IndexedCallResults(infos);
    var actions = new IndexedCallActions(infos);
    Replace(state, state.AutoValuesCallResults, new IndexedCallResults(infos));
    Replace(configure, state.CallResults, results);
    Replace(state, state.CallResults, results);
    Replace(configure, state.CallActions, actions);
    Replace(spec, state.CallActions, actions);
    Replace(state, state.CallActions, actions);
  }

  /// <summary>Sets the one field of <paramref name="holder"/> that holds <paramref name="old"/> to
  /// <paramref name="made"/>.</summary>
  /// <exception cref="InvalidOperationException"><paramref name="holder"/> does not hold it in just one
  /// field.</exception>
  internal static void Replace(object holder, object old, object made) {
    FieldInfo[] fields =
    [
      .. holder
        .GetType()
        .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
        .Where(f => ReferenceEquals(f.GetValue(holder), old)),
    ];
    if (fields is not [FieldInfo field])
      throw new InvalidOperationException(
        $"{holder.GetType().FullName} holds its {old.GetType().Name} in {fields.Length} fields, not one."
      );
    field.SetValue(holder, made);
  }
}
