using PKHeX.Core;
using System;
using static ShinyForge.EncounterBot.FossilSpecies;

namespace ShinyForge.EncounterBot
{
    public class FossilCount
    {
        private int Bird;
        private int Fish;
        private int Drake;
        private int Dino;

        // Top Half: Select Down for fish if species type == Dracovish || Arctovish
        // Bottom Half: Select Down for dino if species type == Arctozolt || Arctovish
        public bool UseSecondOption1(FossilSpecies f) => Bird != 0 && f is Arctovish or Dracovish;
        public bool UseSecondOption2(FossilSpecies f) => Drake != 0 && f is Arctozolt or Arctovish;

        private void SetCount(int item, int count)
        {
            if (item == 1105)
                Bird = count;
            if (item == 1106)
                Fish = count;
            if (item == 1107)
                Drake = count;
            if (item == 1108)
                Dino = count;
        }

        private static readonly ushort[] Pouch_Treasure_SWSH =
        {
            086, 087, 088, 089, 090, 091, 092, 094, 106,
            571, 580, 581, 582, 583,
            795, 796,
            1105, 1106, 1107, 1108,
        };

        public static FossilCount GetFossilCounts(byte[] itemsBlock)
        {
            return ReadCounts(itemsBlock);
        }

        // The treasure pouch: 20 entries of 4 bytes (item = low 11 bits, count = 10 bits from bit 15), as PKHeX's InventoryPouch8 reads them.
        private static FossilCount ReadCounts(byte[] itemsBlock)
        {
            var counts = new FossilCount();
            for (int i = 0; i + 4 <= itemsBlock.Length && i < 4 * Pouch_Treasure_SWSH.Length; i += 4)
            {
                var v = BitConverter.ToUInt32(itemsBlock, i);
                counts.SetCount((int)(v & 0x7FF), (int)((v >> 15) & 0x3FF));
            }
            return counts;
        }

        public int PossibleRevives(FossilSpecies f) => f switch
        {
            Dracozolt => Math.Min(Bird, Drake),
            Arctozolt => Math.Min(Bird, Dino),
            Dracovish => Math.Min(Fish, Drake),
            Arctovish => Math.Min(Fish, Dino),
            _ => throw new ArgumentOutOfRangeException(nameof(FossilSpecies)),
        };
    }
}