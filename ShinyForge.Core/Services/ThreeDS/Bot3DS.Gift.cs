using PKHeX.Core;
using ShinyForge.Core;

namespace ShinyForge.Services.ThreeDS;

/// <summary>A gift Pokémon picked up from an NPC (the deliveryman) that a soft-reset hunt goes for.</summary>
public sealed record GiftTarget(string Name, ushort Species, byte Form, string[] GameIds, int BlockedTsv = -1)
{
    /// <summary>Partner Cap Pikachu, the QR code gift of Ultra Sun / Ultra Moon ("Pokémon the Movie: I Choose You!",
    /// OT Ash, Lv. 21, Pretty Wing). The gift was meant to be shiny-locked, but the lock only blocks trainers whose
    /// shiny value (TSV) is 1009, so everyone else can get it shiny at the normal 1/4096 (Project Pokémon's research;
    /// the Shiny Charm doesn't help with gifts). Its shininess is decided when the deliveryman hands it over.</summary>
    public static readonly GiftTarget PartnerCapPikachu = new("Partner Cap Pikachu", (ushort)PKHeX.Core.Species.Pikachu, 7,
        new[] { "3ds_usun", "3ds_umoon" }, BlockedTsv: 1009);

    public bool Matches(PKM pk) => pk.Species == Species && pk.Form == Form;
}

/// <summary>
/// Gift soft resets: the player stands in front of the deliveryman with the gift waiting and the game saved there. The bot
/// presses A until the gift Pokémon is in the party (read from the game's memory), checks it, and soft resets when it isn't
/// shiny - the gift is never saved, so it stays waiting for the next try.
/// </summary>
public sealed partial class Bot3DS
{
    /// <summary>One line of the check before a gift hunt; Blocking = the hunt can't work like this.</summary>
    public sealed record GiftCheck(bool Blocking, string Text);

    /// <summary>The party in the game's memory (empty when it can't be read).</summary>
    public List<PKM> ReadPartyNow()
    {
        try { return Boxes3DS.ReadParty(_gdb!, Game!); }
        catch (IOException e) when (Refused(e)) { Reattach(); return new List<PKM>(); }
        catch (IOException) { throw; }
        catch { return new List<PKM>(); }
    }

    /// <summary>A read the 3DS refused (not a lost connection): after a soft reset the game is on the title screen and
    /// the party's memory isn't there until the save loads (seen on a real Ultra Moon: result 0xD9001818). Nothing to
    /// read yet - keep pressing A. If the game restarted as a new process, follow it.</summary>
    private void Reattach()
    {
        try
        {
            if (_gdb is LinkMemory lm && Games3DS.FindProcess(lm.ListProcesses(), Game!) is { } proc && proc.Pid != lm.Pid)
            {
                lm.Attach(proc.Pid);
                AppPaths.Log($"3DS bot: the game is now process {proc.Name} pid {proc.Pid} - following it");
            }
        }
        catch (Exception e) when (e is not IOException || e is LinkException) { }
    }

    /// <summary>The 3DS answered but refused the read (unmapped / not ready) - unlike a lost connection.</summary>
    private static bool Refused(IOException e) => e is LinkException || e.InnerException is LinkException;

    /// <summary>
    /// The party the game plays with right now: six 484-byte slots at the SOS map's party address (0x33F7FA44 on Ultra Sun /
    /// Ultra Moon). The copy next to the trainer data (<see cref="ReadPartyNow"/>) only changes when the game saves, so a
    /// gift never shows up there - checked on a real Ultra Moon: the Partner Cap Pikachu landed in this party's 4th slot
    /// while the other copy still listed 3 Pokémon after 40 presses. Empty slots are skipped, not taken as the end.
    /// </summary>
    public List<PKM> ReadLiveParty()
    {
        try
        {
            var d = _gdb!.Read(SosMap.For(Game!).Party, 6 * SosMap.Stride);
            var list = new List<PKM>();
            for (int i = 0; i < 6; i++)
                if (TradeOffer3DS.Decode(Game!, d, i * SosMap.Stride) is { } pk) list.Add(pk);
            return list;
        }
        catch (IOException e) when (Refused(e)) { Reattach(); return new List<PKM>(); }
        catch (IOException) { throw; }
        catch { return new List<PKM>(); }
    }

