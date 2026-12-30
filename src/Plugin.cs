using System;
using System.Linq;
using Dalamud.Interface;
using Dalamud.Bindings.ImGui;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

using DamageMeter.Windows;

namespace DamageMeter;

public sealed class Plugin : IDalamudPlugin
{
    // ── Injected services ─────────────────────────────────────────────────────
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static IPluginLog              Log             { get; private set; } = null!;
    [PluginService] internal static ICommandManager         CommandManager  { get; private set; } = null!;
    [PluginService] internal static IChatGui                ChatGui         { get; private set; } = null!;
    [PluginService] internal static IClientState            ClientState     { get; private set; } = null!;
    [PluginService] internal static IObjectTable            ObjectTable     { get; private set; } = null!;
    [PluginService] internal static ICondition              Condition       { get; private set; } = null!;
    [PluginService] internal static IFramework              Framework       { get; private set; } = null!;
    [PluginService] internal static IDataManager            DataManager     { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider    GameInterop     { get; private set; } = null!;
    [PluginService] internal static ITextureProvider        TextureProvider { get; private set; } = null!;
    [PluginService] internal static IPartyList              PartyList       { get; private set; } = null!;
    [PluginService] internal static IDutyState              DutyState       { get; private set; } = null!;

    // ── Cross-assembly static accessor (for DamageMeterUmbra) ─────────────────
    public static Plugin? Instance { get; private set; }

    // ── Plugin state ──────────────────────────────────────────────────────────
    internal Configuration Config  { get; }
    public   CombatTracker Tracker { get; private set; } = null!;

    internal readonly OverlayFeed Feed = new();
    internal MainWindow _mainWindow = null!;
    internal HistoryWindow _historyWindow = null!;
    internal SettingsWindow _settingsWindow = null!;
    internal StatusApi _statusApi = null!;
    internal IpcBridge _ipcBridge = null!;

    private const string CmdMain     = "/dm";
    private const string CmdHistory  = "/dmhistory";
    private const string CmdSettings = "/dmsettings";

    // ── Constructor ───────────────────────────────────────────────────────────
    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Config.MigrateIfNeeded();

        PluginInterface.ActivePluginsChanged += OnPluginsChanged;
        Framework.Update += OnFrameworkUpdate;

        CommandManager.AddHandler(CmdMain, new Dalamud.Game.Command.CommandInfo(OnMainCommand)
        {
            HelpMessage = "피해량 미터기 창을 열거나 닫습니다."
        });
        CommandManager.AddHandler(CmdHistory, new Dalamud.Game.Command.CommandInfo(OnHistoryCommand)
        {
            HelpMessage = "전투 기록을 엽니다."
        });
        CommandManager.AddHandler(CmdSettings, new Dalamud.Game.Command.CommandInfo(OnSettingsCommand)
        {
            HelpMessage = "피해량 미터기 설정을 엽니다."
        });

        PluginInterface.UiBuilder.Draw          += OnDraw;
        PluginInterface.UiBuilder.OpenMainUi    += OnOpenMainUi;
        PluginInterface.UiBuilder.OpenConfigUi  += OnOpenSettings;

        Log.Info("DamageMeter: Plugin loaded.");
    }

    private void StartMeter()
    {
        var configDir = PluginInterface.GetPluginConfigDirectory();

        Tracker = new CombatTracker(
            GameInterop, Log, Condition, ObjectTable,
            ClientState, Framework, DataManager, PartyList,
            ChatGui, DutyState, Config, configDir);

        _mainWindow     = new MainWindow(this);
        _historyWindow  = new HistoryWindow(this);
        _settingsWindow = new SettingsWindow(this);
        _statusApi      = new StatusApi(this);
        _ipcBridge      = new IpcBridge(this);

        // Clear any history-window pin the moment a fresh combat session starts —
        // the user clearly wants live data once they swing again.
        Tracker.OnSessionStarted += _ => _historyWindow.ClearPin();
    }

    private bool _guideVisible = true;
    private bool _checked;
    private bool _installed;
    private bool _running;
    private volatile bool _refresh = true;
    private long _nextCheck;

    private void OnPluginsChanged(IActivePluginsChangedEventArgs args) => _refresh = true;

    private void OnFrameworkUpdate(IFramework framework)
    {
        long now = Environment.TickCount64;
        if (!_refresh && now < _nextCheck) return;
        _refresh = false;
        _nextCheck = now + 2000;
        var plugins = PluginInterface.InstalledPlugins.Where(p =>
            string.Equals(p.InternalName, "IINACT", StringComparison.OrdinalIgnoreCase)).ToArray();
        _checked = true;
        _installed = plugins.Length > 0;
        bool ready = plugins.Any(p => p.IsLoaded);
        if (_running == ready) return;
        if (ready)
        {
            try { StartMeter(); }
            catch
            {
                StopMeter();
                throw;
            }
            _running = true;
            Instance = this;
            if (_guideShown) _mainWindow.IsVisible = true;
            _guideShown = false;
        }
        else
        {
            StopMeter();
            _guideVisible = true;
        }
    }

