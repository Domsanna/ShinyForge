namespace ShinyForge.EncounterBot
{
    /// <summary>
    /// Type of routine the Bot carries out.
    /// </summary>
    public enum PokeRoutineType
    {
        Idle = 0,
        LGPE_OverworldScan = 1,
        LGPE_EncounterBot = 2,
        SWSH_OverworldScan = 3,
        SWSH_EncounterBot = 4,
        SWSH_EggBot = 5,
        BDSP_RNG = 6,
        FRLG_EncounterBot = 7,
        BDSP_EggBot = 8,
        SWSH_AlcremieBot = 9,
        /// <summary>The Alcremie forms bot for a Switch that isn't hacked: ESP32 board and capture card, no sys-botbase.</summary>
        SWSH_AlcremieBoard = 10,
        /// <summary>Shiny Antique Sinistea from a Crown Tundra den.</summary>
        SWSH_AntiqueDen = 11,
        /// <summary>Picnic eggs in Scarlet / Violet, with the instant egg mod.</summary>
        SV_EggBot = 12,
        /// <summary>Picnic eggs until one is a shiny Minior.</summary>
        SV_MiniorBot = 13,
    }
}
