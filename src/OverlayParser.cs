using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace DamageMeter;

internal static class OverlayParser
{
    public static CombatSession? Parse(JsonElement root, string player)
    {
        if (!root.TryGetProperty("Encounter", out var enc)) return null;
        if (!root.TryGetProperty("Combatant", out var combats)) return null;

        if (enc.ValueKind != JsonValueKind.Object || combats.ValueKind != JsonValueKind.Object) return null;
        var now = DateTime.UtcNow;
        var seconds = Math.Clamp(Number(enc, "DURATION"), 0, 864000);
        var session = new CombatSession
        {
            OverlayActive = !root.TryGetProperty("isActive", out var flag) || !bool.TryParse(flag.ToString(), out var active) || active,
            ZoneName = Text(enc, "CurrentZoneName"),
            StartTime = now.AddSeconds(-seconds),
            EndTime = now,
            OverlayDps = Number(enc, "encdps"),
            OverlayHps = Number(enc, "enchps")
        };

        var owners = new Dictionary<string, CombatantData>(StringComparer.OrdinalIgnoreCase);
        var pets = new List<(string Owner, CombatantData Stats)>();
        uint next = 1;
        foreach (var prop in combats.EnumerateObject())
        {
            var c = prop.Value;
            if (c.ValueKind != JsonValueKind.Object) continue;
            var name = Text(c, "name");
            if (string.IsNullOrWhiteSpace(name)) name = prop.Name;
            name = name.Trim();
            if (name.Length == 0) continue;
            var job = Text(c, "Job");
            var lb = job == "Limit Break" || name == "Limit Break";

            var data = new CombatantData
            {
                OverlaySelf = name == "YOU" || prop.Name == "YOU" || name == player,
                EntityId = lb ? 0xFFFF_FFFA : next++,
                Name = lb ? "리미트 브레이크" : name == "YOU" && player.Length > 0 ? player : name,
                ClassJobId = JobId(Text(c, "Job")),
                Type = CombatantType.PartyMember,
                TotalDamageDealt = (long)Number(c, "damage"),
                TotalHealingDone = (long)Number(c, "healed"),
                TotalOverhealingDone = (long)Number(c, "overHeal"),
                HealingIncludesOverheal = true,
                Deaths = (int)Number(c, "deaths"),
                ExternalDps = Number(c, "encdps"),
                ExternalHps = Number(c, "enchps"),
                ExternalSwings = (int)Number(c, "swings"),
                ExternalHits = (int)Number(c, "hits"),
                ExternalCrits = (int)Number(c, "crithits"),
                ExternalShield = (long)Number(c, "damageShield")
            };

            var maxHitStr = Text(c, "maxhit");
            long.TryParse(maxHitStr[(maxHitStr.LastIndexOf('-') + 1)..], NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture, out long maximum);
            data.ExternalMaxHit = maximum;
            int pos = name.LastIndexOf('(');
            if (!lb && data.ClassJobId == 0 && pos > 0 && name.EndsWith(')'))
            {
                pets.Add((name[(pos + 1)..^1], data));
                continue;
            }
            owners[prop.Name] = owners[name] = owners[data.Name] = data;
            session.Combatants[data.EntityId] = data;
        }

        foreach (var (owner, pet) in pets)
        {
            if (!owners.TryGetValue(owner, out var data))
            {
                pet.UnmergedPet = true;
                session.Combatants[pet.EntityId] = pet;
                continue;
            }
            data.TotalDamageDealt += pet.TotalDamageDealt;
            data.TotalHealingDone += pet.TotalHealingDone;
            data.TotalOverhealingDone += pet.TotalOverhealingDone;
            data.ExternalDps += pet.ExternalDps;
            data.ExternalHps += pet.ExternalHps;
            data.ExternalSwings += pet.ExternalSwings;
            data.ExternalHits += pet.ExternalHits;
            data.ExternalCrits += pet.ExternalCrits;
            data.ExternalShield += pet.ExternalShield;
            data.ExternalMaxHit = Math.Max(data.ExternalMaxHit, pet.ExternalMaxHit);
        }
        return session.Combatants.Count == 0 ? null : session;
    }

    internal static bool SameActor(CombatantData external, CombatantData candidate)
    {
        if (candidate.Type != CombatantType.PartyMember || candidate.ClassJobId != external.ClassJobId)
            return false;
        return external.Name == candidate.Name || (candidate.World.Length > 0 &&
            external.Name == candidate.Name + "@" + candidate.World);
    }

    internal static double? Estimate(CombatantData external, CombatSession live, CombatSession? local)
    {
        if (external.ExternalDps is not double dps || external.EntityId == 0xFFFF_FFFA ||
            external.ClassJobId == 0 || external.TotalDamageDealt <= 0 ||
            local is not { HasRaidLedger: true } || live.IsSummary != local.IsSummary || live.PullCount != local.PullCount) return null;
        double duration = live.DurationSeconds;
        if (duration <= 0 || Math.Abs(duration - local.DurationSeconds) > 3) return null;

        CombatantData? actor = null;
        foreach (var candidate in local.Combatants.Values)
        {
            if (!SameActor(external, candidate)) continue;
            if (actor != null) return null;
            actor = candidate;
        }
        if (actor == null) return null;
        long damage = actor.TotalDamageDealt;
        if (local.HasActLedger) damage += actor.ActTickDamage - actor.DmOnlyDamage;
        if (damage <= 0) return null;
        double ratio = (double)external.TotalDamageDealt / damage;
        if (ratio < 0.95 || ratio > 1.05) return null;
        double delta = local.HasActLedger ? actor.ActRaidDelta : actor.RaidDelta;
        return dps + delta / duration;
    }

