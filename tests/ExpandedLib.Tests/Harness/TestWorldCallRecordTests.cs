using System;
using System.Linq;
using System.Reflection;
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

  // Fails when made-up values are kept by method only, or in one list as NSubstitute keeps them: the entity
  // query's value of every earlier cell is then compared with each later one.
  [Fact]
  public void Asking_to_place_at_many_cells_compares_no_more_for_the_last_than_the_first() {
    using var world = new TestWorld();
    IPlayer player = world.Player("placer").Player;
    Block block = TestBlocks.Configure(new Block(), "test:placed", 905);
    block.CollisionBoxes = [new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f)];
    long Ask(int from, int count) {
      long before = CountsComparisons.Made;
      for (int x = from; x < from + count; x++) {
        string refusal = "";
        var at = new CountsComparisons(x);
        Assert.True(
          block.CanPlaceBlock(
            world.World,
            player,
            new BlockSelection { Position = at, Face = BlockFacing.UP },
            ref refusal
          ),
          refusal
        );
        Assert.True(
          world.World.Claims.TryAccess(
            player,
            at,
            EnumBlockAccessFlags.BuildOrBreak
          )
        );
      }
      return CountsComparisons.Made - before;
    }

    long first = Ask(0, 1000);
    Ask(1000, 3000);

    Assert.InRange(Ask(4000, 1000), 0, first + 1000);
    Entity[] made = world.World.GetIntersectingEntities(
      Cell,
      block.CollisionBoxes,
      null
    );
    Assert.Same(
      made,
      world.World.GetIntersectingEntities(
        Cell.Copy(),
        block.CollisionBoxes,
        null
      )
    );
  }

  public interface IShelf {
    IShelf Row(string name);
    int Count { get; }
  }

  private static IShelf Shelf(bool byMethod) {
    IShelf shelf = Substitute.For<IShelf>();
    if (byMethod)
      CallsByMethod.Install(shelf);
    return shelf;
  }

  // Each of the five holds on NSubstitute's own lists too.
  // Fails when a matcher's value is kept under the arguments of the configuring call.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void A_member_of_a_value_named_by_any_is_configured(bool byMethod) {
    IShelf shelf = Shelf(byMethod);

    shelf.Row(Arg.Any<string>()).Count.Returns(3);

    Assert.Equal(3, shelf.Row("a").Count);
  }

  // Fails when a specification that does not fit its own configuring call is refused.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void A_member_of_a_value_named_by_a_predicate_is_configured(
    bool byMethod
  ) {
    IShelf shelf = Shelf(byMethod);

    shelf.Row(Arg.Is<string>(n => n.StartsWith('a'))).Count.Returns(3);

    Assert.Equal(3, shelf.Row("ab").Count);
    Assert.Equal(0, shelf.Row("b").Count);
  }

  // Fails when a value kept by arguments is answered before a newer one made by a matcher.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void A_newer_matcher_answers_a_call_made_before(bool byMethod) {
    IShelf shelf = Shelf(byMethod);
    IShelf before = shelf.Row("ab");

    shelf.Row(Arg.Is<string>(n => n.StartsWith('a'))).Count.Returns(3);

    Assert.NotSame(before, shelf.Row("ab"));
    Assert.Equal(3, shelf.Row("ab").Count);
  }

  // Fails when an older matcher's value is answered before a newer matcher's.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void The_newest_of_two_matchers_answers(bool byMethod) {
    IShelf shelf = Shelf(byMethod);
    shelf.Row(Arg.Is<string>(n => n.StartsWith('a'))).Count.Returns(3);

    shelf.Row(Arg.Is<string>(n => n.EndsWith('b'))).Count.Returns(4);

    Assert.Equal(4, shelf.Row("ab").Count);
    Assert.Equal(3, shelf.Row("ac").Count);
  }

  // Fails when an older matcher's value is answered before a newer one kept by arguments.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void A_newer_value_made_for_a_call_answers_an_older_matcher(
    bool byMethod
  ) {
    IShelf shelf = Shelf(byMethod);
    bool open = true;
    shelf.Row(Arg.Is<string>(_ => open)).Count.Returns(3);
    open = false;
    IShelf made = shelf.Row("ab");

    open = true;

    Assert.Same(made, shelf.Row("ab"));
  }

  // Fails when a value no missed call awaits is dropped.
  [Fact]
  public void A_value_no_call_awaits_answers_what_its_specification_fits() {
    MethodInfo count = typeof(IShelf)
      .GetProperty(nameof(IShelf.Count))!
      .GetMethod!;
    ICall call = Substitute.For<ICall>();
    call.GetReturnType().Returns(typeof(int));
    call.GetMethodInfo().Returns(count);
    call.GetOriginalArguments().Returns([]);
    ICallSpecification spec = Substitute.For<ICallSpecification>();
    spec.GetMethodInfo().Returns(count);
    spec.IsSatisfiedBy(call).Returns(true);
    var made = new MadeUpResults();

    made.SetResult(spec, new ReturnValue(1));

    Assert.True(made.TryGetResult(call, out object? value));
    Assert.Equal(1, value);
  }

  private sealed class CountsComparisons(int x) : BlockPos(x, 64, 0) {
    [ThreadStatic]
    internal static long Made;

    public override bool Equals(object? obj) {
      Made++;
      return base.Equals(obj);
    }

    public override int GetHashCode() => base.GetHashCode();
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
