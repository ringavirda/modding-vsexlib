using System;
using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Testing;
using Xunit;

[assembly: ExShips("alpha", Order = new[] { "alpha", "later" })]

namespace ExpandedLib.Tests;

/// <summary>The declarative <see cref="ExShipsAttribute"/> is read for the registering domain, and
/// <see cref="TestWorld.LoadAsShipped"/> hands the override back after a failed load.</summary>
[Collection("ExDefinitions")]
public class ReleaseDeclarationTests : IDisposable {
  private readonly ReleaseScope _scope = new();

  public void Dispose() => _scope.Dispose();

  [Fact]
  public void The_assembly_attribute_declares_the_domain_it_registers_under() {
    ExReleases.DeclareFrom(typeof(ReleaseDeclarationTests).Assembly, "reldecl");
    ExDefinitions.RegisterBlock(
      ExBlockDef.Create("reldecl", "a").Release("alpha")
    );
    ExDefinitions.RegisterBlock(
      ExBlockDef.Create("reldecl", "l").Release("later")
    );

    Assert.Equal(
      ["a"],
      ExDefinitions.Blocks.Where(d => d.Domain == "reldecl").Select(d => d.Code)
    );
  }

  [Fact]
  public void LoadAsShipped_restores_the_override_after_a_throw() {
    ExReleases.Override = "*";

    Assert.ThrowsAny<Exception>(() =>
      new TestWorld().LoadAsShipped(["/nonexistent/mod"], "/nonexistent/game")
    );

    Assert.Equal("*", ExReleases.Override);
  }

  [Fact]
  public void LoadAsShipped_forgets_the_shipped_drops_after_a_throw() {
    ExReleases.Declare("relchk", "alpha", ["alpha", "later"]);
    ExDefinitions.RegisterItem(
      ExItemDef.Create("relchk", "held").Release("later")
    );
    ExDefinitions.BuildRecipeAssets(new ExDefinitionOrigin());
    Assert.True(ExDefinitions.NamesOnlyWithheld("relchk:held"));

    Assert.ThrowsAny<Exception>(() =>
      new TestWorld().LoadAsShipped(["/nonexistent/mod"], "/nonexistent/game")
    );

    Assert.False(ExDefinitions.NamesOnlyWithheld("relchk:held"));
  }
}
