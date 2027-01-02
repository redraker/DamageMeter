using System;
using System.Linq;
using System.Collections.Generic;
using SkiaSharp;

namespace DamageMeter.Windows;

public sealed partial class MeterCanvas
{
    private static readonly string[] Columns = { "DPS", "추정 rDPS", "피해율", "총 피해량", "타격 수", "최대 피해", "사망" };
    private static readonly string[] HealingColumns = { "HPS", "회복률", "총 회복", "유효 회복", "초과 회복", "초과율" };

    private static readonly string[] OverlayColumns = { "DPS", "추정 rDPS", "딜%", "피해량", "타격", "극대%", "최대", "사망" };
    private static readonly string[] OverlayHealColumns = { "HPS", "힐%", "총 회복", "유효 회복", "보호막", "초과율" };

    private void DrawOverlayLine(SKCanvas canvas, CombatantData c, int w, float y, float h, double total, double fraction, bool heal, DisplayOptions opts)
    {
        DrawTableLine(canvas, c, w, y, h, fraction, opts);
        string share = total > 0 ? $"{100d * (heal ? c.GrossHealing : c.TotalDamageDealt) / total:F1}%" : "0%";
        string[] vals = heal
            ? new[] { c.ExternalHps.GetValueOrDefault().ToString("N0"), share, FormatNumber(c.GrossHealing, w),
                FormatNumber(Math.Max(0, c.EffectiveHealing - c.ExternalShield), w), FormatNumber(c.ExternalShield, w),
                c.GrossHealing > 0 ? $"{100d * c.TotalOverhealingDone / c.GrossHealing:F1}%" : "0%" }
            : new[] { c.ExternalDps.GetValueOrDefault().ToString("N1"), c.EstimatedRaidDps?.ToString("N0") ?? "—", share, FormatNumber(c.TotalDamageDealt, w),
                c.ExternalSwings.ToString("N0"), c.ExternalHits > 0 ? $"{100d * c.ExternalCrits / c.ExternalHits:F0}%" : "—",
                FormatNumber(c.ExternalMaxHit, w), c.Deaths.ToString() };
        DrawCells(canvas, vals, w, y + h / 2, opts);
    }

    private static SKColor ResolveColor(CombatantData actor, DisplayOptions opts)
    {
        var colors = opts.Colors;
        if (colors != null)
        {
            if (colors.UseSelfColor && opts.SelfId != 0 && actor.EntityId == opts.SelfId)
                return AbgrToSkColor(colors.SelfColor);
            if (colors.JobColors.TryGetValue(actor.ClassJobId, out uint custom))
                return AbgrToSkColor(custom);
        }
        return AbgrToSkColor(DefaultJobColor(actor.ClassJobId)).WithAlpha(opts.OverlayLive ? (byte)195 : (byte)145);
    }

