using System;
using System.Collections.Generic;
using PKHeX.Core;

using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ShinyForge.EncounterBot
{
    public abstract class PokeRoutineExecutor<T> : PokeRoutineExecutorBase where T : PKM, new()
    {
        protected PokeRoutineExecutor(PokeBotState cfg) : base(cfg)
        {
        }

        public abstract Task<T> ReadPokemon(ulong offset, CancellationToken token);
        public abstract Task<T> ReadPokemon(ulong offset, int size, CancellationToken token);
        public abstract Task<T> ReadPokemonPointer(IEnumerable<long> jumps, int size, CancellationToken token);
        public abstract Task<T> ReadBoxPokemon(int box, int slot, CancellationToken token);

        public async Task<T?> ReadUntilPresent(ulong offset, int waitms, int waitInterval, int size, CancellationToken token)
        {
            int msWaited = 0;
            while (msWaited < waitms)
            {
                var pk = await ReadPokemon(offset, size, token).ConfigureAwait(false);
                if (pk.Species != 0 && pk.ChecksumValid)
                    return pk;
                await Task.Delay(waitInterval, token).ConfigureAwait(false);
                msWaited += waitInterval;
            }
            return null;
        }

        public async Task<T?> ReadUntilPresentPointer(IReadOnlyList<long> jumps, int waitms, int waitInterval, int size, CancellationToken token)
        {
            int msWaited = 0;
            while (msWaited < waitms)
            {
                var pk = await ReadPokemonPointer(jumps, size, token).ConfigureAwait(false);
                if (pk.Species != 0 && pk.ChecksumValid)
                    return pk;
                await Task.Delay(waitInterval, token).ConfigureAwait(false);
                msWaited += waitInterval;
            }
            return null;
        }

        public async Task<uint> GetAddressFromPointer(IReadOnlyList<long> jumps, CancellationToken token)
		{
            ulong absoluteaddress = await SwitchConnection.PointerAll(jumps, token).ConfigureAwait(false);
            ulong heapaddress = await SwitchConnection.GetHeapBaseAsync(token).ConfigureAwait(false);
            return (uint)(absoluteaddress - heapaddress);
        }

        protected async Task<(bool, ulong)> ValidatePointerAll(IEnumerable<long> jumps, CancellationToken token)
        {
            var solved = await SwitchConnection.PointerAll(jumps, token).ConfigureAwait(false);
            return (solved != 0, solved);
        }

        protected async Task<ulong> PointerAll(IEnumerable<long> jumps, CancellationToken token) =>
            await SwitchConnection.PointerAll(jumps, token).ConfigureAwait(false);

        public static void DumpPokemon(string folder, string subfolder, T pk)
        {
            if (!Directory.Exists(folder))
                return;
            var dir = Path.Combine(folder, subfolder);
            Directory.CreateDirectory(dir);
            var fn = Path.Combine(dir, Pkhex22.CleanFileName(pk.FileName));
            File.WriteAllBytes(fn, pk.DecryptedParty());
            LogUtil.LogInfo($"Saved file: {fn}", "Dump");
        }

        /// <summary>"Up, Right, Down" as stick positions with their times (anything else in the list is skipped).</summary>
        public List<int[]> ParseMovements(string moves, int up_ms, int right_ms, int down_ms, int left_ms)
        {
            var buttons = new List<int[]>();
            foreach (var word in SplitList(moves))
                switch (word)
                {
                    case "UP": buttons.Add(new[] { 0, 30_000, up_ms }); break;
                    case "RIGHT": buttons.Add(new[] { 30_000, 0, right_ms }); break;
                    case "DOWN": buttons.Add(new[] { 0, -30_000, down_ms }); break;
                    case "LEFT": buttons.Add(new[] { -30_000, 0, left_ms }); break;
                }
            return buttons;
        }

        /// <summary>The words of a list typed in the settings (commas, dots or line breaks between them), in capitals.</summary>
        protected static IEnumerable<string> SplitList(string list) =>
            list.ToUpperInvariant().Split(new[] { ',', '.', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Replace(" ", "")).Where(w => w.Length > 0);
    }
}