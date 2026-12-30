param([switch]$Live)
$ErrorActionPreference='Stop'
$src=foreach($p in 'CombatData','OverlayFeed','OverlayParser'){Get-Content "$PSScriptRoot/../src/$p.cs" -Raw}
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
 var c=s.Combatants.Values.Single(x=>x.ClassJobId==31);
 if(s.Combatants.Count!=2 || !s.Combatants.ContainsKey(0xFFFF_FFFA) || c.Name!="Example" ||
    c.TotalDamageDealt!=13045 || c.ExternalMaxHit!=1234 || c.GrossHealing!=1463 ||
    c.EffectiveHealing-c.ExternalShield!=1223 || s.DurationSeconds!=65 ||
    Math.Abs(c.GetDps(65)-200.7)>0.001 || Math.Abs(c.GetHps(65)-22.5)>0.001) throw new Exception("ACT conversion");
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
'Overlay data checks passed'
if ($Live) { [DamageMeter.OverlayProbe]::Verify().GetAwaiter().GetResult() }
