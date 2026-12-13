using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace ExpandedLib.Industry.Metals;

/// <summary>
/// The grade of an item stack, held as the int stack attribute <c>grade</c>. Grade 1 is the attribute's
/// absence, so a plain stack stacks with vanilla's. Only members of a ladder in
/// <see cref="GradeLadders.Shared"/> have a grade; the others read as 1 and take none.
/// </summary>
public static class Grades {
  /// <summary>The stack attribute that holds a grade of 2 or above.</summary>
  public const string Attribute = "grade";

  /// <summary>The grade of <paramref name="stack"/>: its attribute clamped to its ladder, 1 when it has
  /// none, is not a member of a ladder or is null.</summary>
  public static int Of(ItemStack? stack) => StepOf(stack)?.Grade ?? 1;

  /// <summary>The ladder rung <paramref name="stack"/> stands on, or null when it is null or not a member.</summary>
  public static GradeStep? StepOf(ItemStack? stack) {
    GradeLadder? ladder = GradeLadders.Shared.For(stack?.Collectible);
    if (ladder == null)
      return null;
    return ladder.Step(stack!.Attributes.GetInt(Attribute, 1));
  }

  /// <summary>Sets the grade of <paramref name="stack"/>, clamped to its ladder; 1 removes the attribute.
  /// A stack that is not a member is left as it is.</summary>
  public static void Set(ItemStack stack, int grade) {
    GradeLadder? ladder = GradeLadders.Shared.For(stack.Collectible);
    if (ladder == null)
      return;
    int clamped = Math.Clamp(grade, 1, ladder.Top);
    if (clamped == 1)
      stack.Attributes.RemoveAttribute(Attribute);
    else
      stack.Attributes.SetInt(Attribute, clamped);
  }

  /// <summary>The lowest grade among the members of <paramref name="stacks"/>, a member with no grade
  /// counting as 1. Null stacks and non-members are not counted.</summary>
  /// <returns>1 when no stack is a member.</returns>
  public static int Lowest(IEnumerable<ItemStack?> stacks) {
    int lowest = int.MaxValue;
    foreach (ItemStack? stack in stacks)
      if (StepOf(stack) is { } step)
        lowest = Math.Min(lowest, step.Grade);
    return lowest == int.MaxValue ? 1 : lowest;
  }

  /// <summary>Gives <paramref name="to"/> the grade of <paramref name="from"/> when both belong to the
  /// same ladder; otherwise removes <paramref name="to"/>'s grade.</summary>
  public static void Carry(ItemStack? from, ItemStack to) {
    GradeLadder? ladder = GradeLadders.Shared.For(from?.Collectible);
    if (ladder != null && ladder == GradeLadders.Shared.For(to.Collectible))
      Set(to, Of(from));
    else
      to.Attributes.RemoveAttribute(Attribute);
  }

  /// <summary>Raises the grade of <paramref name="stack"/> by one, capped at its ladder's top. A stack
  /// that is not a member is left as it is.</summary>
  public static void Raise(ItemStack stack) => Set(stack, Of(stack) + 1);
}
