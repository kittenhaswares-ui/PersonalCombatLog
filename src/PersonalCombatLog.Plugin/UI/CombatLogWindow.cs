using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using PersonalCombatLog.Core;
using PersonalCombatLog.Plugin.Models;
using PersonalCombatLog.Plugin.Services;

namespace PersonalCombatLog.Plugin.UI;

internal sealed unsafe class CombatLogWindow : Window
{
    private static readonly Vector4 DamageDoneColor = new(1f, 0.46f, 0.34f, 1f);
    private static readonly Vector4 DamageReceivedColor = new(1f, 0.72f, 0.28f, 1f);
    private static readonly Vector4 HealingDoneColor = new(0.38f, 0.9f, 0.56f, 1f);
    private static readonly Vector4 HealingReceivedColor = new(0.36f, 0.76f, 1f, 1f);

    private readonly PluginConfiguration configuration;
    private readonly PersonalEventStore store;
    private readonly CombatCaptureService capture;
    private readonly ITextureProvider textureProvider;
    private readonly Action applyConfiguration;

    private IReadOnlyList<CombatLogEntryView> cachedEntries = Array.Empty<CombatLogEntryView>();
    private IReadOnlyList<CombatLogEntryView> frozenEntries = Array.Empty<CombatLogEntryView>();
    private long cachedRevision = -1;
    private long selectedEntryId;
    private bool viewPaused;

