using System;
using System.Numerics;

using Dalamud.Bindings.ImGui;

namespace DamageMeter.Windows;

/// <summary>
/// Settings popup window. Organized into sections:
/// Display, Bar Colors, Window Style, History.
/// </summary>
public sealed class SettingsWindow : IDisposable
{
    private bool _isVisible;
    public bool IsVisible { get => _isVisible; set => _isVisible = value; }

    private readonly Plugin _plugin;
    private Configuration Config => _plugin.Config;

    public SettingsWindow(Plugin plugin)
    {
        _plugin = plugin;
    }

    public void Draw()
    {
        if (!IsVisible) return;

        ImGui.SetNextWindowSize(new Vector2(440, 520), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowBgAlpha(0.95f);

        if (!ImGui.Begin("피해량 미터기 — 설정###DamageMeterSettings", ref _isVisible))
        {
            ImGui.End();
            return;
        }

        if (ImGui.BeginTabBar("##SettingsTabs"))
        {
            if (ImGui.BeginTabItem("표시"))    { DrawDisplayTab();    ImGui.EndTabItem(); }
            if (ImGui.BeginTabItem("필터"))    { DrawFiltersTab();    ImGui.EndTabItem(); }
            if (ImGui.BeginTabItem("막대 색상")) { DrawColorsTab();     ImGui.EndTabItem(); }
            if (ImGui.BeginTabItem("창"))     { DrawWindowTab();     ImGui.EndTabItem(); }
            if (ImGui.BeginTabItem("기록"))    { DrawHistoryTab();    ImGui.EndTabItem(); }
            if (ImGui.BeginTabItem("집계 방식"))   { DrawAccuracyTab();   ImGui.EndTabItem(); }
            ImGui.EndTabBar();
        }

        ImGui.End();
    }

    // ── Display tab ───────────────────────────────────────────────────────────
    private void DrawDisplayTab()
    {
        ImGui.TextColored(new Vector4(1f, 0.8f, 0.3f, 1f), "이름 표시");
        ImGui.Separator();

        bool combined = Config.CombineFights;
        ImGui.TextUnformatted("전투 집계");
        if (ImGui.RadioButton("개별 전투", !combined)) { Config.CombineFights = false; Save(); }
        ImGui.SameLine();
        if (ImGui.RadioButton("전체 합산", combined)) { Config.CombineFights = true; Save(); }
        ImGui.TextWrapped("합산 중에는 비전투 30초 이내에 시작한 다음 전투를 이어서 집계합니다. 대기 시간은 초당 수치에서 제외합니다.");
        ImGui.TextWrapped("표 제목 사이의 경계선을 끌면 양옆 열의 너비가 바뀝니다.");
        if (ImGui.Button("열 너비 초기화")) { Config.TableWidths.Clear(); Save(); }
        var hideIdle = Config.HideOutOfCombat;
        if (ImGui.Checkbox("비전투 60초 후 미터기 숨기기", ref hideIdle))
        {
            Config.HideOutOfCombat = hideIdle;
            _plugin._mainWindow.IsVisible = true;
            Save();
        }
        ImGui.TextDisabled("전투가 시작되면 자동으로 표시합니다. 직접 선택한 전투 기록은 계속 표시합니다.");
        var table = Config.DamageTable;
        if (ImGui.Checkbox("피해량 및 DPS 가로 표", ref table)) { Config.DamageTable = table; Save(); }
        var healTable = Config.ShowHealingTable;
        if (ImGui.Checkbox("피해량 아래 회복량 표 표시", ref healTable)) { Config.ShowHealingTable = healTable; Save(); }
        if (healTable)
        {
            var tanks = Config.ShowTankHealing;
            var heals = Config.ShowHealerHealing;
            var dps = Config.ShowDpsHealing;
            ImGui.TextUnformatted("회복량 표에 표시할 역할");
            if (ImGui.Checkbox("탱커##heal", ref tanks)) { Config.ShowTankHealing = tanks; Save(); }
            ImGui.SameLine();
            if (ImGui.Checkbox("힐러##heal", ref heals)) { Config.ShowHealerHealing = heals; Save(); }
            ImGui.SameLine();
            if (ImGui.Checkbox("딜러##heal", ref dps)) { Config.ShowDpsHealing = dps; Save(); }
            ImGui.TextWrapped("회복률과 상단 HPS는 표시 여부와 관계없이 파티 전체 기준입니다.");
        }
        var font = Config.TableFont;
        if (ImGui.SliderInt("표 글자 크기", ref font, 10, 18)) { Config.TableFont = font; Save(); }
        ImGui.TextWrapped("창 잠금을 풀고 가장자리를 끌어 너비를 조절하세요. 표의 HPS는 초과 회복을 포함한 총 회복량 기준입니다.");
        var raid = Config.SortByRaidDps;
        if (ImGui.Checkbox("파티를 추정 rDPS 순으로 정렬", ref raid)) { Config.SortByRaidDps = raid; Save(); }
        ImGui.TextWrapped("피해율은 그룹 내 비율입니다. 광역 공격은 대상별로 셉니다. ACT 호환 타격 수에는 지속 피해를 포함하고 최대 피해에서는 제외합니다. 추정 rDPS는 파티 시너지를 반영하며 전투 종료 시 재계산합니다. 이전 기록은 —로 표시됩니다.");
        var showFull = Config.ShowFullName;
        if (ImGui.Checkbox("전체 이름 표시", ref showFull))
        {
            Config.ShowFullName = showFull;
            Save();
        }

        using (new DisabledScope(Config.ShowFullName))
        {
            ImGui.SameLine(200);
            ImGui.TextDisabled("(전체 이름 표시 시 비활성화)");
        }

        var initOnly = !Config.ShowFullName;
        if (ImGui.Checkbox("이니셜만 표시 (예: T.M.)", ref initOnly))
        {
            Config.ShowFullName = !initOnly;
            Save();
        }

        var showSvr = Config.ShowPlayerServer;
        if (ImGui.Checkbox("이름 뒤에 @서버 표시", ref showSvr))
        {
            Config.ShowPlayerServer = showSvr;
            Save();
        }

        var showIcon = Config.ShowJobIcon;
        if (ImGui.Checkbox("직업 아이콘 표시", ref showIcon))
        {
            Config.ShowJobIcon = showIcon;
            Save();
        }

        var showOverheal = Config.ShowOverhealOnHealingBar;
        if (ImGui.Checkbox("회복 막대에 초과 회복량 표시", ref showOverheal))
        {
            Config.ShowOverhealOnHealingBar = showOverheal;
            Save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("회복량과 HPS 막대에서 초록색은 유효 회복량, 노란색은 초과 회복량입니다.");

        ImGui.Spacing();
        ImGui.TextColored(new Vector4(1f, 0.8f, 0.3f, 1f), "수치");
        ImGui.Separator();

        var showVal = Config.ShowFullValues;
        if (ImGui.Checkbox("숫자 생략 없이 표시", ref showVal))
        {
            Config.ShowFullValues = showVal;
            Save();
        }

        var showPct = Config.ShowPercentage;
        if (ImGui.Checkbox("그룹 합계 대비 비율 표시", ref showPct))
        {
            Config.ShowPercentage = showPct;
            Save();
        }

        ImGui.Spacing();
        ImGui.TextColored(new Vector4(1f, 0.8f, 0.3f, 1f), "행");
        ImGui.Separator();

        var rowH = Config.RowHeight;
        ImGui.SetNextItemWidth(200);
        if (ImGui.SliderFloat("행 높이 (px)", ref rowH, 16f, 40f))
        {
            Config.RowHeight = rowH;
            Save();
        }
    }

    // ── Filters tab ───────────────────────────────────────────────────────────
    private void DrawFiltersTab()
    {
        ImGui.TextColored(new Vector4(1f, 0.8f, 0.3f, 1f), "그룹");
        ImGui.Separator();

        var showEnemy = Config.ShowEnemyGroup;
        if (ImGui.Checkbox("적 그룹 표시", ref showEnemy))
        {
            Config.ShowEnemyGroup = showEnemy;
            Save();
        }

        var showFriendly = Config.ShowFriendlyGroup;
        if (ImGui.Checkbox("파티 외 아군 그룹 표시", ref showFriendly))
        {
            Config.ShowFriendlyGroup = showFriendly;
            Save();
        }

        var showGroupHeaders = Config.ShowGroupHeaders;
        if (ImGui.Checkbox("그룹 접기 및 펼치기 표시", ref showGroupHeaders))
        {
            Config.ShowGroupHeaders = showGroupHeaders;
            Save();
        }

        ImGui.Spacing();
        ImGui.TextColored(new Vector4(1f, 0.8f, 0.3f, 1f), "머리글");
        ImGui.Separator();

        var showTitleBar = Config.ShowTitleBar;
        if (ImGui.Checkbox("제목 표시줄 보기", ref showTitleBar))
        {
            Config.ShowTitleBar = showTitleBar;
            Save();
        }

        var showTotal = Config.ShowEncounterTotal;
        if (ImGui.Checkbox("전투 머리글에 합계 표시", ref showTotal))
        {
            Config.ShowEncounterTotal = showTotal;
            Save();
        }
    }

    // ── Colors tab ────────────────────────────────────────────────────────────
    private static readonly (string Name, byte Id)[] Jobs =
    {
        ("나이트",19), ("전사",21), ("암흑기사",32), ("건브레이커",37),
        ("백마도사",24), ("학자",28), ("점성술사",33), ("현자",40),
        ("몽크",20), ("용기사",22), ("닌자",30), ("사무라이",34), ("리퍼",39), ("바이퍼",41),
        ("음유시인",23), ("기공사",31), ("무도가",38), ("흑마도사",25),
        ("소환사",27), ("적마도사",35), ("픽토맨서",42), ("청마도사",36)
    };

    private void DrawColorsTab()
    {
        const ImGuiColorEditFlags flags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar;
        ImGui.TextWrapped("내 캐릭터 전용 색상을 켜면 직업 색상보다 우선합니다.");
        var gradient = Config.BarGradient;
        if (ImGui.Checkbox("막대 그라데이션", ref gradient)) { Config.BarGradient = gradient; Save(); }
        if (gradient)
        {
            var strength = Config.GradientStrength;
            ImGui.SetNextItemWidth(180);
            if (ImGui.SliderInt("왼쪽 어둡게 (%)", ref strength, 0, 100))
            { Config.GradientStrength = Math.Clamp(strength, 0, 100); Save(); }
        }
        var selfCol = ImGui.ColorConvertU32ToFloat4(Config.SelfColor);
        var selfEdited = ImGui.ColorEdit4("내 캐릭터", ref selfCol, flags);
        if (selfEdited)
        {
            Config.SelfColor = ImGui.ColorConvertFloat4ToU32(selfCol);
            Save();
        }

        var useSelf = Config.UseSelfColor;
        if (ImGui.Checkbox("내 캐릭터 전용 색상 사용", ref useSelf))
        {
            Config.UseSelfColor = useSelf;
            Save();
        }

        ImGui.Separator();
        if (ImGui.BeginTable("JobColors", 3, ImGuiTableFlags.RowBg))
        {
            foreach (var (name, job) in Jobs)
            {
                ImGui.TableNextColumn();
                var current = Config.JobColors.TryGetValue(job, out var c) ? c : MeterCanvas.DefaultJobColor(job);
                var col = ImGui.ColorConvertU32ToFloat4(current);
                if (ImGui.ColorEdit4($"{name}##JobColor{job}", ref col, flags))
                {
                    Config.JobColors[job] = ImGui.ColorConvertFloat4ToU32(col);
                    Save();
                }
            }
            ImGui.EndTable();
        }
        if (ImGui.Button("모든 색상 초기화"))
        {
            Config.JobColors.Clear();
            Config.BarGradient = false;
            Config.GradientStrength = 45;
            Config.UseSelfColor = false;
            Config.SelfColor = Configuration.DefaultSelfColor;
            Save();
        }
    }

    // ── Window tab ────────────────────────────────────────────────────────────
    private void DrawWindowTab()
    {
        ImGui.TextColored(new Vector4(1f, 0.8f, 0.3f, 1f), "모양");
        ImGui.Separator();

        foreach (WindowStyle style in Enum.GetValues<WindowStyle>())
        {
            var selected = Config.Style == style;
            if (ImGui.RadioButton(style switch { WindowStyle.Classic => "고전", WindowStyle.Minimal => "간결", WindowStyle.Modern => "현대", _ => style.ToString() }, selected))
            {
                Config.Style = style;
                Save();
            }
        }

        ImGui.Spacing();
        ImGui.TextColored(new Vector4(1f, 0.8f, 0.3f, 1f), "동작");
        ImGui.Separator();

        var locked = Config.LockWindow;
        if (ImGui.Checkbox("창 잠금 (이동 및 크기 조절 방지)", ref locked))
        {
            Config.LockWindow = locked;
            Save();
        }

        var opacity = Config.Opacity;
        ImGui.SetNextItemWidth(200);
        if (ImGui.SliderFloat("불투명도", ref opacity, 0.2f, 1f))
        {
            Config.Opacity = opacity;
            Save();
        }
    }

    // ── History tab ───────────────────────────────────────────────────────────
    private void DrawAccuracyTab()
    {
        ImGui.TextWrapped(
            "대상 하나에 지속 피해나 지속 회복 효과가 여러 개 있으면 서버는 보통 합계만 전송합니다. " +
            "합계 배분 방식을 선택하세요. 직접 공격은 두 방식에서 동일합니다.");
        ImGui.Spacing();

        bool live = Config.OverlayEnabled;
        if (ImGui.Checkbox("ACT / IINACT 실시간 연동", ref live))
        {
            Config.OverlayEnabled = live;
            if (live) _plugin._historyWindow.ClearPin();
            Save();
        }
        int port = Config.OverlayPort;
        ImGui.SetNextItemWidth(150);
        if (ImGui.InputInt("로컬 서버 포트", ref port) && port is > 0 and <= 65535)
        { Config.OverlayPort = port; Save(); }
        ImGui.TextWrapped($"127.0.0.1:{Config.OverlayPort}/ws · {_plugin.Feed.Status}");
        ImGui.TextWrapped("ACT의 OverlayPlugin WSServer 또는 IINACT에서 로컬 서버를 켜세요. 실시간 표는 소환수를 합산하며 추정 rDPS는 실시간 DPS에 자체 파티 시너지 보정을 반영합니다. 기록이 맞지 않으면 —로 표시합니다.");
        ImGui.Separator();
        var mode = (int)Config.DataMode;
        if (ImGui.RadioButton("DamageMeter - 서버 수치 기준", ref mode, (int)DataMode.DamageMeter))
        { Config.DataMode = DataMode.DamageMeter; Save(); }
        ImGui.Indent();
        ImGui.TextDisabled("대상에게 적용된 지속 피해 효과에 합산 수치를 배분합니다. 총합은 서버에서 처리한 피해량과 일치합니다.");
        ImGui.Unindent();
        ImGui.Spacing();

        if (ImGui.RadioButton("자체 집계 - ACT 지속 피해 추정 방식", ref mode, (int)DataMode.Act))
        { Config.DataMode = DataMode.Act; Save(); }
        ImGui.Indent();
        ImGui.TextDisabled("ACT의 지속 피해 및 회복 추정 방식(FFXIV_ACT_Plugin 3.0.3.7)을 사용합니다.");
        ImGui.TextDisabled("ACT의 추정값 합계는 서버에서 처리한 실제 수치와 다를 수 있습니다.");
        ImGui.Unindent();
        ImGui.Spacing();

        if (_plugin.Tracker.ActError is { } err)
            ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), $"ACT 호환 모드를 사용할 수 없습니다. {err}");
        ImGui.TextColored(new Vector4(0.7f, 0.7f, 0.7f, 1f),
            "전투마다 두 방식으로 기록하므로 전환하면 이전 전투에도 적용됩니다. " +
            "(0.4.0 이전 기록은 DamageMeter 수치만 제공합니다.)");
    }

