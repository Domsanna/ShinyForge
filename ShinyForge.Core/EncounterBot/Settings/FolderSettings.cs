using System.ComponentModel;
using System.IO;

namespace ShinyForge.EncounterBot
{
    public class FolderSettings : IDumper
    {
        private const string FeatureToggle = nameof(FeatureToggle);
        private const string Files = nameof(Files);
        public override string ToString() => "Folder / Dumping Settings";

        [Category(FeatureToggle), Description("When enabled, dumps any received PKM files to the DumpFolder.")]
        public bool Dump { get; set; }

        [Category(Files), Description("Destination folder: where all encountered PKM files are dumped to.")]
        public string DumpFolder { get; set; } = string.Empty;

        [Category(Files), Description("Every encounter's stats (level, stats, IVs, EVs, nature...) are appended to this CSV file. Leave empty to disable. (FRLG uses its own setting.)")]
        public string EncounterLogFile { get; set; } = "encounters.csv";

        public void CreateDefaults(string path)
        {
            var dump = Path.Combine(path, "dump");
            Directory.CreateDirectory(dump);
            DumpFolder = dump;
            Dump = true;
        }
    }
}