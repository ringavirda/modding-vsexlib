using System;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace ExpandedLib.Industry.Metals;

/// <summary>The grade rules of the anvil: what a put leaves on the work item and what the finished recipe's
/// output takes from it. <see cref="AnvilGradePatches"/> calls them from vanilla's methods.</summary>
internal static class AnvilGrades {
  /// <summary>Sets the grade of <paramref name="anvil"/>'s work item after a successful put: the grade of
  /// the piece laid when the anvil was empty, the lower of its own and the piece's when a piece was added.
  /// A piece that is not a ladder member counts as grade 1.</summary>
  /// <param name="anvil">The anvil the put ran on.</param>
  /// <param name="laid">The grade of the piece taken from the hand, read before the put.</param>
  /// <param name="hadWork">Whether the anvil held a work item before the put.</param>
  public static void Put(BlockEntityAnvil anvil, int laid, bool hadWork) {
    ItemStack? work = anvil.WorkItemStack;
    if (work == null)
      return;
    Grades.Set(work, hadWork ? Math.Min(Grades.Of(work), laid) : laid);
  }

  /// <summary>Gives the output of a finished smithing recipe the grade of the anvil's work item, or none
  /// when the output is not a member of the work item's ladder. Runs before vanilla clears the work
  /// item.</summary>
  /// <param name="anvil">The anvil that finished.</param>
  /// <param name="output">The recipe's output stack, about to be handed out.</param>
  public static void Finish(BlockEntityAnvil anvil, ItemStack output) =>
    Grades.Carry(anvil.WorkItemStack, output);
}
