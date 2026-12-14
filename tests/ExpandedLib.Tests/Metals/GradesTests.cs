using System.Linq;
using ExpandedLib.Industry.Metals;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The grade of a stack: the attribute, its clamp to the ladder, the lowest of several and the carry from one stack to another.</summary>
[Collection("Grades")] // the ladders are process-wide statics; serialize the classes that load them
public sealed class GradesTests : System.IDisposable {
  private readonly GradeFixture _f = new();

  public void Dispose() => _f.Dispose();

  // Fails when Set(stack, 1) writes the attribute as 1: plain stacks then differ from vanilla's.
  [Fact]
  public void Grade_one_writes_no_attribute() {
    ItemStack stack = GradeFixture.Stack(_f.Ingot);

    Grades.Set(stack, 3);
    Assert.Equal(3, stack.Attributes.GetInt(Grades.Attribute));
    Grades.Set(stack, 1);

    Assert.False(stack.Attributes.HasAttribute(Grades.Attribute));
    Assert.Equal(1, Grades.Of(stack));
  }

  // Fails when Set does not clamp to the ladder's top.
  [Fact]
  public void Set_clamps_to_the_ladder() {
    ItemStack stack = GradeFixture.Stack(_f.Ingot);

    Grades.Set(stack, 9);

    Assert.Equal(3, stack.Attributes.GetInt(Grades.Attribute));
  }

  // Fails when Set writes to a stack that is not a member.
  [Fact]
  public void Set_leaves_a_non_member_alone() {
    ItemStack stack = GradeFixture.Stack(_f.Stick);

    Grades.Set(stack, 3);

    Assert.False(stack.Attributes.HasAttribute(Grades.Attribute));
  }

  // Fails when Of reads the attribute of a non-member.
  [Fact]
  public void A_non_member_reads_as_one() {
    ItemStack stack = GradeFixture.Stack(_f.Stick);
    stack.Attributes.SetInt(Grades.Attribute, 3);

    Assert.Equal(1, Grades.Of(stack));
    Assert.Equal(1, Grades.Of(null));
  }

  // Fails when Raise has no cap at the ladder's top.
  [Fact]
  public void Raise_caps_at_the_top() {
    ItemStack top = GradeFixture.Stack(_f.Ingot, 3);
    ItemStack plain = GradeFixture.Stack(_f.Ingot);
    ItemStack steel = GradeFixture.Stack(_f.SteelIngot, 2);

    Grades.Raise(top);
    Grades.Raise(plain);
    Grades.Raise(steel);

    Assert.Equal(3, top.Attributes.GetInt(Grades.Attribute));
    Assert.Equal(2, plain.Attributes.GetInt(Grades.Attribute));
    Assert.Equal(2, steel.Attributes.GetInt(Grades.Attribute));
  }

  // Fails when Set writes to a stack that is not a member, so Raise grades a stick.
  [Fact]
  public void Raise_leaves_a_non_member_alone() {
    ItemStack stick = GradeFixture.Stack(_f.Stick);

    Grades.Raise(stick);

    Assert.False(stick.Attributes.HasAttribute(Grades.Attribute));
  }

  // Fails when Lowest skips members that carry no grade, so a No. 3 beside a plain piece reads 3.
  [Fact]
  public void Lowest_counts_a_plain_member_as_one() {
    var stacks = new[]
    {
      GradeFixture.Stack(_f.Ingot, 3),
      GradeFixture.Stack(_f.Ingot),
    };

    Assert.Equal(1, Grades.Lowest(stacks));
  }

  // Fails when Lowest counts a non-member as a plain 1, so a No. 3 beside a stick reads 1.
  [Fact]
  public void Lowest_ignores_non_members() {
    var stacks = new ItemStack?[]
    {
      GradeFixture.Stack(_f.Ingot, 3),
      GradeFixture.Stack(_f.Stick),
      null,
    };

    Assert.Equal(3, Grades.Lowest(stacks));
    Assert.Equal(1, Grades.Lowest([GradeFixture.Stack(_f.Stick)]));
    Assert.Equal(1, Grades.Lowest([]));
  }

  // Fails when Carry copies the grade of a member onto a stack that is not one.
  [Fact]
  public void Carry_to_a_non_member_removes() {
    ItemStack to = GradeFixture.Stack(_f.Stick);
    to.Attributes.SetInt(Grades.Attribute, 2);

    Grades.Carry(GradeFixture.Stack(_f.Ingot, 3), to);

    Assert.False(to.Attributes.HasAttribute(Grades.Attribute));
  }

  // Fails when Carry from a non-member does not clear the target: the guard on the source alone rejects a stick onto a stick.
  [Fact]
  public void Carry_from_a_non_member_removes() {
    ItemStack to = GradeFixture.Stack(_f.Stick);
    to.Attributes.SetInt(Grades.Attribute, 2);

    Grades.Carry(GradeFixture.Stack(_f.Stick), to);

    Assert.False(to.Attributes.HasAttribute(Grades.Attribute));
  }

  // Fails when Carry crosses ladders: an iron grade lands on a steel stack.
  [Fact]
  public void Carry_across_ladders_removes() {
    ItemStack to = GradeFixture.Stack(_f.SteelIngot, 2);

    Grades.Carry(GradeFixture.Stack(_f.Ingot, 3), to);

    Assert.False(to.Attributes.HasAttribute(Grades.Attribute));
  }

  // Fails when Carry does not set the grade of the source.
  [Fact]
  public void Carry_within_a_ladder_sets_the_grade() {
    ItemStack to = GradeFixture.Stack(_f.Head);

    Grades.Carry(GradeFixture.Stack(_f.Ingot, 2), to);

    Assert.Equal(2, Grades.Of(to));
  }
}
