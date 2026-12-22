using System;
using System.Linq;
using ExpandedLib.Testing;
using NSubstitute;
using NSubstitute.ClearExtensions;
using NSubstitute.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A <see cref="TestWorld"/>'s substitutes keep a bounded record of the calls they
/// received, still read by <c>Received</c> and still configurable on the last call.</summary>
public class TestWorldCallRecordTests {
  private static readonly BlockPos Cell = new(1, 2, 3);

  // Fails under "Made without BoundedCallCollection.Install": the accessor then keeps every read.
  [Fact]
  public void A_long_run_of_reads_keeps_a_bounded_record() {
    using var world = new TestWorld();

    for (int i = 0; i < 3 * BoundedCallCollection.Kept; i++)
      world.Accessor.GetBlock(Cell);

    int kept = world.Accessor.ReceivedCalls().Count();
    Assert.InRange(
      kept,
      BoundedCallCollection.Kept,
      2 * BoundedCallCollection.Kept
    );
  }

  // Fails under "Add drops every call when full": the reads before the newest command then go too.
  [Fact]
  public void The_newest_calls_after_a_long_run_are_received() {
    using var world = new TestWorld();
    for (int i = 0; i < 2 * BoundedCallCollection.Kept; i++)
      world.Accessor.GetBlock(Cell);

    world.Accessor.MarkBlockDirty(Cell);

    world.Accessor.Received(1).MarkBlockDirty(Cell);
    world.Accessor.Received().GetBlock(Cell);
  }

  // Fails under "Install leaves the call-spec record unchanged": configuring a return on the last
  // call then deletes it from a record that never held it and throws.
  [Fact]
  public void A_return_configured_on_the_last_call_is_answered() {
    using var world = new TestWorld();

    world.Accessor.GetLightLevel(Cell, EnumLightLevelType.MaxLight).Returns(7);

    Assert.Equal(
      7,
      world.Accessor.GetLightLevel(Cell, EnumLightLevelType.MaxLight)
    );
    Assert.Single(world.Accessor.ReceivedCalls());
  }

  // Fails under "ForgetMadeUpValues keeps the auto values": the unconfigured call then answers the array
  // it made before, and every later unconfigured call searches past it.
  [Fact]
  public void Forgetting_made_up_values_answers_an_unconfigured_call_afresh() {
    using var world = new TestWorld();
    Cuboidf[] boxes = [new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f)];
    Entity[] first = world.World.GetIntersectingEntities(Cell, boxes, null);
    Assert.Same(first, world.World.GetIntersectingEntities(Cell, boxes, null));

    world.ForgetMadeUpValues();

    Assert.NotSame(
      first,
      world.World.GetIntersectingEntities(Cell, boxes, null)
    );
  }

  // Fails when KeepCalls sets no limit, or sets the event API's too: its first registration is then dropped.
  [Fact]
  public void Keeping_fewer_calls_bounds_what_ticks_read_through_only() {
    using var world = new TestWorld();
    world.KeepCalls(10);

    for (int i = 0; i < 100; i++) {
      world.Accessor.GetBlock(Cell);
      _ = world.World.BlockAccessor;
      world.Api.Event.UnregisterCallback(i);
    }

    Assert.InRange(world.Accessor.ReceivedCalls().Count(), 10, 20);
    Assert.InRange(world.World.ReceivedCalls().Count(), 10, 20);
    world.Api.Event.Received(1).UnregisterCallback(0);
  }

  // Fails when only the newest result of a method is tried, or the oldest answers first.
  [Fact]
  public void The_newest_result_that_fits_answers_and_the_world_the_rest() {
    using var world = new TestWorld();
    var first = new Block();
    var second = new Block();
    world.Accessor.GetBlock(Cell).Returns(first);
    world.Accessor.GetBlock(Cell).Returns(second);
    world.Calendar.TotalHours.Returns(5);
    world.Calendar.TotalHours.Returns(6);

    Assert.Same(second, world.Accessor.GetBlock(Cell));
    Assert.Same(world.Air, world.Accessor.GetBlock(Cell.UpCopy()));
    Assert.Equal(6, world.Calendar.TotalHours);

    world.Accessor.ClearSubstitute(ClearOptions.ReturnValues);
    Assert.NotSame(second, world.Accessor.GetBlock(Cell));
  }

  // Fails when a generic method's results are looked up under another key than they were kept.
  [Fact]
  public void A_generic_read_configured_for_one_type_answers_that_type() {
    using var world = new TestWorld();
    BlockEntity given = Substitute.For<BlockEntity>();
    world.Accessor.GetBlockEntity<BlockEntity>(Cell).Returns(given);

    Assert.Same(given, world.Accessor.GetBlockEntity<BlockEntity>(Cell));
    Assert.Null(world.Accessor.GetBlockEntity<BlockEntity>(Cell.UpCopy()));
  }

  // Fails when actions run newest first, an argument's own action does not run, or an action whose call is
  // widened to any arguments stays with the old ones.
  [Fact]
  public void Actions_run_in_order_and_follow_a_widened_call() {
    using var world = new TestWorld();
    var ran = new System.Collections.Generic.List<string>();
    world
      .Accessor.When(a => a.RemoveBlockLight(null, Cell))
      .Do(_ => ran.Add("first"));
    world
      .Accessor.When(a => a.RemoveBlockLight(null, Cell))
      .Do(_ => ran.Add("second"));
    world
      .Accessor.GetBlock(Arg.Do<BlockPos>(_ => ran.Add("read")), 7)
      .ReturnsForAnyArgs(world.Air);

    world.Accessor.RemoveBlockLight(null, Cell);
    world.Accessor.GetBlock(Cell, 1);

    Assert.Equal(["first", "second", "read"], ran);
    world.Accessor.ClearSubstitute(ClearOptions.CallActions);
    world.Accessor.RemoveBlockLight(null, Cell);
    Assert.Equal(3, ran.Count);
  }

  // Fails when a missing holder passes unnamed: the replacement would then be lost.
  [Fact]
  public void A_holder_without_what_is_replaced_is_named() {
    var error = Assert.Throws<InvalidOperationException>(() =>
      CallsByMethod.Replace(new object(), "old", "made")
    );

    Assert.Contains("System.Object", error.Message);
  }

  // Fails under "Delete without its found guard": removing a dropped call then throws.
  [Fact]
  public void Deleting_a_dropped_call_does_nothing() {
    var record = new BoundedCallCollection();
    ICall kept = Substitute.For<ICall>();
    record.Add(kept);

    record.Delete(Substitute.For<ICall>());

    Assert.Same(kept, Assert.Single(record.AllCalls()));
  }

  // Fails when a missing field passes unnamed: Install would then null-deref instead.
  [Fact]
  public void A_holder_without_the_field_is_named() {
    var error = Assert.Throws<InvalidOperationException>(() =>
      BoundedCallCollection.FieldOf<ICallCollection>(new object())
    );

    Assert.Contains("System.Object", error.Message);
  }
}
