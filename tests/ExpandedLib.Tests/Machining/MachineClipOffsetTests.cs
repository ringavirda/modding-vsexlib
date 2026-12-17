using System.Numerics;
using ExpandedLib.Industry.Machining;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests.Machining;

/// <summary>The offset a clip of a machine's shape gives one element, read from its keyframes.</summary>
public sealed class MachineClipOffsetTests {
  private static readonly Shape Machine = JsonConvert.DeserializeObject<Shape>(
    """
    {
      "elements": [ { "name": "Bed", "from": [0, 0, 0], "to": [1, 1, 1] } ],
      "animations": [
        {
          "name": "feed", "code": "feed", "quantityframes": 11, "onActivityStopped": "Rewind",
          "keyframes": [
            { "frame": 0, "elements": { "Bed": { "offsetY": -2 } } },
            { "frame": 4, "elements": { "Bed": { "offsetY": -2 } } },
            { "frame": 6, "elements": { "Other": { "offsetY": 9 } } },
            { "frame": 8, "elements": { "Bed": { "offsetX": 1, "offsetY": -4 } } },
            { "frame": 10, "elements": { "Bed": { "offsetY": -4 } } }
          ]
        }
      ]
    }
    """
  )!;

  // Fails when a fraction between two keyframes that name the element is not lerped between them, or the frame count
  // is read as the last frame's number (mutant: frame = fraction * QuantityFrames).
  [Fact]
  public void The_offset_is_lerped_between_the_keyframes_that_name_the_element() {
    Vector3 at = MachineClipOffset.At(Machine, "feed", "Bed", 0.6f);

    Assert.Equal(-3f, at.Y, 3);
    Assert.Equal(0.5f, at.X, 3);
  }

  // Fails when a keyframe that does not name the element breaks the span (mutant: every keyframe taken as a bound).
  [Fact]
  public void A_keyframe_of_another_element_is_stepped_over() {
    Assert.Equal(
      -2.5f,
      MachineClipOffset.At(Machine, "feed", "Bed", 0.5f).Y,
      3
    );
  }

  // Fails when the offset past the last keyframe drops to zero, or a fraction outside 0 to 1 is not clamped.
  [Fact]
  public void The_ends_hold_and_a_fraction_outside_the_clip_is_clamped() {
    Assert.Equal(-2f, MachineClipOffset.At(Machine, "feed", "Bed", -3f).Y, 3);
    Assert.Equal(-4f, MachineClipOffset.At(Machine, "feed", "Bed", 1f).Y, 3);
    Assert.Equal(-4f, MachineClipOffset.At(Machine, "feed", "Bed", 7f).Y, 3);
  }

  // Fails when an unknown clip or element answers anything but no offset.
  [Fact]
  public void An_unknown_clip_or_element_gives_no_offset() {
    Assert.Equal(
      Vector3.Zero,
      MachineClipOffset.At(Machine, "other", "Bed", 0.5f)
    );
    Assert.Equal(
      Vector3.Zero,
      MachineClipOffset.At(Machine, "feed", "Table", 0.5f)
    );
  }
}