    /// <summary>Checks the game before a gift hunt (nothing is pressed): right game, the shiny lock, room in the party.</summary>
    public List<GiftCheck> GiftPreCheck(GiftTarget gift)
    {
        var lines = new List<GiftCheck>();
        if (Game == null || !gift.GameIds.Contains(Game.ShinyForgeId))
        {
            lines.Add(new(true, $"The 3DS is running {Game?.Name ?? "no supported game"} - the {gift.Name} gift is only in " +
                                "Pokémon Ultra Sun and Ultra Moon."));
            return lines;
        }
        lines.Add(new(false, $"Game: {Game.Name}."));
        var tsv = (Trainer.TID ^ Trainer.SID) >> 4;
        if (gift.BlockedTsv >= 0 && tsv == gift.BlockedTsv)
            lines.Add(new(true, $"Your trainer shiny value (TSV) is {tsv}: the {gift.Name} gift's shiny lock blocks exactly that value, " +
                                "so it can never be shiny on this save. Use a save with another trainer ID."));
        else
            lines.Add(new(false, $"Trainer shiny value {tsv} - the {gift.Name} can be shiny on this save (1 in 4,096 per try)."));
        var party = ReadLiveParty();
        if (party.Count == 0) party = ReadPartyNow();
        if (party.Count == 0)
            lines.Add(new(true, "Couldn't read your party - is the game past the title screen, standing at the deliveryman?"));
        else if (party.Count >= 6)
            lines.Add(new(true, "Your party is full. The gift has to land in the party so the bot can check it: put one Pokémon in the PC, " +
                                "save in front of the deliveryman again, then start."));
        else
            lines.Add(new(false, $"Party: {party.Count} Pokémon - room for the gift."));
        if (party.Any(gift.Matches))
            lines.Add(new(false, $"There's already a {gift.Name} in your party - the bot only counts a new one."));
        return lines;
    }

    private void RunGift(CancellationToken token)
    {
        var gift = _o.Gift ?? throw new InvalidOperationException("No gift Pokémon was chosen for the gift hunt.");
        if (GiftPreCheck(gift).FirstOrDefault(l => l.Blocking) is { } stop) throw new InvalidOperationException(stop.Text);
        // the party as saved: those Pokémon are never the gift (an old one of the same kind included)
        var saved = ReadLiveParty().Concat(ReadPartyNow()).Select(Key).ToHashSet();
        Say($"Gift hunt for {gift.Name}: pressing A at the deliveryman, checking the party, soft resetting until it's shiny. " +
            "1 in 4,096 per try (the Shiny Charm doesn't change gifts).");
        int fails = 0, tries = 0;
        while (!token.IsCancellationRequested)
        {
            var pk = MashUntilGift(gift, saved, token);
            if (token.IsCancellationRequested) break;
            if (pk == null)
            {
                if (tries == 0)
                    throw new InvalidOperationException($"No {gift.Name} arrived after {_o.GiftTimeoutMs / 1000} s of pressing A. Check that the gift is " +
                                                        "waiting (QR code scanned and received through Mystery Gift), that you saved standing in front of " +
                                                        "the deliveryman (the man in the orange uniform), facing him, then start again.");
                if (++fails >= 3)
                    throw new InvalidOperationException($"No {gift.Name} arrived in 3 tries in a row - is the game still at the deliveryman? Stopped.");
                Warn($"No {gift.Name} arrived this time - soft resetting and trying again ({fails}/3).");
                SoftReset();
                Thread.Sleep(_o.ResetWaitMs);
                continue;
            }
            fails = 0;
            tries++;
            _lastKey = Key(pk);
            _seen.Add(_lastKey);
            if (HandleEncounter(pk))
            {
                _input!.ReleaseAll();
                Say(pk.IsShiny
                    ? $"Stopped. SAVE THE GAME NOW to keep your shiny {gift.Name} (X → Save) - a reset or switching off loses it."
                    : "Stopped - save the game (X → Save) to keep it.");
                return;
            }
            SoftReset();
            Thread.Sleep(_o.ResetWaitMs);
        }
        _input?.ReleaseAll();
    }

    /// <summary>Presses A (through the title screen after a reset, then the deliveryman's talk) until a new gift Pokémon is in
    /// the party; null after the timeout.</summary>
    private PKM? MashUntilGift(GiftTarget gift, HashSet<ulong> saved, CancellationToken token)
    {
        var end = Environment.TickCount64 + _o.GiftTimeoutMs;
        while (Environment.TickCount64 < end && !token.IsCancellationRequested)
        {
            // a reset leaves the last try's Pokémon in memory until the save is loaded again: only a new one counts
            var got = ReadLiveParty().FirstOrDefault(p => gift.Matches(p) && !saved.Contains(Key(p)) && !_seen.Contains(Key(p)));
            if (got != null)
            {
                Thread.Sleep(300);   // let the game finish writing it
                return ReadLiveParty().FirstOrDefault(p => Key(p) == Key(got)) ?? got;
            }
            _input!.Press(N3DSButton.A, 120, 450);
        }
        return null;
    }
}