    public CombatLogWindow(
        PluginConfiguration configuration,
        PersonalEventStore store,
        CombatCaptureService capture,
        ITextureProvider textureProvider,
        Action applyConfiguration)
        : base("Personal Combat Log###PersonalCombatLogMain")
    {
        this.configuration = configuration;
        this.store = store;
        this.capture = capture;
        this.textureProvider = textureProvider;
        this.applyConfiguration = applyConfiguration;

        Size = new Vector2(1_040, 760);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(720, 520),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void Draw()
    {
        RefreshEntries();
        DrawHeader();
        DrawFiltersAndControls();

        var source = viewPaused ? frozenEntries : cachedEntries;
        var visible = source.Where(IsVisible).ToArray();
        DrawLogTable(visible);

        var selected = source.FirstOrDefault(entry => entry.Id == selectedEntryId);
        if (selected != null) DrawDetails(selected);
        else DrawEmptyDetails();
    }

    private void DrawHeader()
    {
        ImGui.TextColored(new Vector4(0.42f, 0.84f, 1f, 1f), "Personal Combat Log");
        ImGui.SameLine();
        if (capture.PvPBlocked)
        {
            ImGui.TextColored(new Vector4(1f, 0.72f, 0.28f, 1f), "● Im PvP deaktiviert");
        }
        else if (capture.IsRunning)
        {
            ImGui.TextColored(new Vector4(0.42f, 0.9f, 0.55f, 1f), "● Erfassung läuft");
        }
        else
        {
            ImGui.TextColored(new Vector4(1f, 0.35f, 0.35f, 1f), "● Erfassung gestoppt");
            if (!string.IsNullOrWhiteSpace(capture.LastError) && ImGui.IsItemHovered())
                ImGui.SetTooltip(capture.LastError);
        }

        ImGui.TextDisabled("Nur Ereignisse von dir/deinen Begleitern oder gegen dich. Kampfverlauf nur im Speicher; keine Netzwerkübertragung.");
    }

    private void DrawFiltersAndControls()
    {
        DrawConfigCheckbox("Schaden verursacht", configuration.ShowDamageDone, value => configuration.ShowDamageDone = value);
        ImGui.SameLine();
        DrawConfigCheckbox("Schaden erhalten", configuration.ShowDamageReceived, value => configuration.ShowDamageReceived = value);
        ImGui.SameLine();
        DrawConfigCheckbox("Heilung gewirkt", configuration.ShowHealingDone, value => configuration.ShowHealingDone = value);
        ImGui.SameLine();
        DrawConfigCheckbox("Heilung erhalten", configuration.ShowHealingReceived, value => configuration.ShowHealingReceived = value);

        DrawConfigCheckbox("Eigene Begleiter mitzählen", configuration.IncludeOwnedEntities, value => configuration.IncludeOwnedEntities = value);
        ImGui.SameLine();
        DrawConfigCheckbox("Status-Erklärungen", configuration.ShowStatusDescriptions, value => configuration.ShowStatusDescriptions = value);

        var window = configuration.TickWindowMilliseconds;
        ImGui.SetNextItemWidth(190);
        if (ImGui.SliderInt(
                "Tick-Fenster (ms)",
                ref window,
                PersonalEventStore.MinimumTickWindowMilliseconds,
                PersonalEventStore.MaximumTickWindowMilliseconds))
        {
            configuration.TickWindowMilliseconds = window;
        }
        if (ImGui.IsItemDeactivatedAfterEdit()) applyConfiguration();

        ImGui.SameLine();
        if (ImGui.Button(viewPaused ? "Ansicht fortsetzen" : "Ansicht anhalten"))
        {
            viewPaused = !viewPaused;
            if (viewPaused) frozenEntries = cachedEntries.ToArray();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Hält nur die Ansicht an. Die Erfassung läuft im Hintergrund weiter.");

        ImGui.SameLine();
        if (ImGui.Button("Leeren"))
        {
            store.Clear();
            selectedEntryId = 0;
            frozenEntries = Array.Empty<CombatLogEntryView>();
            cachedRevision = -1;
        }

        ImGui.SameLine();
        ImGui.TextDisabled($"{store.Count:N0} Zeilen · {capture.CapturedEvents:N0} Ereignisse · Queue {capture.QueueDepth}");
        if (capture.IgnoredAmbiguousOutgoingTicks > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(
                new Vector4(1f, 0.72f, 0.28f, 1f),
                $"· {capture.IgnoredAmbiguousOutgoingTicks:N0} unklare Done-Ticks ausgelassen");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("FFXIV meldet viele periodische Werte nur als Ziel-Gesamtsumme. Auch wenn du als mögliche Quelle gemeldet wirst, schätzt Personal Combat Log deinen Anteil nicht.");
        }
        ImGui.Separator();
    }

    private void DrawLogTable(IReadOnlyList<CombatLogEntryView> entries)
    {
        var available = ImGui.GetContentRegionAvail();
        var tableHeight = Math.Max(220f, available.Y * 0.56f);
        const ImGuiTableFlags flags =
            ImGuiTableFlags.RowBg |
            ImGuiTableFlags.BordersInnerH |
            ImGuiTableFlags.BordersOuter |
            ImGuiTableFlags.Resizable |
            ImGuiTableFlags.ScrollY |
            ImGuiTableFlags.SizingStretchProp;

        if (!ImGui.BeginTable("##personal-combat-events", 6, flags, new Vector2(0, tableHeight))) return;

        ImGui.TableSetupColumn("Zeit", ImGuiTableColumnFlags.WidthFixed, 88);
        ImGui.TableSetupColumn("Icon", ImGuiTableColumnFlags.WidthFixed, 38);
        ImGui.TableSetupColumn("Kategorie", ImGuiTableColumnFlags.WidthFixed, 160);
        ImGui.TableSetupColumn("Effekt", ImGuiTableColumnFlags.WidthStretch, 1.1f);
        ImGui.TableSetupColumn("Quelle → Ziel", ImGuiTableColumnFlags.WidthStretch, 1.25f);
        ImGui.TableSetupColumn("Wert", ImGuiTableColumnFlags.WidthFixed, 105);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();

        var clipper = new ImGuiListClipperPtr(ImGuiNative.ImGuiListClipper());
        try
        {
            clipper.Begin(entries.Count, 48f);
            while (clipper.Step())
            {
                for (var index = clipper.DisplayStart; index < clipper.DisplayEnd; index++)
                    DrawLogRow(entries[index]);
            }
        }
        finally
        {
            clipper.Destroy();
            ImGui.EndTable();
        }
    }

    private void DrawLogRow(CombatLogEntryView entry)
    {
        ImGui.TableNextRow(ImGuiTableRowFlags.None, 48f);

        ImGui.TableSetColumnIndex(0);
        ImGui.TextUnformatted(entry.OccurredAt.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.CurrentCulture));

        ImGui.TableSetColumnIndex(1);
        DrawGameIcon(entry.EffectIconId, new Vector2(26, 26), ShortKind(entry));

        ImGui.TableSetColumnIndex(2);
        ImGui.TextColored(CategoryColor(entry), DirectionLabel(entry));

        ImGui.TableSetColumnIndex(3);
        if (ImGui.Selectable(
                $"{entry.EffectName}##combat-entry-{entry.Id}",
                selectedEntryId == entry.Id,
                ImGuiSelectableFlags.SpanAllColumns))
        {
            selectedEntryId = entry.Id;
        }
        if (entry.Periodicity == CombatPeriodicity.Periodic)
        {
            ImGui.TextDisabled($"{entry.TickCount} Ticks · {TargetCountLabel(entry)}");
        }
        else if (entry.Flags != CombatEventFlags.None)
        {
            ImGui.TextDisabled(FlagLabel(entry.Flags));
        }

        ImGui.TableSetColumnIndex(4);
        ImGui.TextUnformatted(RouteLabel(entry));

        ImGui.TableSetColumnIndex(5);
        var amount = entry.Overflowed
            ? $">= {ulong.MaxValue:N0}"
            : entry.TotalAmount.ToString("N0", CultureInfo.CurrentCulture);
        ImGui.TextColored(CategoryColor(entry), amount);
    }

    private void DrawDetails(CombatLogEntryView entry)
    {
        ImGui.Separator();
        ImGui.BeginChild("##combat-entry-details", Vector2.Zero, false, ImGuiWindowFlags.AlwaysVerticalScrollbar);
        try
        {
            ImGui.TextColored(CategoryColor(entry), $"{DirectionLabel(entry)} · {entry.TotalAmount:N0}");
            ImGui.SameLine();
            ImGui.TextUnformatted(entry.EffectName);
            ImGui.TextDisabled($"{entry.Source.Name} → {entry.Target.Name} · ID {entry.EffectId}");

            if (entry.Flags != CombatEventFlags.None)
                ImGui.TextUnformatted($"Merkmale: {FlagLabel(entry.Flags)}");

            if (entry.Periodicity == CombatPeriodicity.Periodic)
                DrawPeriodicBreakdown(entry);

            ImGui.Spacing();
            ImGui.TextUnformatted("Auf dir aktive Buffs/Debuffs");
            ImGui.TextDisabled("Best-effort-Kontext beim nächsten Framework-Update; er beweist keine Kausalität.");
            if (entry.PlayerStatusPresence.Count == 0)
            {
                ImGui.TextDisabled("Keine sichtbaren Status-Effekte erfasst.");
                return;
            }

            DrawStatusGroup(entry, StatusDisposition.Buff, "Buffs");
            DrawStatusGroup(entry, StatusDisposition.Debuff, "Debuffs");
            DrawStatusGroup(entry, StatusDisposition.Other, "Weitere Status");
        }
        finally
        {
            ImGui.EndChild();
        }
    }

    private void DrawPeriodicBreakdown(CombatLogEntryView entry)
    {
        ImGui.TextUnformatted($"Gebündelt: {entry.TickCount} Ticks auf {TargetCountLabel(entry)}");
        if (entry.Breakdowns.Count <= 1) return;

        if (!ImGui.TreeNode($"Aufschlüsselung ({entry.Breakdowns.Count} Effekte)##breakdown-{entry.Id}")) return;
        foreach (var breakdown in entry.Breakdowns)
        {
            DrawGameIcon(breakdown.IconId, new Vector2(20, 20), entry.Kind == CombatValueKind.Damage ? "D" : "H");
            ImGui.SameLine();
            ImGui.TextUnformatted(
                $"{breakdown.Name}: {breakdown.TotalAmount:N0} · {breakdown.TickCount} Ticks · " +
                $"{breakdown.TargetCount} Ziele{(breakdown.HasUnknownTarget ? " + unbekannt" : string.Empty)}");
        }
        ImGui.TreePop();
    }

    private void DrawStatusGroup(CombatLogEntryView entry, StatusDisposition disposition, string label)
    {
        var statuses = entry.PlayerStatusPresence.Where(value => value.Status.Disposition == disposition).ToArray();
        if (statuses.Length == 0) return;
        if (!ImGui.TreeNodeEx($"{label} ({statuses.Length})##status-{entry.Id}-{disposition}", ImGuiTreeNodeFlags.DefaultOpen)) return;

        foreach (var presence in statuses)
        {
            var status = presence.Status;
            DrawGameIcon(status.IconId, new Vector2(22, 22), disposition == StatusDisposition.Debuff ? "−" : "+");
            ImGui.SameLine();

            var presenceText = presence.TotalTicks > 1
                ? $" · aktiv bei {presence.PresentInTicks}/{presence.TotalTicks} Ticks"
                : string.Empty;
            var stacks = status.Stacks > 0 ? $" · {status.Stacks} Stack(s)" : string.Empty;
            ImGui.TextUnformatted($"{status.Name}{stacks}{presenceText}");

            var remaining = presence.TotalTicks > 1
                ? $"Restzeit {FormatDuration(presence.FirstRemainingTime)} → {FormatDuration(presence.LastRemainingTime)}"
                : $"Restzeit {FormatDuration(status.RemainingTime)}";
            ImGui.TextDisabled($"{remaining} · Quelle: {status.Source.Name}");

            if (configuration.ShowStatusDescriptions && !string.IsNullOrWhiteSpace(status.Description))
            {
                ImGui.Indent(28);
                ImGui.TextWrapped(status.Description);
                ImGui.Unindent(28);
            }
        }

        ImGui.TreePop();
    }

    private void DrawEmptyDetails()
    {
        ImGui.Separator();
        ImGui.TextDisabled("Wähle eine Zeile, um Quelle, Tick-Aufschlüsselung und deine damaligen Buffs/Debuffs zu sehen.");
    }

    private void DrawConfigCheckbox(string label, bool current, Action<bool> assign)
    {
        var value = current;
        if (!ImGui.Checkbox(label, ref value)) return;
        assign(value);
        applyConfiguration();
    }

    private void DrawGameIcon(uint iconId, Vector2 size, string fallback)
    {
        if (iconId != 0 &&
            textureProvider.TryGetFromGameIcon(new GameIconLookup(iconId), out var shared) &&
            shared.TryGetWrap(out var wrap, out _))
        {
            ImGui.Image(wrap.Handle, size);
            return;
        }

        var position = ImGui.GetCursorScreenPos();
        var color = ImGui.ColorConvertFloat4ToU32(new Vector4(0.16f, 0.19f, 0.25f, 1f));
        var border = ImGui.ColorConvertFloat4ToU32(new Vector4(0.44f, 0.56f, 0.72f, 1f));
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(position, position + size, color, 4f);
        draw.AddRect(position, position + size, border, 4f);
        var textSize = ImGui.CalcTextSize(fallback);
        draw.AddText(position + (size - textSize) / 2f, 0xFFFFFFFF, fallback);
        ImGui.Dummy(size);
    }

    private void RefreshEntries()
    {
        var revision = store.Revision;
        if (revision == cachedRevision) return;
        cachedEntries = store.Snapshot();
        cachedRevision = revision;
    }

    private bool IsVisible(CombatLogEntryView entry)
    {
        var done = entry.Directions.HasFlag(CombatDirection.Done);
        var received = entry.Directions.HasFlag(CombatDirection.Received);
        return entry.Kind switch
        {
            CombatValueKind.Damage =>
                (done && configuration.ShowDamageDone) ||
                (received && configuration.ShowDamageReceived),
            CombatValueKind.Healing =>
                (done && configuration.ShowHealingDone) ||
                (received && configuration.ShowHealingReceived),
            _ => false,
        };
    }

    private static string DirectionLabel(CombatLogEntryView entry)
    {
        var done = entry.Directions.HasFlag(CombatDirection.Done);
        var received = entry.Directions.HasFlag(CombatDirection.Received);
        if (entry.Kind == CombatValueKind.Healing && done && received) return "Selbstheilung";
        if (entry.Kind == CombatValueKind.Damage && done && received) return "Eigenschaden";
        if (entry.Kind == CombatValueKind.Damage) return done ? "Schaden verursacht" : "Schaden erhalten";
        return done ? "Heilung gewirkt" : "Heilung erhalten";
    }

    private static Vector4 CategoryColor(CombatLogEntryView entry)
    {
        var done = entry.Directions.HasFlag(CombatDirection.Done);
        return entry.Kind switch
        {
            CombatValueKind.Damage when done => DamageDoneColor,
            CombatValueKind.Damage => DamageReceivedColor,
            CombatValueKind.Healing when done => HealingDoneColor,
            _ => HealingReceivedColor,
        };
    }

    private static string RouteLabel(CombatLogEntryView entry)
    {
        if (entry.Periodicity == CombatPeriodicity.Direct || entry.TargetCount <= 1)
            return $"{entry.Source.Name} → {entry.Target.Name}";
        return $"{entry.Source.Name} → {TargetCountLabel(entry)}";
    }

    private static string TargetCountLabel(CombatLogEntryView entry)
    {
        var known = entry.TargetCount == 1 ? "1 Ziel" : $"{entry.TargetCount} Ziele";
        return entry.HasUnknownTarget ? $"{known} + unbekannt" : known;
    }

    private static string FlagLabel(CombatEventFlags flags)
    {
        var values = new List<string>(4);
        if (flags.HasFlag(CombatEventFlags.Critical)) values.Add("Kritisch");
        if (flags.HasFlag(CombatEventFlags.DirectHit)) values.Add("Direkter Treffer");
        if (flags.HasFlag(CombatEventFlags.Blocked)) values.Add("Geblockt");
        if (flags.HasFlag(CombatEventFlags.Parried)) values.Add("Pariert");
        return string.Join(" · ", values);
    }

    private static string ShortKind(CombatLogEntryView entry) =>
        entry.Kind == CombatValueKind.Damage ? "D" : "+";

    private static string FormatDuration(float seconds) =>
        seconds > 0 ? $"{seconds:0.0}s" : "dauerhaft/—";
}
