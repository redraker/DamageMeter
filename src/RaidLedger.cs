using System;
using System.Collections.Generic;
using System.Linq;

namespace DamageMeter;

// Estimates only. Keep original damage untouched. See https://www.fflogs.com/help/rdps
internal readonly record struct RaidBuff(uint Owner, double Damage = 0, double Crit = 0, double Direct = 0);
internal enum DamageLedger { Both, Meter, Act }

internal static class RaidMath
{
    internal static double[] Shares(long amount, RaidBuff[] buffs, bool crit, bool direct, bool dot,
        double baseCrit, double baseDirect)
    {
        double mult = 1, chanceC = baseCrit, chanceD = baseDirect;
        foreach (var b in buffs)
        {
            mult *= 1 + b.Damage;
            chanceC += b.Crit;
            chanceD += b.Direct;
        }
        double n = amount / mult;
        double c = Math.Min(1, chanceC), d = Math.Min(1, chanceD);
        double mc = 1.35 + baseCrit, md = 1.25;
        double pc = 0, pd = 0;
        if (dot)
        {
            double both = c * d * mc * md;
            double weight = Math.Log(mc) / Math.Log(mc * md);
            double scale = n / ((1 + c * (mc - 1)) * (1 + d * (md - 1)));
            pc = (c * (1 - d) * mc + weight * both) * scale;
            pd = (d * (1 - c) * md + (1 - weight) * both) * scale;
        }
        else if (crit || direct)
        {
            double combined = (crit ? mc : 1) * (direct ? md : 1);
            double gain = n - n / combined;
            if (crit) pc = gain * Math.Log(mc) / Math.Log(combined);
            if (direct) pd = gain * Math.Log(md) / Math.Log(combined);
        }
        var shares = new double[buffs.Length];
        for (int i = 0; i < buffs.Length; i++)
        {
            var b = buffs[i];
            double damage = mult > 1 ? (amount - n) * Math.Log(1 + b.Damage) / Math.Log(mult) : 0;
            shares[i] = damage + (chanceC > 0 ? pc * b.Crit / chanceC : 0)
                               + (chanceD > 0 ? pd * b.Direct / chanceD : 0);
        }
        return shares;
    }
}

internal sealed class RaidLedger
{
    private sealed class Rates
    {
        // Smooth short pulls with 20 prior observations. Ignore buffed samples.
        public int C, D, NC, ND;
        public double Crit => (C + 4d) / (NC + 20);
        public double Direct => (D + 4d) / (ND + 20);
    }

    private readonly record struct Hit(CombatantData Dealer, long Amount, RaidBuff[] Buffs,
        bool Crit, bool Direct, bool Dot, DamageLedger Mode);

    private readonly List<Hit> events = new();
    private readonly Dictionary<uint, Rates> rates = new();
    private readonly Dictionary<(uint, uint, uint), RaidBuff[]> snapshots = new();

    public void Reset()
    {
        events.Clear();
        rates.Clear();
        snapshots.Clear();
    }

    public void Snapshot(uint dealer, uint target, uint status, RaidBuff[] buffs)
        => snapshots[(dealer, target, status)] = buffs;

    public RaidBuff[]? SnapshotFor(uint dealer, uint target, uint status)
        => snapshots.GetValueOrDefault((dealer, target, status));

    public void Add(CombatSession session, CombatantData dealer, long amount, RaidBuff[] buffs,
        bool crit, bool direct, bool dot, DamageLedger mode)
    {
        if (!rates.TryGetValue(dealer.EntityId, out var rate))
            rates[dealer.EntityId] = rate = new();
        if (!dot)
        {
            if (!buffs.Any(b => b.Crit > 0)) { rate.NC++; if (crit) rate.C++; }
            if (!buffs.Any(b => b.Direct > 0)) { rate.ND++; if (direct) rate.D++; }
        }
        if (buffs.Length == 0) return;
        var hit = new Hit(dealer, amount, buffs, crit, direct, dot, mode);
        events.Add(hit);
        Apply(session, hit);
    }

    private void Apply(CombatSession session, Hit hit)
    {
        var r = rates[hit.Dealer.EntityId];
        var amounts = RaidMath.Shares(hit.Amount, hit.Buffs, hit.Crit, hit.Direct, hit.Dot, r.Crit, r.Direct);
        for (int i = 0; i < hit.Buffs.Length; i++)
        {
            uint id = hit.Buffs[i].Owner;
            if (id == hit.Dealer.EntityId || !session.Combatants.TryGetValue(id, out var provider)
                || provider.Type != CombatantType.PartyMember) continue;
            if (hit.Mode != DamageLedger.Act)
            {
                hit.Dealer.RaidDelta -= amounts[i];
                provider.RaidDelta += amounts[i];
            }
            if (hit.Mode != DamageLedger.Meter)
            {
                hit.Dealer.ActRaidDelta -= amounts[i];
                provider.ActRaidDelta += amounts[i];
            }
        }
    }

    public void Finish(CombatSession session)
    {
        foreach (var c in session.Combatants.Values)
            c.RaidDelta = c.ActRaidDelta = 0;
        foreach (var hit in events) Apply(session, hit);
        Reset();
    }
}
