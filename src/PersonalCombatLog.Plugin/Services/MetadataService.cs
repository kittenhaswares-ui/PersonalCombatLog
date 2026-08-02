using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using Lumina.Excel;
using PersonalCombatLog.Core;
using LuminaAction = Lumina.Excel.Sheets.Action;
using LuminaStatus = Lumina.Excel.Sheets.Status;

namespace PersonalCombatLog.Plugin.Services;

internal readonly record struct EffectMetadata(uint Id, string Name, string Description, uint IconId);

internal sealed class MetadataService
{
    private const uint InvalidEntityId = 0xE0000000;

    private readonly IObjectTable objectTable;
    private readonly ExcelSheet<LuminaAction> actionSheet;
    private readonly ExcelSheet<LuminaStatus> statusSheet;
    private readonly Dictionary<uint, EffectMetadata> actionCache = new();
    private readonly Dictionary<uint, EffectMetadata> statusCache = new();

    public MetadataService(IDataManager dataManager, IObjectTable objectTable)
    {
        this.objectTable = objectTable;
        actionSheet = dataManager.GetExcelSheet<LuminaAction>();
        statusSheet = dataManager.GetExcelSheet<LuminaStatus>();
    }

    public EffectMetadata ResolveAction(uint actionId)
    {
        if (actionId == 0) return new EffectMetadata(0, "Unbekannte Aktion", string.Empty, 0);
        if (actionCache.TryGetValue(actionId, out var cached)) return cached;

        var row = actionSheet.GetRowOrDefault(actionId);
        var value = row.HasValue
            ? new EffectMetadata(
                actionId,
                CleanText(row.Value.Name.ExtractText(), $"Aktion #{actionId}"),
                string.Empty,
                row.Value.Icon)
            : new EffectMetadata(actionId, $"Aktion #{actionId}", string.Empty, 0);
        actionCache[actionId] = value;
        return value;
    }

    public EffectMetadata ResolveStatus(uint statusId, CombatValueKind kind)
    {
        if (statusId == 0)
        {
            var fallback = kind == CombatValueKind.Damage
                ? "Zusammengefasster DoT-Tick"
                : "Zusammengefasster HoT-Tick";
            return new EffectMetadata(0, fallback, string.Empty, 0);
        }

        if (statusCache.TryGetValue(statusId, out var cached)) return cached;

        var row = statusSheet.GetRowOrDefault(statusId);
        var value = row.HasValue
            ? new EffectMetadata(
                statusId,
                CleanText(row.Value.Name.ExtractText(), $"Status #{statusId}"),
                row.Value.Description.ExtractText(),
                row.Value.Icon)
            : new EffectMetadata(statusId, $"Status #{statusId}", string.Empty, 0);
        statusCache[statusId] = value;
        return value;
    }

    public ActorRef ResolveActor(uint entityId, string? fallback = null)
    {
        if (entityId is 0 or InvalidEntityId)
            return string.IsNullOrWhiteSpace(fallback) ? ActorRef.Unknown : new ActorRef(0, fallback);

        var localPlayer = objectTable.LocalPlayer;
        if (localPlayer?.EntityId == entityId) return new ActorRef(entityId, "Du");

        var actor = objectTable.SearchByEntityId(entityId);
        var name = actor?.Name.TextValue;
        if (string.IsNullOrWhiteSpace(name)) name = fallback;
        if (string.IsNullOrWhiteSpace(name)) name = $"Akteur {entityId:X8}";
        return new ActorRef(entityId, name);
    }

    public bool IsLocalPlayer(uint entityId) =>
        entityId != 0 && objectTable.LocalPlayer?.EntityId == entityId;

    public bool IsOwnedByLocalPlayer(uint entityId, bool includeOwnedEntities)
    {
        if (entityId is 0 or InvalidEntityId) return false;
        var localPlayer = objectTable.LocalPlayer;
        if (localPlayer == null) return false;
        if (localPlayer.EntityId == entityId) return true;
        if (!includeOwnedEntities) return false;

        var current = entityId;
        var visited = new HashSet<uint>();
        for (var depth = 0; depth < 3 && visited.Add(current); depth++)
        {
            var actor = objectTable.SearchByEntityId(current);
            if (actor == null || actor.OwnerId is 0 or InvalidEntityId) return false;
            if (actor.OwnerId == localPlayer.EntityId) return true;
            current = actor.OwnerId;
        }

        return false;
    }

    public IReadOnlyList<StatusContext> CaptureLocalPlayerStatuses()
    {
        if (objectTable.LocalPlayer is not IBattleChara player) return Array.Empty<StatusContext>();

        var statuses = new List<StatusContext>(player.StatusList.Length);
        foreach (var status in player.StatusList)
        {
            if (status.StatusId == 0) continue;
            var row = statusSheet.GetRowOrDefault(status.StatusId);
            if (!row.HasValue) continue;

            var name = row.Value.Name.ExtractText();
            if (row.Value.Icon == 0 || string.IsNullOrWhiteSpace(name)) continue;

            var disposition = row.Value.StatusCategory switch
            {
                1 => StatusDisposition.Buff,
                2 => StatusDisposition.Debuff,
                _ => StatusDisposition.Other,
            };

            statuses.Add(new StatusContext(
                status.StatusId,
                name,
                row.Value.Description.ExtractText(),
                row.Value.Icon,
                disposition,
                row.Value.MaxStacks > 0 ? (uint)status.Param : 0U,
                status.RemainingTime,
                ResolveActor(status.SourceId)));
        }

        return statuses.ToArray();
    }

    private static string CleanText(string value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;
}
