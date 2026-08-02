using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using PersonalCombatLog.Core;
using PersonalCombatLog.Plugin.Models;
using PersonalCombatLog.Plugin.Services;
using PersonalCombatLog.Plugin.UI;

namespace PersonalCombatLog.Plugin;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/pclog";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commandManager;
    private readonly IChatGui chatGui;
    private readonly IPluginLog log;
    private readonly PluginConfiguration configuration;
    private readonly PersonalEventStore store;
    private readonly CombatCaptureService capture;
    private readonly CombatLogWindow window;
    private readonly WindowSystem windowSystem = new("PersonalCombatLog");

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IChatGui chatGui,
        IDataManager dataManager,
        IObjectTable objectTable,
        IFramework framework,
        IClientState clientState,
        IGameInteropProvider interop,
        ITextureProvider textureProvider,
        IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.commandManager = commandManager;
        this.chatGui = chatGui;
        this.log = log;

        configuration = pluginInterface.GetPluginConfig() as PluginConfiguration ?? new PluginConfiguration();
        configuration.Initialize(pluginInterface);

        store = new PersonalEventStore(configuration.TickWindowMilliseconds, 5_000);
        var metadata = new MetadataService(dataManager, objectTable);
        capture = new CombatCaptureService(interop, framework, clientState, log, metadata, store, configuration);
        window = new CombatLogWindow(configuration, store, capture, textureProvider, ApplyConfiguration);
        windowSystem.AddWindow(window);

        commandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Öffnet das persönliche Combat-Log. Unterbefehle: clear, status, help.",
        });

        pluginInterface.UiBuilder.Draw += Draw;
        pluginInterface.UiBuilder.OpenMainUi += OpenWindow;
        pluginInterface.UiBuilder.OpenConfigUi += OpenWindow;

        capture.Start();
        if (!capture.IsRunning)
            chatGui.PrintError("[Personal Combat Log] Die Kampfereignis-Erfassung konnte nicht gestartet werden. Details stehen im Dalamud-Log.");
    }

    public void Dispose()
    {
        pluginInterface.UiBuilder.Draw -= Draw;
        pluginInterface.UiBuilder.OpenMainUi -= OpenWindow;
        pluginInterface.UiBuilder.OpenConfigUi -= OpenWindow;
        commandManager.RemoveHandler(Command);
        capture.Dispose();
        windowSystem.RemoveAllWindows();
    }

    private void Draw() => windowSystem.Draw();

    private void OpenWindow() => window.IsOpen = true;

    private void ApplyConfiguration()
    {
        configuration.Save();
        store.SetTickWindowMilliseconds(configuration.TickWindowMilliseconds);
    }

    private void OnCommand(string _, string arguments)
    {
        try
        {
            var value = arguments.Trim();
            switch (value.ToLowerInvariant())
            {
                case "":
                case "open":
                    window.Toggle();
                    break;
                case "clear":
                    store.Clear();
                    chatGui.Print("[Personal Combat Log] Verlauf geleert.");
                    break;
                case "status":
                    chatGui.Print(
                        $"[Personal Combat Log] Erfassung={(capture.IsRunning ? "aktiv" : "gestoppt")}; " +
                        $"Modus={(capture.IsPvPActive ? "PvP" : "PvE")}; " +
                        $"Zeilen={store.Count}; persönliche Ereignisse={capture.CapturedEvents}; " +
                        $"unklare ausgehende Ticks verworfen={capture.IgnoredAmbiguousOutgoingTicks}; " +
                        $"Queue={capture.QueueDepth}, Queue-Drops={capture.DroppedRawInputs}; " +
                        $"Tick-Fenster={store.TickWindowMilliseconds} ms.");
                    break;
                case "help":
                    PrintHelp();
                    break;
                default:
                    PrintHelp(error: true);
                    break;
            }
        }
        catch (Exception exception)
        {
            log.Error(exception, "Personal Combat Log command failed.");
            chatGui.PrintError("[Personal Combat Log] Der Befehl ist fehlgeschlagen. Details stehen im Dalamud-Log.");
        }
    }

    private void PrintHelp(bool error = false)
    {
        const string text = "Benutzung: /pclog [open|clear|status|help]. Ohne Unterbefehl wird das Fenster geöffnet/geschlossen.";
        if (error) chatGui.PrintError($"[Personal Combat Log] {text}");
        else chatGui.Print($"[Personal Combat Log] {text}");
    }
}
