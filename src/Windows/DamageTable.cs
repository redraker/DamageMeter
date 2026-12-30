using System;
using SkiaSharp;

namespace DamageMeter.Windows;

public sealed partial class MeterCanvas
{
    private static readonly string[] Columns = { "DPS", "추정 rDPS", "피해율", "총 피해량", "타격 수", "최대 피해", "사망" };
    private static readonly float[] RightOffsets = { 455, 365, 300, 194, 140, 51, 4 };

    private static SKColor JobBar(byte job)
    {
        uint rgb = job switch
        {
            19 => 0x84acce, 21 => 0xcf2621, 32 => 0xa14398, 37 => 0x796d30,
            24 => 0xddd6c8, 28 => 0x8657ff, 33 => 0xffe74a, 40 => 0x80a0f0,
            20 => 0xd69c00, 22 => 0x4164cd, 30 => 0xaf1964, 34 => 0xe46d04,
            39 => 0x965a90, 41 => 0x108555, 23 => 0x91ba5e, 31 => 0x39bfae,
            38 => 0xe2669c, 25 => 0x9971d7, 27 => 0x2d9b25, 35 => 0xe87b7b,
            36 => 0x3466c8, 42 => 0xdd70e1, _ => 0x6a819a
        };
        return new SKColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 145);
    }

    private void DrawDamageLine(SKCanvas canvas, CombatantData c, int w, float y, float h,
        double duration, double total, double fraction, bool hasRaid, DisplayOptions opts)
    {
        float right = w - opts.ScrollbarW - RightPad, mid = y + h / 2;
        _p.Style = SKPaintStyle.Fill;
        _p.Shader = null;
        _p.Color = JobBar(c.ClassJobId);
        canvas.DrawRect(SKRect.Create(0, y + 1, right * (float)Math.Clamp(fraction, 0, 1), h - 2), _p);
        float x = LeftPad;
        if (opts.ShowJobIcon)
        {
            var icon = GetJobIcon(c.ClassJobId);
            _p.Color = SKColors.White;
            if (icon != null) canvas.DrawImage(icon, SKRect.Create(x, mid - 9, 18, 18), _p);
            x += 22;
        }
        Draw(canvas, c.DisplayName(opts.ShowPlayerServer, !opts.ShowFullName), x, mid, 13, true,
            TextPrim, Align.Left, right - RightOffsets[0] - x - 80);
        int hits = 0;
        long max = 0;
        foreach (var skill in c.DamageByAbility.Values)
        {
            if (!skill.IsTick || opts.ActSwings) hits += skill.Hits;
            if (skill.IsTick) continue;
            max = Math.Max(max, skill.MaxHit);
        }
        string rdps = hasRaid && c.EntityId != 0xFFFF_FFFA && duration > 0 && c.Type == CombatantType.PartyMember
            ? ((c.TotalDamageDealt + c.RaidDelta) / duration).ToString("N0") : "—";
        string[] values = { c.GetDps(duration).ToString("N0"), rdps,
            total > 0 ? $"{100d * c.TotalDamageDealt / total:F1}%" : "0.0%",
            c.TotalDamageDealt.ToString("N0"), hits.ToString("N0"), max.ToString("N0"), c.Deaths.ToString() };
        for (int i = 0; i < values.Length; i++)
            Draw(canvas, values[i], right - RightOffsets[i], mid, 12, true, TextPrim, Align.Right);
    }
}
