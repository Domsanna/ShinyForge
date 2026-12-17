using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Collections.Generic;
using System;
using PKHeX.Core;
using static ShinyForge.EncounterBot.SwitchButton;
using static ShinyForge.EncounterBot.PokeDataOffsets;

namespace ShinyForge.EncounterBot
{
    public sealed class EncounterBotLair : EncounterBot
    {
        public EncounterBotLair(PokeBotState cfg, PokeBotHub<PK8> hub) : base(cfg, hub)
        {
        }

        protected override async Task EncounterLoop(SAV8SWSH sav, CancellationToken token)
        {
            Log("Identifying trainer data of the host console.");
            await IdentifyTrainer(token).ConfigureAwait(false);

            try
            {
                await InitializeHardware(Settings, token).ConfigureAwait(false);
                Log($"Starting main MaxLairBot loop.");
                Config.IterateNextRoutine();
                await InnerLoop(token).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception e)
#pragma warning restore CA1031 // Do not catch general exception types
            {
                Log(e.Message);
            }

            Log($"Ending {nameof(EncounterBotLair)} loop.");
            await HardStop().ConfigureAwait(false);
        }

        public override bool CountsItself => true;

        private int completedAdventures;
        private const uint standardDemage = 0x7900E808;
        private const uint alteredDemage = 0x7900E81F;

