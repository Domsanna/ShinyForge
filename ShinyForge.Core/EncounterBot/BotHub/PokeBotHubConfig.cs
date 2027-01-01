using System.ComponentModel;

// ReSharper disable AutoPropertyCanBeMadeGetOnly.Global

namespace ShinyForge.EncounterBot
{
    public sealed class PokeBotHubConfig : BaseConfig
    {
        private const string Bots = nameof(Bots);
        private const string Integration = nameof(Integration);

        [Browsable(false)]
        public override bool Shuffled => false;

        /// <summary>Which of ShinyForge's one-time changes these settings have had (0 = saved before 3.9.3, or SysBot.exe's).</summary>
        [Browsable(false)]
        public int SettingsVersion { get; set; }

        [Category(FeatureToggle), Description("Method for detecting the overworld. Original method may not work consistently for some users, while ConsoleLanguageSpecific method requires your Switch console language.")]
        public ScreenDetectionMode ScreenDetection { get; set; } = ScreenDetectionMode.ConsoleLanguageSpecific;

        [Category(FeatureToggle), Description("ConsoleLanguageSpecific screen detection method only. Set your Switch console language here for bots to work properly. All consoles should be using the same language.")]
        public ConsoleLanguageParameter ConsoleLanguage { get; set; }

        [Category(Operation), Description("Stop conditions.")]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public StopConditionSettings StopConditions { get; set; } = new();

        [Category(Operation), Description("Add extra time for slower Switches.")]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public TimingSettings Timings { get; set; } = new();

        // Bots
        [Category(Bots)]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public RNGSettings BDSP_RNG { get; set; } = new();

        [Category(Bots)]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public Overworld7BSettings LGPE_OverworldScan { get; set; } = new();

        [Category(Bots)]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public Encounter7BSettings LGPE_Encounter { get; set; } = new();

        [Category(Bots)]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public OverworldScanSettings SWSH_OverworldScan { get; set; } = new();

        [Category(Bots)]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public EncounterSettings SWSH_Encounter { get; set; } = new();

        [Category(Bots)]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public EggBoxSettings SWSH_Eggs { get; set; } = new();

        [Category(Bots)]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public AlcremieSettings SWSH_Alcremie { get; set; } = new();

        [Category(Bots)]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public AlcremieBoardSettings SWSH_AlcremieBoard { get; set; } = new();

        [Category(Bots)]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public AntiqueDenSettings SWSH_AntiqueDen { get; set; } = new();

        [Category(Bots)]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public EggBoxSettings BDSP_Eggs { get; set; } = new();

        [Category(Bots)]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public PicnicEggSettings SV_Eggs { get; set; } = new();

        [Category(Bots)]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public MiniorSettings SV_Minior { get; set; } = new();

    }
}