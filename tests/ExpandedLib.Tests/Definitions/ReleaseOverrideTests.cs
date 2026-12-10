using System;
using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The shipped release of a domain: the override outranks the environment, which outranks
/// the declaration; a domain with no declaration ships everything; a release the order does not
/// name is logged once and ships.</summary>
[Collection("ExDefinitions")]
public class ReleaseOverrideTests : IDisposable {
  private const string Domain = "relovr";
  private readonly ReleaseScope _scope = new();

  public ReleaseOverrideTests() {
    ExReleases.Declare(Domain, "alpha", ["alpha", "beta", "later"]);
    ExDefinitions.RegisterBlock(ExBlockDef.Create(Domain, "b").Release("beta"));
    ExDefinitions.RegisterBlock(
      ExBlockDef.Create(Domain, "l").Release("later")
    );
  }

  public void Dispose() => _scope.Dispose();

  private static string[] Shipped() =>
    [.. ExDefinitions.Blocks.Select(d => d.Code).Order()];

  [Fact]
  public void The_declaration_decides_with_no_override_and_no_environment() =>
    Assert.Empty(Shipped());

  [Fact]
  public void The_environment_outranks_the_declaration() {
    ExReleases.Env = "beta";

    Assert.Equal(["b"], Shipped());
  }

  [Fact]
  public void The_environment_all_ships_everything() {
    ExReleases.Env = "all";

    Assert.Equal(["b", "l"], Shipped());
  }

  [Fact]
  public void The_override_outranks_the_environment() {
    ExReleases.Env = "all";
    ExReleases.Override = "alpha";

    Assert.Empty(Shipped());
  }

  [Fact]
  public void The_override_name_ships_up_to_that_release_in_order() {
    ExReleases.Env = "alpha";
    ExReleases.Override = "beta";

    Assert.Equal(["b"], Shipped());
  }

  [Fact]
  public void The_override_star_ships_everything_against_the_environment() {
    ExReleases.Env = "alpha";
    ExReleases.Override = "*";

    Assert.Equal(["b", "l"], Shipped());
  }

  [Fact]
  public void A_domain_with_no_declaration_ships_everything() {
    ExDefinitions.RegisterBlock(
      ExBlockDef.Create("relundeclared", "x").Release("later")
    );
    ExReleases.Override = "alpha";

    Assert.Contains(ExDefinitions.Blocks, d => d.Domain == "relundeclared");
    Assert.Empty(
      ExDefinitions.Withheld.Where(d => d.Location.Domain == "relundeclared")
    );
  }

  [Fact]
  public void A_release_the_order_does_not_name_is_logged_once_and_ships() {
    var logger = new RecordingLogger();
    ExDefinitions.Logger = logger;
    ExDefinitions.RegisterBlock(
      ExBlockDef.Create(Domain, "u").Release("unlisted")
    );

    Assert.Contains(ExDefinitions.Blocks, d => d.Code == "u");
    ExDefinitions.RegisterBlock(
      ExBlockDef.Create(Domain, "u").Release("unlisted")
    );
    Assert.Contains(ExDefinitions.Blocks, d => d.Code == "u");

    logger.Expect(EnumLogType.Error, "unlisted");
    Assert.Equal(
      "[exlib] relovr:u names release 'unlisted' that relovr does not order",
      Assert.Single(logger.Errors)
    );
  }
}