    private bool _guideShown;
    private void OnMainCommand(string cmd, string args)
    {
        if (_running) _mainWindow.IsVisible = !_mainWindow.IsVisible;
        else _guideVisible = true;
    }

    private void OnHistoryCommand(string cmd, string args)
    {
        if (_running) _historyWindow.IsVisible = !_historyWindow.IsVisible;
        else _guideVisible = true;
    }

    private void OnSettingsCommand(string cmd, string args)
    {
        if (_running) _settingsWindow.IsVisible = !_settingsWindow.IsVisible;
        else _guideVisible = true;
    }

    private void OnOpenMainUi()
    {
        if (_running) _mainWindow.IsVisible = true;
        else _guideVisible = true;
    }

    private void OnOpenSettings()
    {
        if (_running) _settingsWindow.IsVisible = true;
        else _guideVisible = true;
    }

    private void DrawInstallGuide(bool installed)
    {
        if (!_guideVisible) return;
        _guideShown = true;
        if (ImGui.Begin("피해량 미터기 — IINACT 필요###DamageMeterDependency", ref _guideVisible, ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (!installed)
            {
                ImGui.TextDisabled("미터기를 사용하려면 IINACT를 설치해 주세요.");
                if (ImGui.Button("IINACT 설치"))
                    PluginInterface.OpenPluginInstallerTo(PluginInstallerOpenKind.AllPlugins, "IINACT");
            }
            else
            {
                ImGui.TextDisabled("IINACT가 설치되어 있지만 실행 중이 아니에요. 설치 목록에서 활성화해 주세요.");
                if (ImGui.Button("IINACT 활성화하기"))
                    PluginInterface.OpenPluginInstallerTo(PluginInstallerOpenKind.InstalledPlugins, "IINACT");
            }

            if (!installed)
            {
                ImGui.SameLine();
                if (ImGui.Button("저장소 주소 복사 및 설정 열기"))
                {
                    ImGui.SetClipboardText("https://raw.githubusercontent.com/marzent/IINACT/main/repo.json");
                    PluginInterface.OpenDalamudSettingsTo(SettingsOpenKind.Experimental, "");
                }
                ImGui.TextUnformatted("설치 창에서 IINACT를 찾아 설치 버튼을 눌러 주세요.");
                ImGui.TextDisabled("검색되지 않으면 사용자 지정 저장소에 복사한 주소를 붙여 넣고 추가한 뒤 저장하세요.");
            }
            ImGui.Separator();
            ImGui.TextUnformatted("IINACT가 활성화되면 미터기가 자동으로 시작됩니다.");
        }
        ImGui.End();
    }

    // ── Draw loop ─────────────────────────────────────────────────────────────
    private void OnDraw()
    {
        if (!_running)
        {
            if (_checked) DrawInstallGuide(_installed);
            return;
        }
        Feed.Configure(Config.OverlayEnabled, Config.OverlayPort);
        _mainWindow.Draw();
        _historyWindow.Draw();
        _settingsWindow.Draw();
    }

    // ── Save config ───────────────────────────────────────────────────────────
    internal void SaveConfig() => PluginInterface.SavePluginConfig(Config);

    // ── Dispose ───────────────────────────────────────────────────────────────
    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw         -= OnDraw;
        PluginInterface.UiBuilder.OpenMainUi   -= OnOpenMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= OnOpenSettings;

        CommandManager.RemoveHandler(CmdMain);
        CommandManager.RemoveHandler(CmdHistory);
        CommandManager.RemoveHandler(CmdSettings);

        Framework.Update -= OnFrameworkUpdate;
        PluginInterface.ActivePluginsChanged -= OnPluginsChanged;
        if (_running) StopMeter();
        Log.Info("DamageMeter: Plugin unloaded.");
    }

    private void StopMeter()
    {
        _running = false;
        Instance = null;
        Feed.Dispose();
        _mainWindow?.Dispose();
        _historyWindow?.Dispose();
        _settingsWindow?.Dispose();
        _statusApi?.Dispose();

        _ipcBridge?.Dispose();
        Tracker?.Dispose();
        Tracker = null!;
        _mainWindow = null!;
        _historyWindow = null!;
        _settingsWindow = null!;
        _statusApi = null!;
        _ipcBridge = null!;
    }
}
