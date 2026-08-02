namespace PersonalCombatLog.Core;

public enum CombatValueKind
{
    Damage,
    Healing,
}

[Flags]
public enum CombatDirection
{
    None = 0,
    Done = 1,
    Received = 2,
}

public enum CombatPeriodicity
{
    Direct,
    Periodic,
}

[Flags]
public enum CombatEventFlags
{
    None = 0,
    Critical = 1,
    DirectHit = 2,
    Blocked = 4,
    Parried = 8,
}

public enum StatusDisposition
{
    Other,
    Buff,
    Debuff,
}

public sealed record ActorRef(ulong EntityId, string Name)
{
    public static ActorRef Unknown { get; } = new(0, "Unbekannt");

    public bool IsKnown => EntityId != 0;
}

public sealed record StatusContext(
    uint StatusId,
    string Name,
    string Description,
    uint IconId,
    StatusDisposition Disposition,
    uint Stacks,
    float RemainingTime,
    ActorRef Source);

public sealed record PersonalCombatEvent(
    DateTimeOffset OccurredAt,
    long MonotonicMilliseconds,
    CombatValueKind Kind,
    CombatDirection Directions,
    CombatPeriodicity Periodicity,
    ulong Amount,
    uint EffectId,
    string EffectName,
    uint EffectIconId,
    ActorRef Source,
    ActorRef Target,
    CombatEventFlags Flags,
    IReadOnlyList<StatusContext> PlayerStatuses);

public sealed record PeriodicBreakdownView(
    uint EffectId,
    string Name,
    uint IconId,
    ulong TotalAmount,
    int TickCount,
    int TargetCount,
    bool HasUnknownTarget,
    bool Overflowed);

public sealed record StatusPresenceView(
    StatusContext Status,
    int PresentInTicks,
    int TotalTicks,
    float FirstRemainingTime,
    float LastRemainingTime);

public sealed record CombatLogEntryView(
    long Id,
    DateTimeOffset OccurredAt,
    CombatValueKind Kind,
    CombatDirection Directions,
    CombatPeriodicity Periodicity,
    ulong TotalAmount,
    uint EffectId,
    string EffectName,
    uint EffectIconId,
    ActorRef Source,
    ActorRef Target,
    CombatEventFlags Flags,
    int TickCount,
    int TargetCount,
    bool HasUnknownTarget,
    bool Overflowed,
    IReadOnlyList<PeriodicBreakdownView> Breakdowns,
    IReadOnlyList<StatusPresenceView> PlayerStatusPresence);

public readonly record struct CombatParticipants(ulong SourceEntityId, ulong TargetEntityId);

public static class PersonalScopeClassifier
{
    public static CombatDirection Classify(bool sourceIsMine, bool targetIsLocal)
    {
        var result = CombatDirection.None;
        if (sourceIsMine) result |= CombatDirection.Done;
        if (targetIsLocal) result |= CombatDirection.Received;
        return result;
    }

    public static CombatParticipants ResolveActionParticipants(
        ulong casterEntityId,
        ulong effectTargetEntityId,
        bool fromTarget,
        bool atSource)
    {
        var source = fromTarget ? effectTargetEntityId : casterEntityId;
        var target = atSource ? casterEntityId : effectTargetEntityId;
        return new CombatParticipants(source, target);
    }
}
