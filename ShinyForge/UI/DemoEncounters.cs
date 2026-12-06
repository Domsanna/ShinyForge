using PKHeX.Core;
using ShinyForge.Services;

namespace ShinyForge.UI;

/// <summary>Example encounters for the screenshot of the encounter viewer (a shiny Antique Sinistea in battle, one on the map).</summary>
internal sealed class DemoEncounters : EncounterReader
{
    public override string Source => "Sword on the Switch (example)";
    public override bool HasOverworldSave => true;

    public override EncounterSnapshot Read()
    {
        var battle = new PK8 { Species = 854, Form = 1, CurrentLevel = 22, PID = 0x1234ABCD, EncryptionConstant = 0x89ABCDEF, Nature = Nature.Modest,
                                          IV_HP = 31, IV_ATK = 4, IV_DEF = 31, IV_SPA = 31, IV_SPD = 28, IV_SPE = 31, Move1 = 506, Move2 = 310, HeightScalar = 255, WeightScalar = 40 };
        battle.PID = (uint)((battle.TID16 ^ battle.SID16 ^ 0x1234) << 16) | 0x1234; // square shiny, the same every read
        battle.SetRibbonIndex(RibbonIndex.MarkDusk);
        var walking = new PK8 { Species = 854, Form = 0, Nature = Nature.Calm, Move1 = 310, PID = 0x5A5A0001, TID16 = 1 };
        var snap = new EncounterSnapshot();
        snap.Slots.Add(new("Wild battle (current or last)", battle));
        snap.Slots.Add(new("On the map", walking, Partial: true, Extra: "Seed 0A1B2C3D"));
        snap.Notes.Add("Pokémon walking on the map are as of the last save - \"Save & read the map\" refreshes them.");
        return snap;
    }

    public override void Dispose() { }
}