        private async Task InnerLoop(CancellationToken token)
        {
            var target = Settings.MaxLairSettings.EditLairPath;
            Stopwatch stopwatch = new();
            bool caneditspecies = true;
            uint pathoffset = LairSpeciesSelector;

            stopwatch.Start();

            //Check offset version
            var current_try1 = await Connection.ReadBytesAsync(LairSpeciesSelector, 2, token).ConfigureAwait(false);
            var current_try2 = await Connection.ReadBytesAsync(LairSpeciesSelector2, 2, token).ConfigureAwait(false);
            if (Enum.IsDefined(typeof(LairSpecies), (ushort)BitConverter.ToInt16(current_try1, 0)))
                pathoffset = LairSpeciesSelector;
            else if (Enum.IsDefined(typeof(LairSpecies), (ushort)BitConverter.ToInt16(current_try2, 0)))
                pathoffset = LairSpeciesSelector2;
            else
                caneditspecies = false;

            if (caneditspecies)
            {
                var currentpath = await Connection.ReadBytesAsync(pathoffset, 2, token).ConfigureAwait(false);
                var wantedpath = BitConverter.GetBytes((ushort)target);

                if ((ushort)target != 0 && currentpath != wantedpath && !Enum.IsDefined(typeof(LairSpecies), target))
                {
                    Log($"{target} is not an available Lair Boss species. Check your configurations and restart the bot.");
                    return;
                }
                else if ((ushort)target != 0 && currentpath != wantedpath && Enum.IsDefined(typeof(LairSpecies), target))
                {
                    await Connection.WriteBytesAsync(wantedpath, pathoffset, token);
                    Log($"{target} ready to be hunted.");
                }
                else if ((ushort)target == 0)
                    Log("(Any) Legendary ready to be hunted.");
            }
            else
            {
                Log($"{Environment.NewLine}________________________________{Environment.NewLine}ATTENTION!" +
                    $"{Environment.NewLine}{target} may not be your first path pokemon. Ignore this message if the Pokémon on the Stop Condition matches the Pokémon on your current Lair Path." +
                    $"{Environment.NewLine}________________________________");
            }

            while (!token.IsCancellationRequested)
            {
                //Talk to the Lady
                Log("Talking to lair lady...");
                while (!await IsInLairWait(token).ConfigureAwait(false))
                    await Click(A, 0_500, token).ConfigureAwait(false);

                await Task.Delay(2_000, token).ConfigureAwait(false);

                //Select Solo Adventure
                Log("Select Solo...");
                await Click(DDOWN, 1_800, token).ConfigureAwait(false);
                await Click(A, 1_000, token).ConfigureAwait(false);
                OnCounted();   // one adventure = one encounter of the hunt

                //MAIN LOOP
                var raidCount = 1;
                var inBattle = false;
                var lost = false;

                //Allows 1HKO
                if (Settings.MaxLairSettings.InstantKill)
                {
                    Log("1HKO enabled.");
                    var demageTemporalState = await SwitchConnection.ReadBytesMainAsync(demageOutputOffset, 4, token).ConfigureAwait(false);
                    if (BitConverter.GetBytes(standardDemage).SequenceEqual(demageTemporalState))
                        await SwitchConnection.WriteBytesMainAsync(BitConverter.GetBytes(alteredDemage), demageOutputOffset, token).ConfigureAwait(false);
                }

                Log("Main loop started.");
                while (!(await IsInLairEndList(token).ConfigureAwait(false) || lost || token.IsCancellationRequested))
                {
                    await Click(A, 0_200, token).ConfigureAwait(false);
                    if (await IsOnOverworld(Hub.Config, token).ConfigureAwait(false))
                    {
                        lost = true;
                        Log("Lost at first raid. Starting again.");
                    }
                    else if (!await IsInBattle(token).ConfigureAwait(false) && inBattle)
                        inBattle = false;
                    else if (await IsInBattle(token).ConfigureAwait(false) && !inBattle)
                    {
                        var pk = await ReadUntilPresent(RaidPokemonOffset, 2_000, 0_200, BoxFormatSlotSize, token).ConfigureAwait(false);
                        if (pk != null)
                            Log($"Raid Battle {raidCount}: ({pk.Species}) {pk.Nickname}");
                        else
                            Log($"Raid Battle {raidCount}.{Environment.NewLine}RAM probably shifted. It is suggested to reboot the game or console.");

                        inBattle = true;
                        raidCount++;
                        stopwatch.Restart();
                    }
                    else if (await IsInBattle(token).ConfigureAwait(false) && inBattle)
                    {
                        if (stopwatch.ElapsedMilliseconds > 120_000)
                        {
                            Log("Stuck in a battle, trying to change move.");
                            for (int j = 0; j < 50; j++)
                                await Click(B, 0_100, token).ConfigureAwait(false);
                            await Click(A, 0_500, token).ConfigureAwait(false);
                            await Click(DDOWN, 0_500, token).ConfigureAwait(false);
                            stopwatch.Restart();
                        }
                    }
                }

                //Disable 1HKO
                if (Settings.MaxLairSettings.InstantKill)
                {
                    Log("1HKO disabled.");
                    var demageTemporalState = await SwitchConnection.ReadBytesMainAsync(demageOutputOffset, 4, token).ConfigureAwait(false);
                    if (BitConverter.GetBytes(alteredDemage).SequenceEqual(demageTemporalState))
                        await SwitchConnection.WriteBytesMainAsync(BitConverter.GetBytes(standardDemage), demageOutputOffset, token).ConfigureAwait(false);
                }

                if (!lost && raidCount == 1)
                {
                    // no raid was fought this time: the result list on screen is the last adventure's (the bot was started
                    // again on it) - reading it again would report the same Pokémon twice
                    Log("The results on screen are from an earlier adventure - not counted again. Leaving them...");
                    await Click(B, 1_000, token).ConfigureAwait(false);
                    while (!await IsOnOverworld(Hub.Config, token).ConfigureAwait(false))
                        await Click(A, 1_000, token).ConfigureAwait(false);
                    Log("Back to overworld. Restarting the routine...");
                    continue;
                }

                if (!lost)
                {
                    //Check for shinies, check all the StopConditions for the Legendary
                    (var selection, var legendary_defeated, var stopConditions_match, var kept) = await IsAdventureHuntFound(token).ConfigureAwait(false);

                    completedAdventures++;
                    if (raidCount < 5)
                        Log($"Lost at battle n. {(raidCount - 1)}, adventure n. {completedAdventures}.");
                    else if (!legendary_defeated)
                        Log($"Lost at battle n. 4, adventure n. {completedAdventures}.");
                    else
                        Log($"Adventure n. {completedAdventures} completed.");

                    if (selection > 0)
                    {
                        var pk = await ReadLairResult(selection-1, token).ConfigureAwait(false);

                        await Task.Delay(1_500, token).ConfigureAwait(false);
                        for (int i = 1; i < selection; i++)
                            await Click(DDOWN, 1_000, token).ConfigureAwait(false);
                        await Click(A, 0_900, token).ConfigureAwait(false);
                        await Click(DDOWN, 0_800, token).ConfigureAwait(false);
                        await Click(A, 2_300, token).ConfigureAwait(false);
                        if (Hub.Config.StopConditions.CaptureVideoClip == true)
                            await PressAndHold(CAPTURE, 2_000, 10_000, token).ConfigureAwait(false);

                        if (pk != null && stopConditions_match)
                        {
                            // now the catch screen has shown it: ShinyForge's clip, notification and hunt
                            OnFound(pk, null);
                            Log($"Found match in result n. {selection}: {(Species)pk.Species}");
                            return;
                        }
                        else
                        {
                            if (pk != null)
                                Log($"Found shiny in result n. {selection}: {(Species)pk.Species}");
                            if (pk != null && kept && pk.IsShiny)
                            {
                                // caught (the catch screen is showing it): ShinyForge's clip and alert, but the hunt for the
                                // legendary goes on
                                Log($"Kept the shiny {(Species)pk.Species} - going on until the legendary is shiny.");
                                OnKept(pk);
                            }

                            await Task.Delay(1_500, token).ConfigureAwait(false);
                            await Click(B, 1_500, token).ConfigureAwait(false);
                            while (!await IsOnOverworld(Hub.Config, token).ConfigureAwait(false))
                                await Click(A, 1_000, token).ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        Log("No result found, starting again.");
                        await Task.Delay(1_500, token).ConfigureAwait(false);
                        await Click(B, 1_000, token).ConfigureAwait(false);
                        while (!await IsOnOverworld(Hub.Config, token).ConfigureAwait(false))
                            await Click(A, 1_000, token).ConfigureAwait(false);
                        Log("Back to overworld. Restarting the routine...");
                    }
                }
            }
        }

        /// <summary>
        /// Reads the 4 results: which to take (1-4, 0 = none), whether the legendary (the 4th) was beaten, whether the one to
        /// take matches the stop conditions (stops the bot), and whether it's a shiny kept on the way (the bot goes on).
        /// Only the legendary stops the bot - unless the stop conditions name a species, which then stops it wherever it is.
        /// Any other shiny is taken when "Keep shinies" is on (the legendary wins when both are there: one Pokémon can be taken).
        /// </summary>
        private async Task<(int, bool, bool, bool)> IsAdventureHuntFound(CancellationToken token)
        {
            var results = new (PK8? Pk, bool Matches)[4];
            for (int i = 0; i < 4; i++)
            {
                var pkm = await ReadLairResult(i, token).ConfigureAwait(false);
                var canStop = pkm != null && CanStop(i, pkm, Hub.Config.StopConditions.StopOnSpecies != Species.None);
                results[i] = (pkm, pkm != null && await HandleEncounter(pkm, token, true, canStop).ConfigureAwait(false));
            }
            var (selection, match, kept) = Pick(results, Hub.Config.SWSH_Encounter.MaxLairSettings.KeepShinies, Hub.Config.StopConditions.StopOnSpecies != Species.None);
            return (selection, results[3].Pk != null, match, kept);
        }

        /// <summary>Only the legendary (the 4th result) stops the bot - or any result when the stop conditions name a species.</summary>
        internal static bool CanStop(int slot, PKM pk, bool namedTarget) =>
            namedTarget || slot == 3 || SpeciesCategory.IsLegendary(pk.Species) || SpeciesCategory.IsSubLegendary(pk.Species);

        /// <summary>
        /// Which of the 4 results to take (1-4, 0 = none), whether it's the match that stops the bot, and whether it's a shiny
        /// kept on the way (the bot goes on). A match that can stop the bot wins; else, with "Keep shinies", the last shiny.
        /// Only one Pokémon can be taken per adventure.
        /// </summary>
        internal static (int Selection, bool Match, bool Kept) Pick(IReadOnlyList<(PK8? Pk, bool Matches)> results, bool keepShinies, bool namedTarget)
        {
            var selection = 0;
            var match = false;
            var kept = false;
            for (int i = 0; i < results.Count; i++)
            {
                var (pk, matches) = results[i];
                if (pk == null) continue;
                if (matches && CanStop(i, pk, namedTarget))
                {
                    selection = i + 1;
                    match = true;
                    kept = false;
                }
                else if (pk.IsShiny && keepShinies && !match)
                {
                    selection = i + 1;
                    kept = true;
                }
            }
            return (selection, match, kept);
        }

        private async Task<PK8?> ReadLairResult(int slot, CancellationToken token)
        {
            var pointer = new long[] { 0x28F4060, 0x1B0, 0x68, 0x58 + 0x08 * slot, 0x58, 0x0 };
            var pkm = await ReadUntilPresentPointer(pointer, 2_000, 0_200, BoxFormatSlotSize, token).ConfigureAwait(false);
            if (pkm is not null && pkm.Species == 0)
                return null;
            return pkm;
        }

        public override async Task HardStop()
        {
            await CleanExit(Hub.Config.SWSH_Encounter, CancellationToken.None).ConfigureAwait(false);
        }
    }
}