    private void DrawHistoryTab()
    {
        ImGui.TextWrapped(
            "아래에 지정한 개수만큼 최근 전투를 자동 저장합니다. " +
            "한도에 도달하면 가장 오래된 전투부터 삭제합니다. 직접 저장한 전투는 유지됩니다.");
        ImGui.Spacing();

        var split = Config.SplitOnDamageGap;
        if (ImGui.Checkbox("일정 시간 피해가 없으면 전투 분리", ref split)) { Config.SplitOnDamageGap = split; Save(); }
        var gap = Config.DamageGapSeconds;
        ImGui.SetNextItemWidth(150);
        if (ImGui.SliderInt("피해가 없을 때 전투 분리 (초)", ref gap, 0, 300))
        {
            Config.DamageGapSeconds = gap;
            Save();
        }
        ImGui.TextWrapped("파티가 피해를 주거나 받지 않으면 마지막 타격에서 전투를 끝냅니다. 회복은 제외합니다. 0으로 설정하면 이 기능을 끕니다.");
        var maxH = Config.MaxTempHistory;
        ImGui.SetNextItemWidth(150);
        if (ImGui.SliderInt("최근 전투 보관 한도", ref maxH, 1, 50))
        {
            Config.MaxTempHistory = maxH;
            Save();
        }

        var keepLogs = Config.CombatLogKeep;
        ImGui.SetNextItemWidth(150);
        if (ImGui.SliderInt("전투 로그 보관 개수", ref keepLogs, 1, 50))
        {
            Config.CombatLogKeep = keepLogs;
            Save();
        }
        ImGui.TextDisabled("오래된 전투 로그는 삭제됩니다. 기록에서 로그 보관을 선택하거나 전투를 저장하면 계속 보관됩니다.");

        ImGui.Spacing();
        ImGui.TextColored(new Vector4(0.7f, 0.7f, 0.7f, 1f),
            $"보관 중인 최근 전투 {_plugin.Tracker.Store.TempSessions.Count}개, " +
            $"직접 저장한 전투 {_plugin.Tracker.Store.SavedSessions.Count}개");

        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Button,        new Vector4(0.6f, 0.1f, 0.1f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.8f, 0.2f, 0.2f, 1f));
        if (ImGui.Button("최근 전투 모두 삭제"))
        {
            _plugin.Tracker.Store.TempSessions.Clear();
            _plugin.Tracker.SaveStore();
        }
        ImGui.PopStyleColor(2);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────
    private void Save() => _plugin.SaveConfig();

    public void Dispose() { }

    // Simple RAII helper for disabled state
    private readonly struct DisabledScope : IDisposable
    {
        private readonly bool _wasDisabled;
        public DisabledScope(bool disable)
        {
            _wasDisabled = disable;
            if (disable) ImGui.BeginDisabled();
        }
        public void Dispose() { if (_wasDisabled) ImGui.EndDisabled(); }
    }
}
