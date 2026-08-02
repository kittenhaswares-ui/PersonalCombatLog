namespace PersonalCombatLog.Core;

public sealed class PersonalEventStore
{
    public const int MinimumTickWindowMilliseconds = 250;
    public const int MaximumTickWindowMilliseconds = 2_000;

    private readonly object gate = new();
    private readonly int maximumEntries;
    private readonly LinkedList<MutableEntry> entries = new();
    private readonly Dictionary<LaneKey, MutableEntry> activeAggregates = new();
    private long nextId;
    private long revision;
    private int tickWindowMilliseconds;

    public PersonalEventStore(int tickWindowMilliseconds = 750, int maximumEntries = 5_000)
    {
        this.tickWindowMilliseconds = ClampWindow(tickWindowMilliseconds);
        this.maximumEntries = Math.Clamp(maximumEntries, 10, 100_000);
    }

    public int Count
    {
        get
        {
            lock (gate) return entries.Count;
        }
    }

    public int TickWindowMilliseconds
    {
        get
        {
            lock (gate) return tickWindowMilliseconds;
        }
    }

    public long Revision
    {
        get
        {
            lock (gate) return revision;
        }
    }

    public long Add(PersonalCombatEvent combatEvent)
    {
        if (combatEvent.Directions == CombatDirection.None)
            throw new ArgumentException("A personal combat event needs at least one direction.", nameof(combatEvent));

        lock (gate)
        {
            MutableEntry entry;
            if (combatEvent.Periodicity == CombatPeriodicity.Periodic)
            {
                var lane = new LaneKey(combatEvent.Kind, combatEvent.Directions, combatEvent.Source.EntityId);
                if (!activeAggregates.TryGetValue(lane, out entry!) ||
                    combatEvent.MonotonicMilliseconds < entry.WindowStartMilliseconds ||
                    combatEvent.MonotonicMilliseconds - entry.WindowStartMilliseconds >= tickWindowMilliseconds)
                {
                    entry = new MutableEntry(++nextId, combatEvent);
                    activeAggregates[lane] = entry;
                    entries.AddFirst(entry);
                }
                else
                {
                    entry.Add(combatEvent);
                }
            }
            else
            {
                entry = new MutableEntry(++nextId, combatEvent);
                entries.AddFirst(entry);
            }

            TrimToLimit();
            revision++;
            return entry.Id;
        }
    }

    public IReadOnlyList<CombatLogEntryView> Snapshot()
    {
        lock (gate)
        {
            return entries.Select(entry => entry.ToView()).ToArray();
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            entries.Clear();
            activeAggregates.Clear();
            revision++;
        }
    }

    public void FinalizeOpenWindows()
    {
        lock (gate) activeAggregates.Clear();
    }

    public void SetTickWindowMilliseconds(int value)
    {
        lock (gate)
        {
            var normalized = ClampWindow(value);
            if (tickWindowMilliseconds == normalized) return;
            tickWindowMilliseconds = normalized;
            activeAggregates.Clear();
            revision++;
        }
    }

    private static int ClampWindow(int value) =>
        Math.Clamp(value, MinimumTickWindowMilliseconds, MaximumTickWindowMilliseconds);

    private void TrimToLimit()
    {
        while (entries.Count > maximumEntries && entries.Last is { } lastNode)
        {
            var removed = lastNode.Value;
            entries.RemoveLast();
            foreach (var key in activeAggregates
                         .Where(pair => ReferenceEquals(pair.Value, removed))
                         .Select(pair => pair.Key)
                         .ToArray())
            {
                activeAggregates.Remove(key);
            }
        }
    }

    private readonly record struct LaneKey(
        CombatValueKind Kind,
        CombatDirection Directions,
        ulong SourceEntityId);

    private readonly record struct EffectKey(uint EffectId, string Name, uint IconId);

    private readonly record struct StatusKey(uint StatusId, ulong SourceId, uint Parameter);

    private sealed class MutableBreakdown
    {
        private readonly HashSet<ulong> targets = new();

        public MutableBreakdown(PersonalCombatEvent combatEvent)
        {
            EffectId = combatEvent.EffectId;
            Name = combatEvent.EffectName;
            IconId = combatEvent.EffectIconId;
            Add(combatEvent);
        }

        public uint EffectId { get; }
        public string Name { get; }
        public uint IconId { get; }
        public ulong TotalAmount { get; private set; }
        public int TickCount { get; private set; }
        public bool HasUnknownTarget { get; private set; }
        public bool Overflowed { get; private set; }

        public void Add(PersonalCombatEvent combatEvent)
        {
            var overflowed = Overflowed;
            TotalAmount = SaturatingAdd(TotalAmount, combatEvent.Amount, ref overflowed);
            Overflowed = overflowed;
            TickCount++;
            if (combatEvent.Target.IsKnown) targets.Add(combatEvent.Target.EntityId);
            else HasUnknownTarget = true;
        }

        public PeriodicBreakdownView ToView() => new(
            EffectId,
            Name,
            IconId,
            TotalAmount,
            TickCount,
            targets.Count,
            HasUnknownTarget,
            Overflowed);
    }

