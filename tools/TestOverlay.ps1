param([switch]$Live)
$ErrorActionPreference='Stop'
$src=foreach($p in 'ColumnWidths','CombatData','OverlayFeed','OverlayParser'){Get-Content "$PSScriptRoot/../src/$p.cs" -Raw}
$code="#nullable enable`n"+(($src|ForEach-Object{($_ -split 'namespace DamageMeter;')[0] -split "`n"}|Where-Object {$_ -like 'using *'}|ForEach-Object{$_.Trim()}|Sort-Object -Unique) -join "`n")+"`nnamespace DamageMeter;`n"+(($src|ForEach-Object{($_ -split 'namespace DamageMeter;')[1]}) -join "`n").Replace('[Newtonsoft.Json.JsonIgnore]', '')
Add-Type -TypeDefinition ($code + @'
public static class OverlayProbe {
 public static void VerifySample(){
 const string sample = """
 {"Encounter":{"DURATION":"65","encdps":"200.7","enchps":"22.5","CurrentZoneName":"테스트"},
 "Combatant":{"Pet (YOU)":{"name":"Pet (YOU)","damage":"45","encdps":"0.7","healed":"20","enchps":"0.3","maxhit":"Pet-45"},
 "YOU":{"name":"YOU","Job":"Mch","damage":"13,000","encdps":"200,0","healed":"1443","enchps":"22.2","overHeal":"200","damageShield":"40","maxhit":"Test-Skill-1,234"},
 "Limit Break":{"name":"Limit Break","Job":"Limit Break","damage":"0","encdps":"NaN"}}}
 """;
 using var doc=JsonDocument.Parse(sample);
 var s=OverlayParser.Parse(doc.RootElement,"Example") ?? throw new Exception("Missing session");
 var widths=ColumnWidths.Fit(400,null,new[]{6,19,13,13,9,10,7,8,10,5});
 ColumnWidths.Move(widths,1,100);
 if(Math.Abs(widths.Sum()-400)>0.01 || widths[2]<20) throw new Exception("width");
 var series=new OverlaySeries();
 series.Observe(s,0);
 var next=new CombatSession{ZoneName=s.ZoneName,StartTime=s.StartTime,EndTime=s.StartTime.AddSeconds(5)};
 series.Observe(next,29999);
 if(series.Combined?.PullCount!=2)throw new Exception("combine");
 series.Observe(s,40000);
 series.Observe(next,70000);
 if(series.Combined!=next)throw new Exception("split");
 var c=s.Combatants.Values.Single(x=>x.ClassJobId==31);
 if(!c.OverlaySelf || s.Combatants.Count!=2 || !s.Combatants.ContainsKey(0xFFFF_FFFA) || c.Name!="Example" ||
    c.TotalDamageDealt!=13045 || c.ExternalMaxHit!=1234 || c.GrossHealing!=1463 ||
    c.EffectiveHealing-c.ExternalShield!=1223 || s.DurationSeconds!=65 ||
    Math.Abs(c.GetDps(65)-200.7)>0.001 || Math.Abs(c.GetHps(65)-22.5)>0.001) throw new Exception("ACT conversion");
 }
 public static void VerifyEstimate(){
 var end=DateTime.UtcNow;
 var live=new CombatSession {StartTime=end.AddSeconds(-100),EndTime=end};
 var local=new CombatSession {StartTime=live.StartTime, EndTime=end, HasRaidLedger=true, HasActLedger=true};
 var c=new CombatantData {EntityId=1, Name="Example@World", ClassJobId=31, TotalDamageDealt=100000, ExternalDps=1000};
 var actor=new CombatantData {EntityId=77, Name="Example", World="World", ClassJobId=31, Type=CombatantType.PartyMember,
     TotalDamageDealt=90000, ActTickDamage=12000, DmOnlyDamage=2000, ActRaidDelta=-5000, RaidDelta=1000};
 local.Combatants.Add(77,actor);
 void Check(double? expected){
     if(OverlayParser.Estimate(c,live,local)!=expected)throw new Exception("raid estimate mismatch");
 }
 Check(950);
 actor.ActRaidDelta=3500;Check(1035);
 local.Combatants.Add(78,actor);Check(null);local.Combatants.Remove(78);
 actor.World="Other";Check(null);actor.World="World";
 actor.ClassJobId=32;Check(null);actor.ClassJobId=31;
 local.StartTime=end.AddSeconds(-104);Check(null);local.StartTime=live.StartTime;
 local.HasActLedger=false;Check(null);actor.TotalDamageDealt=100000;Check(1010);
 local.IsSummary=true;Check(null);local.IsSummary=false;
 c.EntityId=0xFFFF_FFFA;Check(null);
 }
 public static async Task<string> Verify(){
 using var f=new OverlayFeed();
 f.Configure(true,10501);
 for(int i=0;i<60 && f.Latest==null;i++) await Task.Delay(100);
 var s=f.Latest??throw new Exception(f.Status);
 return $"{s.Combatants.Count} rows, party {s.OverlayDps} vs sum {s.Combatants.Values.Sum(x=>x.ExternalDps)}, HPS {s.OverlayHps} vs {s.Combatants.Values.Sum(x=>x.ExternalHps)}";
 }
}
'@)
[DamageMeter.OverlayProbe]::VerifySample()
[DamageMeter.OverlayProbe]::VerifyEstimate()
'Overlay data checks passed'
if ($Live) { [DamageMeter.OverlayProbe]::Verify().GetAwaiter().GetResult() }