    internal static uint DefaultJobColor(byte job)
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
        return 0xC3000000u | (rgb & 255u) << 16 | (rgb & 0xFF00u) | (rgb >> 16);
    }

    private void DrawDamageLine(SKCanvas canvas, CombatantData c, int w, float y, float h,
        double duration, double total, double fraction, bool hasRaid, DisplayOptions opts)
    {
        if (opts.OverlayLive) { DrawOverlayLine(canvas, c, w, y, h, total, fraction, false, opts); return; }
        DrawTableLine(canvas, c, w, y, h, fraction, opts);
        float mid = y + h / 2;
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
            FormatNumber(c.TotalDamageDealt, w), hits.ToString("N0"), FormatNumber(max, w), c.Deaths.ToString() };
        DrawCells(canvas, values, w, mid, opts);
    }

    private void DrawHealingLine(SKCanvas canvas, CombatantData c, int w, float y, float h,
        double duration, double total, double fraction, DisplayOptions opts)
    {
        if (opts.OverlayLive) { DrawOverlayLine(canvas, c, w, y, h, total, fraction, true, opts); return; }
        DrawTableLine(canvas, c, w, y, h, fraction, opts);
        float mid = y + h / 2;

        double hps = duration > 0 ? c.GrossHealing / duration : 0;
        double share = total > 0 ? 100d * c.GrossHealing / total : 0;
        double ohPct = c.GrossHealing > 0 ? 100d * c.TotalOverhealingDone / c.GrossHealing : 0;

        string[] values = {
            hps.ToString("N0"),
            $"{share:F1}%",
            FormatNumber(c.GrossHealing, w),
            FormatNumber(c.EffectiveHealing, w),
            FormatNumber(c.TotalOverhealingDone, w),
            $"{ohPct:F1}%"
        };
        DrawCells(canvas, values, w, mid, opts);
    }

    internal readonly List<(float X, float Y, float[] Widths, int Index)> Dividers = new();
    private float[] _damageWidths = Array.Empty<float>(), _healWidths = Array.Empty<float>();
    private static float TableStart(DisplayOptions opts) => LeftPad + (opts.ShowJobIcon ? 22 : 0);

    private static float[] Layout(int count, float available, DisplayOptions opts)
    {
        int[] defaults = count switch
        {
            8 => [6, 19, 13, 13, 9, 10, 7, 8, 10, 5],
            7 => [6, 19, 12, 13, 10, 13, 8, 12, 7],
            _ => [6, 19, 12, 11, 14, 14, 13, 11]
        };
        float[]? saved = null;
        opts.Colors?.TableWidths.TryGetValue(count, out saved);
        return ColumnWidths.Fit(available, saved, defaults);
    }

    private void DrawTableHeader(SKCanvas canvas, float mid, int w, DisplayOptions opts, bool heal, string group = "")
    {
        var widths = heal ? _healWidths : _damageWidths;
        float x = TableStart(opts);
        Draw(canvas, "#", x, mid, opts.TableFont, true, TextMuted, Align.Left);
        Draw(canvas, heal ? "회복량" : opts.OverlayLive ? "이름" : group, x + widths[0] + 2, mid, opts.TableFont, true, TextPrim, Align.Left, widths[1] - 4);
        for (int i = 0; i < widths.Length - 1; i++)
        {
            x += widths[i];
            Dividers.Add((x, mid - GroupH / 2, widths, i));
            _p.Style = SKPaintStyle.Fill;
            _p.Color = new SKColor(200, 210, 225, 100);
            canvas.DrawRect(x, mid - 7, 1, 14, _p);
        }
        DrawCells(canvas, heal ? (opts.OverlayLive ? OverlayHealColumns : HealingColumns)
            : (opts.OverlayLive ? OverlayColumns : Columns), w, mid, opts);
    }

    private void PaintBar(SKCanvas canvas, SKRect bar, SKColor color, bool rounded, DisplayOptions opts)
    {
        if (bar.Width <= 0 || bar.Height <= 0) return;
        _p.Style = SKPaintStyle.Fill;
        _p.Color = color;
        _p.Shader = null;

        int strength = opts.Colors is { BarGradient: true } cfg ? Math.Clamp(cfg.GradientStrength, 0, 100) : 0;
        SKShader? shader = null;
        if (strength > 0)
        {
            var dark = new SKColor(
                (byte)(color.Red * (1 - strength / 100f)),
                (byte)(color.Green * (1 - strength / 100f)),
                (byte)(color.Blue * (1 - strength / 100f)),
                color.Alpha);
            _p.Color = SKColors.White;
            shader = SKShader.CreateLinearGradient(
                new SKPoint(bar.Left, bar.Top), new SKPoint(bar.Right, bar.Top),
                new[] { dark, color }, SKShaderTileMode.Clamp);
        }

        using (shader)
        {
            _p.Shader = shader;
            try
            {
                if (rounded) canvas.DrawRoundRect(bar, BarR, BarR, _p);
                else canvas.DrawRect(bar, _p);
            }
            finally { _p.Shader = null; }
        }
    }

    private void DrawTableLine(SKCanvas canvas, CombatantData c, int w, float y, float h,
        double fraction, DisplayOptions opts)
    {
        float right = w - opts.ScrollbarW - RightPad, mid = y + h / 2;
        _p.Style = SKPaintStyle.Fill;
        _p.Shader = null;

        var bar = SKRect.Create(0, y + 1, right * (float)Math.Clamp(fraction, 0, 1), h - 2);
        PaintBar(canvas, bar, ResolveColor(c, opts), opts.OverlayLive, opts);
        float x = LeftPad;
        if (opts.ShowJobIcon)
        {
            var icon = GetJobIcon(c.ClassJobId);
            _p.Color = SKColors.White;
            if (icon != null) canvas.DrawImage(icon, SKRect.Create(x, mid - 9, 18, 18), _p);
            x += 22;
        }
        string name = c.DisplayName(opts.ShowPlayerServer, !opts.ShowFullName);
        int rank = opts.HealingRank > 0 ? opts.HealingRank : c.DisplayRank;
        var widths = opts.HealingRank > 0 ? _healWidths : _damageWidths;
        if (rank > 0) Draw(canvas, rank.ToString(), x, mid, Math.Min(opts.TableFont, widths[0] * 0.72f),
            true, TextPrim, Align.Left, widths[0] - 2);
        Draw(canvas, name, x + widths[0] + 2, mid, opts.TableFont, true,
            TextPrim, Align.Left, widths[1] - 4);
    }

    private void DrawCells(SKCanvas canvas, string[] values, int w, float mid, DisplayOptions opts)
    {
        var widths = values.Length == 6 ? _healWidths : _damageWidths;
        float x = TableStart(opts) + widths[0] + widths[1];
        using var font = Font(opts.TableFont, true);
        for (int i = 0; i < values.Length; i++)
        {
            float cell = widths[i + 2];
            x += cell;
            float measured = font.MeasureText(values[i]);
            float size = opts.TableFont * Math.Min(1f, (cell - 6) / Math.Max(1f, measured));
            Draw(canvas, values[i], x - 3, mid, size, true, TextPrim, Align.Right);
        }
    }

    private static string FormatNumber(long value, int width)
    {
        if (width < 650)
        {
            if (value >= 1_000_000) return $"{value / 1_000_000.0:F1}M";
            if (value >= 1_000) return $"{value / 1_000.0:F0}K";
        }
        return value.ToString("N0");
    }

    private void DrawCompactHeader(SKCanvas canvas, CombatSession? session, int w, double dur, DisplayOptions opts)
    {
        int fontSize = Math.Clamp(opts.TableFont, 10, 18);
        float xRight = w - (opts.ShowTitleBar ? 26 : 0);
        float xLeft = 8;
        float mid = TitleBarH / 2f;

        if (opts.ShowTitleBar) Draw(canvas, "X", w - 11, mid, 13, true, TextPrim, Align.Center);
        string zoneStr = opts.LocalizedZone is { } title && title.Any(ch => ch >= '가' && ch <= '힣') ? title : session?.ZoneName ?? "전투 대기";
        if (!opts.ShowEncounterTotal || session is null)
        {
            Draw(canvas, session == null ? "전투 대기" : zoneStr, xLeft, mid, fontSize, false, TextPrim, Align.Left, xRight - xLeft);
            return;
        }

        string timeStr = session.IsSummary ? $"합산 {session.PullCount}회 {session.FormattedDuration}" : session.FormattedDuration;

        double totalDmg = 0, totalHeal = 0;
        foreach (var c in session.Combatants.Values)
            if (c.Type == CombatantType.PartyMember)
            {
                totalDmg += c.TotalDamageDealt;
                totalHeal += c.GrossHealing;
            }
        string dpsStr = session.OverlayDps?.ToString("N0") ?? (dur > 0 ? $"{totalDmg / dur:N0}" : "0");
        string hpsStr = session.OverlayHps?.ToString("N0") ?? (dur > 0 ? $"{totalHeal / dur:N0}" : "0");

        using var font = Font(fontSize, true);
        float wTime = font.MeasureText(timeStr);
        string totals = $"DPS {dpsStr}   HPS {hpsStr}";
        bool showRank = !opts.OverlayLive && opts.PlayerRank.Self > 0;
        if (showRank) totals += $"   내 순위 {opts.PlayerRank.Self}/{opts.PlayerRank.Count}";
        float statsWidth = Math.Min(font.MeasureText(totals), (xRight - xLeft) * (showRank ? 0.65f : 0.51f));
        float statsSize = fontSize * statsWidth / Math.Max(1f, font.MeasureText(totals));
        float clockWidth = Math.Min(wTime, (xRight - xLeft) * 0.24f);
        Draw(canvas, timeStr, xLeft, mid, fontSize * clockWidth / Math.Max(1f, wTime), true, opts.OverlayLive ? new SKColor(44, 206, 255) : TextPrim, Align.Left);
        float zoneX = xLeft + clockWidth + 7;
        Draw(canvas, zoneStr, zoneX, mid, fontSize, true, TextPrim, Align.Left, xRight - statsWidth - zoneX - 6);
        Draw(canvas, totals, xRight, mid, statsSize, true, TextPrim, Align.Right);
    }
}