    private sealed class MutableEntry
    {
        private readonly HashSet<ulong> targets = new();
        private readonly Dictionary<EffectKey, MutableBreakdown> breakdowns = new();
        private readonly List<IReadOnlyList<StatusContext>> statusSnapshots = new();
        private CombatLogEntryView? cachedView;

        public MutableEntry(long id, PersonalCombatEvent combatEvent)
        {
            Id = id;
            WindowStartMilliseconds = combatEvent.MonotonicMilliseconds;
            OccurredAt = combatEvent.OccurredAt;
            Kind = combatEvent.Kind;
            Directions = combatEvent.Directions;
            Periodicity = combatEvent.Periodicity;
            EffectId = combatEvent.EffectId;
            EffectName = combatEvent.EffectName;
            EffectIconId = combatEvent.EffectIconId;
            Source = combatEvent.Source;
            Target = combatEvent.Target;
            Add(combatEvent);
        }

        public long Id { get; }
        public long WindowStartMilliseconds { get; }
        public DateTimeOffset OccurredAt { get; }
        public CombatValueKind Kind { get; }
        public CombatDirection Directions { get; }
        public CombatPeriodicity Periodicity { get; }
        public uint EffectId { get; private set; }
        public string EffectName { get; private set; }
        public uint EffectIconId { get; private set; }
        public ActorRef Source { get; }
        public ActorRef Target { get; }
        public CombatEventFlags Flags { get; private set; }
        public ulong TotalAmount { get; private set; }
        public int TickCount { get; private set; }
        public bool HasUnknownTarget { get; private set; }
        public bool Overflowed { get; private set; }

        public void Add(PersonalCombatEvent combatEvent)
        {
            cachedView = null;
            var overflowed = Overflowed;
            TotalAmount = SaturatingAdd(TotalAmount, combatEvent.Amount, ref overflowed);
            Overflowed = overflowed;
            TickCount++;
            Flags |= combatEvent.Flags;
            statusSnapshots.Add(combatEvent.PlayerStatuses.ToArray());

            if (combatEvent.Target.IsKnown) targets.Add(combatEvent.Target.EntityId);
            else HasUnknownTarget = true;

            if (Periodicity != CombatPeriodicity.Periodic) return;

            var key = new EffectKey(combatEvent.EffectId, combatEvent.EffectName, combatEvent.EffectIconId);
            if (breakdowns.TryGetValue(key, out var breakdown)) breakdown.Add(combatEvent);
            else breakdowns.Add(key, new MutableBreakdown(combatEvent));

            if (breakdowns.Count > 1)
            {
                EffectId = 0;
                EffectName = Kind == CombatValueKind.Damage ? "Mehrere DoTs" : "Mehrere HoTs";
                EffectIconId = 0;
            }
        }

        public CombatLogEntryView ToView()
        {
            if (cachedView is not null) return cachedView;

            var breakdownViews = breakdowns.Values
                .Select(value => value.ToView())
                .OrderByDescending(value => value.TotalAmount)
                .ThenBy(value => value.Name, StringComparer.CurrentCulture)
                .ToArray();

            cachedView = new CombatLogEntryView(
                Id,
                OccurredAt,
                Kind,
                Directions,
                Periodicity,
                TotalAmount,
                EffectId,
                EffectName,
                EffectIconId,
                Source,
                Target,
                Flags,
                TickCount,
                targets.Count,
                HasUnknownTarget,
                Overflowed,
                breakdownViews,
                BuildStatusPresence());
            return cachedView;
        }

        private IReadOnlyList<StatusPresenceView> BuildStatusPresence()
        {
            var presence = new Dictionary<StatusKey, PresenceAccumulator>();
            foreach (var snapshot in statusSnapshots)
            {
                var seenThisTick = new HashSet<StatusKey>();
                foreach (var status in snapshot)
                {
                    var key = new StatusKey(status.StatusId, status.Source.EntityId, status.Stacks);
                    if (!seenThisTick.Add(key)) continue;

                    if (presence.TryGetValue(key, out var accumulator))
                    {
                        accumulator.Count++;
                        accumulator.LastRemainingTime = status.RemainingTime;
                        accumulator.Status = status;
                    }
                    else
                    {
                        presence.Add(key, new PresenceAccumulator(status));
                    }
                }
            }

            return presence.Values
                .Select(value => new StatusPresenceView(
                    value.Status,
                    value.Count,
                    statusSnapshots.Count,
                    value.FirstRemainingTime,
                    value.LastRemainingTime))
                .OrderBy(value => value.Status.Disposition)
                .ThenBy(value => value.Status.Name, StringComparer.CurrentCulture)
                .ToArray();
        }
    }

    private sealed class PresenceAccumulator
    {
        public PresenceAccumulator(StatusContext status)
        {
            Status = status;
            Count = 1;
            FirstRemainingTime = status.RemainingTime;
            LastRemainingTime = status.RemainingTime;
        }

        public StatusContext Status { get; set; }
        public int Count { get; set; }
        public float FirstRemainingTime { get; }
        public float LastRemainingTime { get; set; }
    }

    private static ulong SaturatingAdd(ulong left, ulong right, ref bool overflowed)
    {
        if (ulong.MaxValue - left >= right) return left + right;
        overflowed = true;
        return ulong.MaxValue;
    }
}
