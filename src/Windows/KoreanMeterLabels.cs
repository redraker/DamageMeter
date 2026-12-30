namespace DamageMeter.Windows;

internal static class KoreanMeterLabels
{
    // Keep the public API's DisplayName values stable for other tools.
    internal static string KoreanLabel(this MeterType metric) => metric switch
    {
        MeterType.DamageDealt => "가한 피해량",
        MeterType.HealingDone => "회복량",
        MeterType.Overhealing => "초과 회복량",
        MeterType.DamageTaken => "받은 피해량",
        MeterType.AvoidableDamageTaken => "회피 가능한 피해량",
        _ => metric.DisplayName()
    };
}
