using System.Linq;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="NameForm"/> over planted names and lang files.</summary>
public class NameFormTests {
  // Fails when the case row is dropped.
  [Fact]
  [PlantedDefect(typeof(NameForm), nameof(NameForm.Rows))]
  public void Title_case_is_a_finding() {
    Assert.Equal(["not sentence case"], NameForm.Rows("Lathe Saddle casting"));
    Assert.Equal(["not sentence case"], NameForm.Rows("lathe saddle casting"));
    Assert.Empty(NameForm.Rows("Lathe saddle casting"));
  }

  // Fails when the dash row is dropped.
  [Fact]
  [PlantedDefect(typeof(NameForm), nameof(NameForm.Rows))]
  public void Dash_metal_is_a_finding() =>
    Assert.Contains("dash metal", NameForm.Rows("Shaft - iron"));

  // Fails when the exemption for a size, a plate size or a bundle is dropped, or a bare digit passes.
  [Theory]
  [InlineData("Size 1 pulley", false)]
  [InlineData("Cast plate 4 x 8", false)]
  [InlineData("Rivets (4)", false)]
  [InlineData("Pulley 3", true)]
  [PlantedDefect(typeof(NameForm), nameof(NameForm.Rows))]
  public void Size_digit_is_clean(string name, bool named) =>
    Assert.Equal(named, NameForm.Rows(name).Contains("digit"));

  // Fails when the proper-noun list is ignored.
  [Fact]
  [PlantedDefect(typeof(NameForm), nameof(NameForm.Rows))]
  public void Proper_noun_keeps_its_capital() {
    Assert.Empty(NameForm.Rows("Cast iron Watt engine", ["Watt"]));
    Assert.Equal(["not sentence case"], NameForm.Rows("Cast iron Watt engine"));
  }

  // Fails when the material row is dropped, or a bracketed family or a leading material is judged.
  [Theory]
  [InlineData("Wrought iron machine cutter", false)]
  [InlineData("Anvil face (Wrought iron)", false)]
  [InlineData("Shear steel", false)]
  [InlineData("Machine cutter in wrought iron", true)]
  [InlineData("Bored cast iron pulley", true)]
  [PlantedDefect(typeof(NameForm), nameof(NameForm.Rows))]
  public void Material_is_first_or_bracketed(string name, bool named) =>
    Assert.Equal(named, NameForm.Rows(name).Contains("material not first"));

  // Fails when the kind-word row is dropped, or a kind word that closes a name is read as bare.
  [Theory]
  [InlineData("Pattern", true)]
  [InlineData("Core box", true)]
  [InlineData("Lathe saddle pattern", false)]
  [PlantedDefect(typeof(NameForm), nameof(NameForm.Rows))]
  public void A_bare_kind_word_is_a_finding(string name, bool named) =>
    Assert.Equal(named, NameForm.Rows(name).Contains("bare kind word"));

  // Fails when Check reads keys other than item and block names.
  [Fact]
  [PlantedDefect(typeof(NameForm), nameof(NameForm.Check))]
  public void Check_reads_item_and_block_names() {
    using var files = new PlantedFiles();
    files.Write(
      "lang/en.json",
      """
      {
        "item-a": "Lathe Saddle",
        "game:block-b": "Fine name",
        "itemdesc-c": "Lathe Saddle"
      }
      """
    );

    Assert.Equal(
      ["en: item-a: not sentence case"],
      NameForm.Check(files.Path("lang")).ToArray()
    );
  }
}
