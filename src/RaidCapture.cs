using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.Types;

namespace DamageMeter;

public sealed partial class CombatTracker
{
    private readonly RaidLedger raid = new();

    private bool raidReadFailed;

    private RaidBuff[] CaptureBuffs(CombatSession session, CombatantData dealer, uint target)
    {
        var buffs = new List<RaidBuff>(4);
        void Read(uint actor, bool enemy)
        {
            if (_objectTable.SearchByEntityId(actor) is not IBattleChara character) return;
            foreach (var status in character.StatusList)
            {
                if (status == null || status.StatusId == 0 || status.SourceId == 0
                    || status.SourceId == dealer.EntityId || status.SourceId == NoOwnerSentinel) continue;
                uint id = status.StatusId;
                uint src = status.SourceId;
                // Restrict to PvE raid effects, not personal buffs, mitigation or vulnerability stacks.
                // Variable-strength finishes use the normal full-step value when unavailable.
                int param = status.Param & 255;
                bool melee = dealer.ClassJobId is 1 or 2 or 3 or 4 or 19 or 20 or 21 or 22 or 29 or 30 or 32 or 34 or 37 or 39 or 41;
                RaidBuff b = (enemy, id) switch
                {
                    (true, 3849) => new(src, .05), // Dokumori
                    (true, 1221) => new(src, Crit: .10), // Chain Stratagem
                    (false, 1822 or 2105) => new(src, param is 1 or 2 or 3 or 5 ? param / 100d : .05),
                    (false, 2964) => new(src, param is 2 or 4 or 6 ? param / 100d : .06),
                    (false, 3887) => new(src, melee ? .06 : .03),
                    (false, 3889) => new(src, melee ? .03 : .06),
                    (false, 1878) => new(src, .06), // Divination
                    (false, 1185 or 1297 or 2703 or 3685) => new(src, .05),
                    (false, 2599) => new(src, .03), // Arcane Circle
                    (false, 2217) => new(src, .01),
                    (false, 2216) => new(src, Crit: .02),
                    (false, 2218) => new(src, Direct: .03),
                    (false, 141) => new(src, Direct: .20),
                    (false, 786) => new(src, Crit: .10),
                    (false, 1825) => new(src, Crit: .20, Direct: .20),
                    _ => default
                };
                if (b.Owner == 0) continue;
                var provider = ResolveCombatant(session, src);
                if (provider?.Type != CombatantType.PartyMember || provider.EntityId == dealer.EntityId) continue;
                buffs.Add(b with { Owner = provider.EntityId });
            }
        }
        try
        {
            Read(dealer.EntityId, false);
            Read(target, true);
        }
        catch (Exception ex)
        {
            // Never drop ordinary damage events when a status list becomes unavailable.
            if (!raidReadFailed) _log.Warning($"DamageMeter: rDPS status read skipped: {ex.Message}");
            raidReadFailed = true;
            return Array.Empty<RaidBuff>();
        }
        return buffs.ToArray();
    }

    private void TrackRaidHit(CombatSession session, CombatantData dealer, uint target, long value,
        bool crit, bool direct, bool tick, uint status, DamageLedger mode)
    {
        if (dealer.Type != CombatantType.PartyMember || dealer.EntityId == LimitBreakEntityId || value <= 0) return;
        var buffs = (tick ? raid.SnapshotFor(dealer.EntityId, target, status) : null)
                    ?? CaptureBuffs(session, dealer, target);
        raid.Add(session, dealer, value, buffs, crit, direct, tick, mode);
    }
}
