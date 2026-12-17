using System.Collections.Generic;
using System.IO;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Every <c>ingameerror-*</c> and <c>placefailure-*</c> value of exlib's lang files takes
/// the form of a refusal; the rule is <see cref="RefusalText"/>.</summary>
[GuardOf(typeof(RefusalText), nameof(RefusalText.Check))]
public class RefusalTextGuards {
  private static readonly Dictionary<string, string> Allowed = new();

  private static readonly Dictionary<string, string> KnownFindings = new() {
    ["en: ingameerror-construction-onematerial: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:ingameerror-exlib-moltenliquidbreak: not one sentence"] =
      "not one sentence; emptied by F3 casting plant furnaces",
    ["en: game:ingameerror-exlib-moltenliquidbreak: key word"] =
      "key word; emptied by F3 casting plant furnaces",
    ["en: game:ingameerror-exlib-moltenbarliquid: not one sentence"] =
      "not one sentence; emptied by F3 casting plant furnaces",
    ["en: ingameerror-construction-missingtool: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: ingameerror-construction-missingoffhand: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-noorientation: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-noorientation: hyphen chain"] =
      "hyphen chain; emptied by F1 stations",
    ["en: game:placefailure-exlib-mpshaft-jam: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["en: game:placefailure-exlib-mpshaft-jam: hyphen chain"] =
      "hyphen chain; emptied by F5 power line",
    ["en: game:placefailure-exlib-belt-notparallel: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["en: game:placefailure-exlib-belt-plane: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["en: game:placefailure-exlib-belt-reach: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["en: game:placefailure-exlib-belt-overlap: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["en: game:placefailure-exlib-belt-overlap: hyphen chain"] =
      "hyphen chain; emptied by F5 power line",
    ["en: game:placefailure-exlib-belt-blocked: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["en: game:placefailure-exlib-belt-crossbelt: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["en: game:placefailure-exlib-handassembly-needstool: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    [
      "en: game:placefailure-exlib-handassembly-needfasteners: not one sentence"
    ] = "not one sentence; emptied by F1 stations",
    [
      "en: game:placefailure-exlib-handassembly-needcompanion: not one sentence"
    ] = "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-notoffered: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-partmoved: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-partmoved: person word"] =
      "person word; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-outofrange: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-claimed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-unloaded: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-occupied: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-refused: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-fixed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-fixed: key word"] =
      "key word; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-notfixed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    [
      "en: game:placefailure-exlib-handassembly-needstoolmain: not one sentence"
    ] = "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-needstoolmain: person word"] =
      "person word; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-capclosed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-capnoroom: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-capinway: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-capjoined: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-nofit: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    [
      "en: game:placefailure-exlib-handassembly-crossrefused: not one sentence"
    ] = "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-noanchor: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-cellheld: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-keyed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:placefailure-exlib-handassembly-nojoint: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["en: game:ingameerror-exlib-sandstation-toohot: exclamation mark"] =
      "exclamation mark; emptied by F4 castings and patterns",
    ["en: game:ingameerror-exlib-sandstation-badpattern: not one sentence"] =
      "not one sentence; emptied by F4 castings and patterns",
    ["en: game:ingameerror-exlib-sandstation-pressfull: not one sentence"] =
      "not one sentence; emptied by F4 castings and patterns",
    [
      "en: game:ingameerror-exlib-sandstation-pressotherpattern: not one sentence"
    ] = "not one sentence; emptied by F4 castings and patterns",
    ["en: game:ingameerror-exlib-sandstation-wrongstation: not one sentence"] =
      "not one sentence; emptied by F4 castings and patterns",
    ["en: game:ingameerror-exlib-sandstation-bedded: not one sentence"] =
      "not one sentence; emptied by F4 castings and patterns",
    ["ru: ingameerror-construction-onematerial: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:ingameerror-exlib-moltenliquidbreak: not one sentence"] =
      "not one sentence; emptied by F3 casting plant furnaces",
    ["ru: game:ingameerror-exlib-moltenbarliquid: not one sentence"] =
      "not one sentence; emptied by F3 casting plant furnaces",
    ["ru: ingameerror-construction-missingtool: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: ingameerror-construction-missingoffhand: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-noorientation: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-noorientation: hyphen chain"] =
      "hyphen chain; emptied by F1 stations",
    ["ru: game:placefailure-exlib-mpshaft-jam: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["ru: game:placefailure-exlib-mpshaft-jam: hyphen chain"] =
      "hyphen chain; emptied by F5 power line",
    ["ru: game:placefailure-exlib-belt-notparallel: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["ru: game:placefailure-exlib-belt-plane: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["ru: game:placefailure-exlib-belt-reach: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["ru: game:placefailure-exlib-belt-overlap: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["ru: game:placefailure-exlib-belt-overlap: hyphen chain"] =
      "hyphen chain; emptied by F5 power line",
    ["ru: game:placefailure-exlib-belt-blocked: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["ru: game:placefailure-exlib-belt-crossbelt: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["ru: game:placefailure-exlib-handassembly-needstool: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    [
      "ru: game:placefailure-exlib-handassembly-needfasteners: not one sentence"
    ] = "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-needfasteners: second colon"] =
      "second colon; emptied by F1 stations",
    [
      "ru: game:placefailure-exlib-handassembly-needcompanion: not one sentence"
    ] = "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-needcompanion: second colon"] =
      "second colon; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-notoffered: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-partmoved: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-outofrange: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-claimed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-unloaded: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-occupied: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-refused: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-fixed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-notfixed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    [
      "ru: game:placefailure-exlib-handassembly-needstoolmain: not one sentence"
    ] = "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-capclosed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-capnoroom: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-capinway: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-capjoined: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-nofit: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    [
      "ru: game:placefailure-exlib-handassembly-crossrefused: not one sentence"
    ] = "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-noanchor: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-cellheld: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-keyed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:placefailure-exlib-handassembly-nojoint: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["ru: game:ingameerror-exlib-sandstation-toohot: exclamation mark"] =
      "exclamation mark; emptied by F4 castings and patterns",
    ["ru: game:ingameerror-exlib-sandstation-badpattern: not one sentence"] =
      "not one sentence; emptied by F4 castings and patterns",
    ["ru: game:ingameerror-exlib-sandstation-pressfull: not one sentence"] =
      "not one sentence; emptied by F4 castings and patterns",
    [
      "ru: game:ingameerror-exlib-sandstation-pressotherpattern: not one sentence"
    ] = "not one sentence; emptied by F4 castings and patterns",
    ["ru: game:ingameerror-exlib-sandstation-wrongstation: not one sentence"] =
      "not one sentence; emptied by F4 castings and patterns",
    ["ru: game:ingameerror-exlib-sandstation-bedded: not one sentence"] =
      "not one sentence; emptied by F4 castings and patterns",
    ["uk: ingameerror-construction-onematerial: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:ingameerror-exlib-moltenliquidbreak: not one sentence"] =
      "not one sentence; emptied by F3 casting plant furnaces",
    ["uk: game:ingameerror-exlib-moltenbarliquid: not one sentence"] =
      "not one sentence; emptied by F3 casting plant furnaces",
    ["uk: ingameerror-construction-missingtool: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: ingameerror-construction-missingoffhand: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-noorientation: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-noorientation: hyphen chain"] =
      "hyphen chain; emptied by F1 stations",
    ["uk: game:placefailure-exlib-mpshaft-jam: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["uk: game:placefailure-exlib-mpshaft-jam: hyphen chain"] =
      "hyphen chain; emptied by F5 power line",
    ["uk: game:placefailure-exlib-belt-notparallel: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["uk: game:placefailure-exlib-belt-plane: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["uk: game:placefailure-exlib-belt-reach: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["uk: game:placefailure-exlib-belt-overlap: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["uk: game:placefailure-exlib-belt-overlap: hyphen chain"] =
      "hyphen chain; emptied by F5 power line",
    ["uk: game:placefailure-exlib-belt-blocked: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["uk: game:placefailure-exlib-belt-crossbelt: not one sentence"] =
      "not one sentence; emptied by F5 power line",
    ["uk: game:placefailure-exlib-handassembly-needstool: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    [
      "uk: game:placefailure-exlib-handassembly-needfasteners: not one sentence"
    ] = "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-needfasteners: second colon"] =
      "second colon; emptied by F1 stations",
    [
      "uk: game:placefailure-exlib-handassembly-needcompanion: not one sentence"
    ] = "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-needcompanion: second colon"] =
      "second colon; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-notoffered: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-partmoved: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-outofrange: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-claimed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-unloaded: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-occupied: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-refused: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-fixed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-notfixed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    [
      "uk: game:placefailure-exlib-handassembly-needstoolmain: not one sentence"
    ] = "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-capclosed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-capnoroom: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-capinway: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-capjoined: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-nofit: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    [
      "uk: game:placefailure-exlib-handassembly-crossrefused: not one sentence"
    ] = "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-noanchor: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-cellheld: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-keyed: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:placefailure-exlib-handassembly-nojoint: not one sentence"] =
      "not one sentence; emptied by F1 stations",
    ["uk: game:ingameerror-exlib-sandstation-toohot: exclamation mark"] =
      "exclamation mark; emptied by F4 castings and patterns",
    ["uk: game:ingameerror-exlib-sandstation-badpattern: not one sentence"] =
      "not one sentence; emptied by F4 castings and patterns",
    ["uk: game:ingameerror-exlib-sandstation-pressfull: not one sentence"] =
      "not one sentence; emptied by F4 castings and patterns",
    [
      "uk: game:ingameerror-exlib-sandstation-pressotherpattern: not one sentence"
    ] = "not one sentence; emptied by F4 castings and patterns",
    ["uk: game:ingameerror-exlib-sandstation-wrongstation: not one sentence"] =
      "not one sentence; emptied by F4 castings and patterns",
    ["uk: game:ingameerror-exlib-sandstation-bedded: not one sentence"] =
      "not one sentence; emptied by F4 castings and patterns",
  };

  [Fact]
  public void Every_refusal_takes_the_form() {
    string lang = Path.Combine(RepoPaths.Assets("exlib"), "lang");
    Premise.NotEmpty(Directory.EnumerateFiles(lang, "*.json"), "lang files");
    FindingLists.Assert(RefusalText.Check(lang), Allowed, KnownFindings);
  }
}
