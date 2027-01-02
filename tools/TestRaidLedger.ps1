$ErrorActionPreference='Stop'
$data=(Get-Content "$PSScriptRoot/../src/CombatData.cs" -Raw).Replace('[Newtonsoft.Json.JsonIgnore]', '')
$ledger=Get-Content "$PSScriptRoot/../src/RaidLedger.cs" -Raw
$test=@"
public static class VerifyRaid
{
    static void Check(double a, double b)
    {
        if (!double.IsFinite(a) || Math.Abs(a-b)>0.00001) throw new Exception("Mismatch");
    }
    public static void CheckSample(long amount, bool crit, bool direct)
    {
        foreach (bool dot in new[]{true,false})
        {
            var shares = RaidMath.Shares(amount, new RaidBuff[]{ new(2,.06),new(3,.05),new(4,Crit:.1),new(5,Direct:.2) },crit,direct,dot,.21,.25);
            if (shares.Any(x => !double.IsFinite(x) || x < 0) || shares.Sum() > amount) throw new Exception("Share bounds");
            Check(shares[0]+shares[1], amount - amount/(1.06*1.05));
        }
    }
    public static void Run()
    {
        foreach (bool act in new[] { false, true })
        {
            var healer = new CombatantData { HealingIncludesOverheal = act,
                TotalHealingDone = act ? 1000 : 750, TotalOverhealingDone = 250 };
            Check(healer.GrossHealing, 1000);
            Check(healer.EffectiveHealing, 750);
        }
        var clock = new CombatClock();
        clock.Update(true,0);
        clock.Update(false,1);
        if (!clock.KeepVisible(60000) || clock.KeepVisible(60001)) throw new Exception("hide");
        clock.Update(true,30000);
        if (!clock.ContinueGroup) throw new Exception("combine");
        clock.Update(false,31000);
        clock.Update(true,61000);
        if (clock.ContinueGroup) throw new Exception("split");
        if (EncounterRules.ShouldShow(true,true,false,false,false)
            || !EncounterRules.ShouldShow(true,true,true,false,false)
            || !EncounterRules.ShouldShow(true,true,false,true,false)
            || !EncounterRules.ShouldShow(true,true,false,false,true)
            || !EncounterRules.ShouldShow(true,false,false,false,false)
            || EncounterRules.ShouldShow(false,true,true,true,false))
            throw new Exception("Combat visibility");
        var now = DateTime.UtcNow;
        if (EncounterRules.ShouldSplit(null,now,60) || EncounterRules.ShouldSplit(now.AddSeconds(-59),now,60)
            || !EncounterRules.ShouldSplit(now.AddSeconds(-60),now,60)
            || !EncounterRules.ShouldSplit(now.AddSeconds(-154),now,60)
            || EncounterRules.ShouldSplit(now.AddSeconds(-154),now,0)) throw new Exception("Gap rule");
        if (!EncounterRules.KnownLimitBreak(4245) || EncounterRules.KnownLimitBreak(1)) throw new Exception("LB");
        var recent = new CombatSession();
        if (EncounterRules.LastFight(new[] { recent,new CombatSession{IsSummary=true}}) != recent) throw new Exception("Summary");
        var overlap = RaidMath.Shares(121, new RaidBuff[]{ new(2,.10), new(3,.10) },false,false,false,.20,.20);
        Check(overlap[0],10.5); Check(overlap[1],10.5);
        Check(RaidMath.Shares(155, new RaidBuff[]{new(2,Crit:.2)},true,false,false,.2,.2)[0],27.5);
        Check(RaidMath.Shares(125, new RaidBuff[]{new(2,Direct:.1)},false,true,false,.2,.1)[0],12.5);
        var alliance = new CombatSession { HasActLedger = true, HasRaidLedger = true };
        var roster = Enumerable.Range(1,24).Select(i => new CombatantData {
            EntityId=(uint)i, ClassJobId=31, Type=CombatantType.PartyMember
        }).ToList();
        foreach (var member in roster) alliance.Combatants.Add(member.EntityId, member);
        var lb = new CombatantData { EntityId=0xFFFF_FFFA };
        roster.Insert(3,lb);
        roster.Insert(5,new CombatantData { EntityId=100, UnmergedPet=true });
        if (CombatSession.RankPlayers(roster,7)!=(7,24) || lb.DisplayRank!=0 ||
            roster[^1].DisplayRank!=24 || CombatSession.RankPlayers(roster,99)!=(0,24))
            throw new Exception("Alliance ranking");
        var allianceLedger = new RaidLedger();
        foreach(var member in alliance.Combatants.Values)
            allianceLedger.Add(alliance,member,105,new RaidBuff[]{new(member.EntityId==24 ? 1u : 24u,.05)},
                false,false,false,DamageLedger.Both);
        allianceLedger.Finish(alliance);
        Check(alliance.Combatants[17].ActRaidDelta,-5);
        Check(alliance.Combatants[24].ActRaidDelta,110);
        Check(alliance.Combatants.Values.Sum(x=>x.ActRaidDelta),0);
        var party = new CombatSession { HasActLedger = true, HasRaidLedger = true };
        var a = new CombatantData { EntityId=1,Type=CombatantType.PartyMember };
        var b = new CombatantData { EntityId=2,Type=CombatantType.PartyMember };
        party.Combatants.Add(1,a); party.Combatants.Add(2,b);
        var log = new RaidLedger();
        void Record(uint id, DamageLedger mode)
            => log.Add(party,a,105,new RaidBuff[]{new(id,.05)},false,false,false,mode);
        Record(1,DamageLedger.Both); Record(99,DamageLedger.Both);
        Check(a.RaidDelta,0);
        Record(2,DamageLedger.Meter);
        Check(a.RaidDelta,-5); Check(b.ActRaidDelta,0);
        Record(2,DamageLedger.Act);
        Check(b.ActRaidDelta,5); Check(b.RaidDelta,5);
        log.Add(party,a,300,new RaidBuff[]{new(2,.05,.1,.1)},true,true,false,DamageLedger.Both);
        log.Add(party,a,100,new RaidBuff[]{new(2,.05,.1,.1)},false,false,true,DamageLedger.Both);
        for (int i=0;i<20;i++) log.Add(party,a,10,Array.Empty<RaidBuff>(),false,false,false,DamageLedger.Both);
        double live = b.RaidDelta;
        log.Finish(party);
        if (live == b.RaidDelta || b.RaidDelta <= 5) throw new Exception("Replay failed");
        Check(a.RaidDelta+b.RaidDelta,0); Check(a.ActRaidDelta+b.ActRaidDelta,0);
        Check(party.ForMode(DataMode.Act).Combatants[2].RaidDelta,b.ActRaidDelta);
        if (new CombatSession().HasRaidLedger) throw new Exception("Legacy session");
    }
}
"@
$rules=Get-Content "$PSScriptRoot/../src/EncounterRules.cs" -Raw
$test=$rules.Substring($rules.IndexOf("internal static class EncounterRules"))+"`n"+$test
Add-Type -TypeDefinition ("#nullable enable`n"+$data+"`n"+$ledger.Substring($ledger.IndexOf('// Estimates'))+"`n"+$test)
[DamageMeter.VerifyRaid]::Run()
'Raid ledger checks passed'
