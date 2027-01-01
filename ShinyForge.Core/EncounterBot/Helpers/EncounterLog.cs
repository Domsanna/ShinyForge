using System;
using System.IO;
using System.Text;
using PKHeX.Core;

namespace ShinyForge.EncounterBot
{
    /// <summary>
    /// Shared per-encounter helpers used by every game's encounter bots:
    /// legendary/mythical detection (never run from these), a full stats summary, and a CSV log.
    /// </summary>
    public static class EncounterLog
    {
        public static bool IsLegendaryOrMythical(int species) =>
            SpeciesCategory.IsLegendary((ushort)(species)) || SpeciesCategory.IsSubLegendary((ushort)(species)) || SpeciesCategory.IsMythical((ushort)(species));

        public static bool IsLegendaryOrMythical(PKM pk) => IsLegendaryOrMythical(pk.Species);

        /// <summary>
        /// Copy of the Pokémon with its battle stats calculated. The stats behind the Pokémon in memory aren't used: box-format data has
        /// none, and a wild Pokémon in Sword / Shield has other data there (an Electrike logged 54,823 HP).
        /// </summary>
        private static PKM WithStats(PKM pk)
        {
            var c = pk.Clone();
            c.ResetPartyStats();
            return c;
        }

        public static string FormatStats(PKM pk)
        {
            var s = WithStats(pk);
            var species = SpeciesName.GetSpeciesName(pk.Species, (int)LanguageID.English);
            var shiny = !pk.IsShiny ? "No" : pk.ShinyXor == 0 ? "Square" : "Star";
            // the HP left is only known when the stats in memory are real ones
            var hp = pk.Stat_HPMax == s.Stat_HPMax && pk.Stat_HPCurrent > 0 && pk.Stat_HPCurrent <= s.Stat_HPMax ? $"{pk.Stat_HPCurrent}/{s.Stat_HPMax}" : $"{s.Stat_HPMax}";
            var sb = new StringBuilder();
            sb.AppendLine($"{species}  Lv.{pk.CurrentLevel}  HP {hp}  Shiny: {shiny}{(IsLegendaryOrMythical(pk) ? "  (legendary/mythical)" : "")}");
            sb.AppendLine($"Nature: {(Nature)pk.Nature}   Ability: {pk.Ability} (slot {pk.AbilityNumber >> 1})   Hidden Power: {(MoveType)(pk.HPType + 1)} {pk.HPPower}");
            sb.AppendLine($"Stats: Atk {s.Stat_ATK} / Def {s.Stat_DEF} / SpA {s.Stat_SPA} / SpD {s.Stat_SPD} / Spe {s.Stat_SPE}");
            sb.AppendLine($"IVs:   {pk.IV_HP}/{pk.IV_ATK}/{pk.IV_DEF}/{pk.IV_SPA}/{pk.IV_SPD}/{pk.IV_SPE}  (HP/Atk/Def/SpA/SpD/Spe, total {pk.IVTotal})");
            sb.AppendLine($"EVs:   {pk.EV_HP}/{pk.EV_ATK}/{pk.EV_DEF}/{pk.EV_SPA}/{pk.EV_SPD}/{pk.EV_SPE}");
            sb.Append($"PID: {pk.PID:X8}");
            return sb.ToString();
        }

        /// <summary>Appends one row per encounter. Errors are reported through <paramref name="log"/> and never stop the bot.</summary>
        public static void AppendCsv(string? path, string game, int encounter, PKM pk, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            try
            {
                var s = WithStats(pk);
                var newFile = !File.Exists(path);
                using var w = new StreamWriter(path!, append: true);
                if (newFile)
                    w.WriteLine("time,game,encounter,species,level,max_hp,atk,def,spa,spd,spe,iv_hp,iv_atk,iv_def,iv_spa,iv_spd,iv_spe,iv_total," +
                                "ev_hp,ev_atk,ev_def,ev_spa,ev_spd,ev_spe,nature,ability_slot,hidden_power,shiny,legendary,pid");
                w.WriteLine(string.Join(",", new object[]
                {
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), game, encounter,
                    SpeciesName.GetSpeciesName(pk.Species, (int)LanguageID.English), pk.CurrentLevel, s.Stat_HPMax,
                    s.Stat_ATK, s.Stat_DEF, s.Stat_SPA, s.Stat_SPD, s.Stat_SPE,
                    pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE, pk.IVTotal,
                    pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPA, pk.EV_SPD, pk.EV_SPE,
                    (Nature)pk.Nature, pk.AbilityNumber >> 1, $"{(MoveType)(pk.HPType + 1)} {pk.HPPower}",
                    pk.IsShiny, IsLegendaryOrMythical(pk), pk.PID.ToString("X8"),
                }));
            }
            catch (Exception e)
            {
                log($"Could not write encounter log: {e.Message}");
            }
        }

        public const string LegendaryStopMessage =
            "A legendary/mythical Pokémon appeared - not running away from it. Stopping the bot: save in front of it and use the " +
            "reset (soft reset) mode to hunt it.";
    }
}