    private static string Text(JsonElement e, string key)
        => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private static double Number(JsonElement e, string key)
    {
        if (!e.TryGetProperty(key, out var v)) return 0;
        string s = v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : v.ToString();
        if (s is "" or "---" or "NaN" or "Infinity" or "-Infinity") return 0;
        s = (key is "encdps" or "enchps") && !s.Contains('.') ? s.Replace(",", ".") : s.Replace(",", "");
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) && d >= 0 ? d : 0;
    }

    private static byte JobId(string job) => job.ToUpperInvariant() switch
    {
        "PLD" => 19, "MNK" => 20, "WAR" => 21, "DRG" => 22, "BRD" => 23,
        "WHM" => 24, "BLM" => 25, "ACN" => 26, "SMN" => 27, "SCH" => 28,
        "ROG" => 29, "NIN" => 30, "MCH" => 31, "DRK" => 32, "AST" => 33,
        "SAM" => 34, "RDM" => 35, "BLU" => 36, "GNB" => 37, "DNC" => 38,
        "RPR" => 39, "SGE" => 40, "VPR" => 41, "PCT" => 42, _ => 0
    };
}

internal sealed class OverlaySeries
{
    private CombatSession? previous, prefix;
    public CombatSession? Combined { get; private set; }
    private long lastActive;

    public void Observe(CombatSession? current, long now)
    {
        if (ReferenceEquals(previous, current)) return;
        if (current == null || previous == null || current.ZoneName != previous.ZoneName)
            prefix = null;
        else if (current.DurationSeconds + 0.1 < previous.DurationSeconds ||
                 (current.OverlayActive && !previous.OverlayActive &&
                  current.Combatants.Values.Sum(c => (double)c.TotalDamageDealt) < previous.Combatants.Values.Sum(c => (double)c.TotalDamageDealt)))
            prefix = now - lastActive < 30000 ? Combined : null;
        if (current?.OverlayActive == true || previous?.OverlayActive == true || previous == null)
            lastActive = now;
        previous = current;
        Combined = prefix == null || current == null ? current : MergeOverlay(prefix, current);
    }

    internal static CombatSession MergeOverlay(CombatSession first, CombatSession next)
    {
        var merged = new CombatSession
        {
            ZoneName = first.ZoneName,
            StartTime = first.StartTime,
            EndTime = next.EndTime,
            ActiveSeconds = first.DurationSeconds + next.DurationSeconds,
            IsSummary = true,
            PullCount = Math.Max(1, first.PullCount) + 1,
            OverlayDps = (first.OverlayDps * first.DurationSeconds + next.OverlayDps * next.DurationSeconds) / (first.DurationSeconds + next.DurationSeconds),
            OverlayHps = (first.OverlayHps * first.DurationSeconds + next.OverlayHps * next.DurationSeconds) / (first.DurationSeconds + next.DurationSeconds)
        };

        var map = new Dictionary<(string, ushort), CombatantData>();
        uint idCounter = 1;

        void Process(CombatSession s)
        {
            foreach (var c in s.Combatants.Values)
            {
                var key = (c.Name, c.ClassJobId);
                if (!map.TryGetValue(key, out var agg))
                {
                    agg = new CombatantData
                    {
                        EntityId = c.EntityId == 0xFFFF_FFFA ? c.EntityId : idCounter++,
                        Name = c.Name,
                        ClassJobId = c.ClassJobId,
                        Type = c.Type,
                        OverlaySelf = c.OverlaySelf,
                        UnmergedPet = c.UnmergedPet,
                        HealingIncludesOverheal = true
                    };
                    map[key] = agg;
                }

                agg.TotalDamageDealt += c.TotalDamageDealt;
                agg.TotalHealingDone += c.TotalHealingDone;
                agg.TotalOverhealingDone += c.TotalOverhealingDone;
                agg.ExternalShield += c.ExternalShield;
                agg.Deaths += c.Deaths;
                agg.ExternalSwings += c.ExternalSwings;
                agg.ExternalHits += c.ExternalHits;
                agg.ExternalCrits += c.ExternalCrits;
                if (c.ExternalMaxHit > agg.ExternalMaxHit) agg.ExternalMaxHit = c.ExternalMaxHit;
            }
        }

        Process(first);
        Process(next);

        foreach (var (key, agg) in map)
        {

            double dur = first.DurationSeconds + next.DurationSeconds;
            agg.ExternalDps = dur > 0 ? agg.TotalDamageDealt / dur : null;
            agg.ExternalHps = dur > 0 ? agg.TotalHealingDone / dur : null;
            merged.Combatants[agg.EntityId] = agg;
        }

        return merged;
    }
}
