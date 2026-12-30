using System;
using System.Collections.Generic;
using System.Numerics;

using Dalamud.Bindings.ImGui;

namespace DamageMeter.Windows;

/// <summary>
/// Displays past combat sessions (temporary and saved).
/// Lets the user load a session into the main meter view,
/// manually save a temp session, or delete it.
/// </summary>
public sealed class HistoryWindow : IDisposable
{
    private bool _isVisible;
    public bool IsVisible { get => _isVisible; set => _isVisible = value; }

    private readonly Plugin _plugin;
    private Configuration Config  => _plugin.Config;
    private CombatTracker Tracker => _plugin.Tracker;

    /// <summary>If set, the main window will display this session instead of the active one.</summary>
    public CombatSession? PinnedSession { get; private set; }

    /// <summary>External clear — used by MainWindow's "Live" button and by the CombatTracker
    /// when a new session starts, so the user automatically returns to live data the moment
    /// they re-enter combat.</summary>
    public void ClearPin() => PinnedSession = null;

    private int _selectedIndex = -1;
    private bool _showTemp  = true;
    private bool _showSaved = true;

    public HistoryWindow(Plugin plugin)
    {
        _plugin = plugin;
    }

    public void Draw()
    {
        if (!IsVisible) return;

        ImGui.SetNextWindowSize(new Vector2(440, 400), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowBgAlpha(Config.Opacity);

        if (!ImGui.Begin("피해량 미터기 — 기록###DamageMeterHistory", ref _isVisible))
        {
            ImGui.End();
            return;
        }

        DrawHeader();
        ImGui.Separator();
        DrawSessionList();

        ImGui.End();
    }

    // ── Header ────────────────────────────────────────────────────────────────
    private void DrawHeader()
    {
        var active = Tracker.ActiveSession;
        if (active != null)
        {
            if (Tracker.IsLogKept(active))
                ImGui.TextDisabled("현재 전투의 로그를 보관합니다.");
            else if (ImGui.SmallButton("현재 전투 로그 보관"))
                Tracker.KeepLog(active);
        }

        ImGui.Checkbox("최근 전투", ref _showTemp);
        ImGui.SameLine();
        ImGui.Checkbox("저장한 전투", ref _showSaved);
        ImGui.SameLine();

        if (PinnedSession != null)
        {
            ImGui.SameLine();
            ImGui.TextColored(new Vector4(1f, 0.8f, 0.2f, 1f), $"확인 중: {PinnedSession.Id}");
            ImGui.SameLine();
            if (ImGui.SmallButton("고정 해제"))
                PinnedSession = null;
        }
    }

    // ── Session list ──────────────────────────────────────────────────────────
    private void DrawSessionList()
    {
        if (ImGui.BeginChild("##SessionList", new Vector2(0, -1), false))
        {
            int idx = 0;

            if (_showSaved && Tracker.Store.SavedSessions.Count > 0)
            {
                ImGui.TextColored(new Vector4(1f, 0.8f, 0.3f, 1f), "★ 저장됨");
                ImGui.Separator();
                DrawSessions(Tracker.Store.SavedSessions, ref idx, true);
                ImGui.Spacing();
            }

            if (_showTemp && Tracker.Store.TempSessions.Count > 0)
            {
                ImGui.TextColored(new Vector4(0.7f, 0.7f, 0.7f, 1f),
                    $"최근 전투 (최대 {Config.MaxTempHistory}개)");
                ImGui.Separator();
                DrawSessions(Tracker.Store.TempSessions, ref idx, false);
            }

            if (Tracker.Store.TempSessions.Count == 0 && Tracker.Store.SavedSessions.Count == 0)
                ImGui.TextDisabled("기록된 전투가 없습니다.");
        }
        ImGui.EndChild();
    }

    private void DrawSessions(List<CombatSession> sessions, ref int idx, bool isSaved)
    {
        // Draw newest first
        for (int i = sessions.Count - 1; i >= 0; i--)
        {
            var s        = sessions[i];
            var selected = _selectedIndex == idx;
            var label    = s.IsSummary
                ? $"Σ {s.ZoneName}  [{s.FormattedDuration}]  {s.PullCount}회  {s.StartTime.ToLocalTime():HH:mm}##sess_{idx}"
                : $"{s.ZoneName}  [{s.FormattedDuration}]  {s.StartTime.ToLocalTime():HH:mm}##sess_{idx}";

            if (s.IsSummary)
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1f, 0.85f, 0.3f, 1f));

            if (ImGui.Selectable(label, selected))
                _selectedIndex = idx;

            if (s.IsSummary)
                ImGui.PopStyleColor();

            if (ImGui.IsItemHovered())
            {
                ImGui.BeginTooltip();
                ImGui.Text($"지역: {s.ZoneName}");
                ImGui.Text($"시작: {s.StartTime.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
                ImGui.Text($"전투 시간: {s.FormattedDuration}");
                ImGui.Text($"참가자: {s.Combatants.Count}명");
                ImGui.EndTooltip();
            }

            if (selected)
            {
                ImGui.Indent(8f);

                if (ImGui.SmallButton($"보기##v_{idx}"))
                {
                    PinnedSession = s;
                    _plugin._mainWindow.IsVisible = true;
                }

                if (!isSaved)
                {
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"저장##save_{idx}"))
                    {
                        Tracker.SaveSession(s);
                        _selectedIndex = -1;
                    }
                }

                // Replay log retention: only the newest few are kept unless kept here.
                if (Tracker.IsLogKept(s))
                {
                    ImGui.SameLine();
                    ImGui.TextDisabled("로그 보관 중");
                }
                else if (Tracker.HasLog(s))
                {
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"로그 보관##keeplog_{idx}"))
                        Tracker.KeepLog(s);
                }

                ImGui.SameLine();
                ImGui.PushStyleColor(ImGuiCol.Button,        new Vector4(0.6f, 0.1f, 0.1f, 1f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.8f, 0.2f, 0.2f, 1f));
                bool deleted = ImGui.SmallButton($"삭제##del_{idx}");
                ImGui.PopStyleColor(2);

                ImGui.Unindent(8f);

                if (deleted)
                {
                    if (PinnedSession == s) PinnedSession = null;
                    Tracker.DeleteSession(s);
                    _selectedIndex = -1;
                    break; // list modified — exit loop
                }
            }

            idx++;
        }
    }

    public void Dispose() { }
}
