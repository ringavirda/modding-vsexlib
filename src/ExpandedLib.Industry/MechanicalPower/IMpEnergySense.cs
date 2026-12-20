using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>A junction's drawn sense: which way a shaft joined across one of its faces is drawn turning, relative to the junction's own parts. Implemented on the block entity or one of its behaviours. Read when the run builds its joints: the product of the senses at a joint's two ends is the joint's sign, so a node's speed and ratio carry it.</summary>
public interface IMpEnergySense {
  /// <summary>The sense a shaft joined across <paramref name="face"/> of the node at <paramref name="slot"/> is drawn with.</summary>
  /// <param name="slot">The node's slot in this cell.</param>
  /// <param name="face">The face of the cell the joint crosses.</param>
  /// <returns>-1 when the joined shaft is drawn against the node's own parts, +1 when with them; a value below 0 reads as -1, any other as +1, and a face or slot the implementer does not know should answer +1.</returns>
  int SenseAt(byte slot, BlockFacing face);
}
