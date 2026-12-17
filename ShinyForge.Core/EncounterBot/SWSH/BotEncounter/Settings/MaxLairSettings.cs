using System.ComponentModel;

namespace ShinyForge.EncounterBot
{
    public class MaxLairSettings
    {
        private const string SWSH_MaxLair = nameof(SWSH_MaxLair);
        public override string ToString() => "Max Lair Settings";

        [Category(SWSH_MaxLair), Description("Edit the lair path to the selected species. Ignored if None.")]
        public LairSpecies EditLairPath { get; set; } = LairSpecies.None;

        [Category(SWSH_MaxLair), Description("Inject 1HKO cheat to rush the enemies. It is unlikely to be able to complete an adventure without this cheat enabled.")]
        public bool InstantKill { get; set; } = true;

        [Category(SWSH_MaxLair), Description("Keep (catch) any other shiny found during an adventure and go on hunting the legendary. Off: only the shiny legendary is taken. Only the legendary stops the bot, unless the stop conditions name a species.")]
        public bool KeepShinies { get; set; } = true;
    }
}