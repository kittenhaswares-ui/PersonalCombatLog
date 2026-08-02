using PersonalCombatLog.Core;

var tests = new (string Name, Action Run)[]
{
    ("scope classifier", TestScopeClassifier),
    ("source-entry routing", TestSourceEntryRouting),
    ("direct events stay separate", TestDirectEventsStaySeparate),
    ("periodic boundary is half-open", TestPeriodicBoundary),
    ("unique targets and sum", TestUniqueTargetsAndSum),
    ("periodic lanes stay separate", TestPeriodicLanes),
    ("periodic sources stay separate", TestPeriodicSourcesStaySeparate),
    ("self event is stored once", TestSelfEventStoredOnce),
    ("multiple effects retain breakdown", TestMultipleEffectBreakdown),
    ("amount overflow saturates", TestOverflowSaturates),
    ("status snapshot is immutable", TestStatusSnapshotIsImmutable),
    ("partial status presence", TestPartialStatusPresence),
    ("unknown target does not invent target", TestUnknownTarget),
    ("flags are combined", TestFlagsCombined),
    ("clear removes open aggregate", TestClear),
    ("window change finalizes aggregate", TestWindowChangeFinalizes),
    ("retention remains bounded", TestRetention),
    ("unchanged views are cached", TestViewsAreCached),
};

var passed = 0;
foreach (var test in tests)
{
    try
    {
        test.Run();
        passed++;
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"FAIL {test.Name}: {exception.Message}");
    }
}

Console.WriteLine($"{passed}/{tests.Length} tests passed");
return passed == tests.Length ? 0 : 1;

static void TestScopeClassifier()
{
    Equal(CombatDirection.Done, PersonalScopeClassifier.Classify(true, false));
    Equal(CombatDirection.Received, PersonalScopeClassifier.Classify(false, true));
    Equal(CombatDirection.Done | CombatDirection.Received, PersonalScopeClassifier.Classify(true, true));
    Equal(CombatDirection.None, PersonalScopeClassifier.Classify(false, false));
}

static void TestSourceEntryRouting()
{
    Equal(new CombatParticipants(1, 2), PersonalScopeClassifier.ResolveActionParticipants(1, 2, false, false));
    Equal(new CombatParticipants(2, 2), PersonalScopeClassifier.ResolveActionParticipants(1, 2, true, false));
    Equal(new CombatParticipants(1, 1), PersonalScopeClassifier.ResolveActionParticipants(1, 2, false, true));
    Equal(new CombatParticipants(2, 1), PersonalScopeClassifier.ResolveActionParticipants(1, 2, true, true));
}

static void TestDirectEventsStaySeparate()
{
    var store = new PersonalEventStore();
    store.Add(Event(0, 100, periodic: false));
    store.Add(Event(1, 200, periodic: false));
    Equal(2, store.Snapshot().Count);
}

static void TestPeriodicBoundary()
{
    var store = new PersonalEventStore(750);
    store.Add(Event(0, 100));
    store.Add(Event(749, 200));
    store.Add(Event(750, 300));
    var rows = store.Snapshot();
    Equal(2, rows.Count);
    Equal(1, rows[0].TickCount);
    Equal(300UL, rows[0].TotalAmount);
    Equal(2, rows[1].TickCount);
    Equal(300UL, rows[1].TotalAmount);
}

static void TestUniqueTargetsAndSum()
{
    var store = new PersonalEventStore();
    store.Add(Event(0, 10, targetId: 10));
    store.Add(Event(100, 20, targetId: 10));
    store.Add(Event(200, 30, targetId: 11));
    var row = Single(store.Snapshot());
    Equal(60UL, row.TotalAmount);
    Equal(3, row.TickCount);
    Equal(2, row.TargetCount);
}

static void TestPeriodicLanes()
{
    var store = new PersonalEventStore();
    store.Add(Event(0, 10, kind: CombatValueKind.Damage, directions: CombatDirection.Done));
    store.Add(Event(1, 20, kind: CombatValueKind.Damage, directions: CombatDirection.Received));
    store.Add(Event(2, 30, kind: CombatValueKind.Healing, directions: CombatDirection.Done));
    store.Add(Event(3, 40, kind: CombatValueKind.Healing, directions: CombatDirection.Received));
    Equal(4, store.Snapshot().Count);
}

static void TestPeriodicSourcesStaySeparate()
{
    var store = new PersonalEventStore();
    store.Add(Event(0, 10, sourceId: 1));
    store.Add(Event(1, 20, sourceId: 2));
    Equal(2, store.Snapshot().Count);
}

static void TestSelfEventStoredOnce()
{
    var store = new PersonalEventStore();
    store.Add(Event(0, 500, kind: CombatValueKind.Healing, directions: CombatDirection.Done | CombatDirection.Received));
    var row = Single(store.Snapshot());
    Equal(CombatDirection.Done | CombatDirection.Received, row.Directions);
    Equal(500UL, row.TotalAmount);
}

static void TestMultipleEffectBreakdown()
{
    var store = new PersonalEventStore();
    store.Add(Event(0, 100, effectId: 1, effectName: "Bio", targetId: 10));
    store.Add(Event(100, 200, effectId: 2, effectName: "Miasma", targetId: 11));
    var row = Single(store.Snapshot());
    Equal(2, row.Breakdowns.Count);
    Equal("Mehrere DoTs", row.EffectName);
    Equal(300UL, row.Breakdowns.Aggregate(0UL, (total, value) => total + value.TotalAmount));
}

static void TestOverflowSaturates()
{
    var store = new PersonalEventStore();
    store.Add(Event(0, ulong.MaxValue));
    store.Add(Event(1, 1));
    var row = Single(store.Snapshot());
    Equal(ulong.MaxValue, row.TotalAmount);
    True(row.Overflowed, "Expected overflow marker.");
    True(row.Breakdowns[0].Overflowed, "Expected breakdown overflow marker.");
}

static void TestStatusSnapshotIsImmutable()
{
    var store = new PersonalEventStore();
    var statuses = new List<StatusContext> { Status(100, "Bravery") };
    store.Add(Event(0, 10, statuses: statuses));
    statuses.Clear();
    var row = Single(store.Snapshot());
    Equal(1, row.PlayerStatusPresence.Count);
    Equal("Bravery", row.PlayerStatusPresence[0].Status.Name);
}

static void TestPartialStatusPresence()
{
    var store = new PersonalEventStore();
    store.Add(Event(0, 10, statuses: new[] { Status(100, "Bravery"), Status(200, "Poison", StatusDisposition.Debuff) }));
    store.Add(Event(1, 20, statuses: new[] { Status(100, "Bravery") }));
    var row = Single(store.Snapshot());
    var bravery = row.PlayerStatusPresence.Single(value => value.Status.StatusId == 100);
    var poison = row.PlayerStatusPresence.Single(value => value.Status.StatusId == 200);
    Equal(2, bravery.PresentInTicks);
    Equal(2, bravery.TotalTicks);
    Equal(1, poison.PresentInTicks);
    Equal(2, poison.TotalTicks);
}

static void TestUnknownTarget()
{
    var store = new PersonalEventStore();
    store.Add(Event(0, 10, targetId: 0));
    var row = Single(store.Snapshot());
    Equal(0, row.TargetCount);
    True(row.HasUnknownTarget, "Unknown target should be marked.");
}

static void TestFlagsCombined()
{
    var store = new PersonalEventStore();
    store.Add(Event(0, 10, flags: CombatEventFlags.Critical));
    store.Add(Event(1, 20, flags: CombatEventFlags.DirectHit));
    var row = Single(store.Snapshot());
    Equal(CombatEventFlags.Critical | CombatEventFlags.DirectHit, row.Flags);
}

static void TestClear()
{
    var store = new PersonalEventStore();
    store.Add(Event(0, 10));
    store.Clear();
    Equal(0, store.Count);
    Equal(0, store.Snapshot().Count);
}

static void TestWindowChangeFinalizes()
{
    var store = new PersonalEventStore(750);
    store.Add(Event(0, 10));
    store.SetTickWindowMilliseconds(1_000);
    store.Add(Event(1, 20));
    Equal(2, store.Snapshot().Count);
}

static void TestRetention()
{
    var store = new PersonalEventStore(maximumEntries: 10);
    for (var index = 0; index < 12; index++)
        store.Add(Event(index, 1, periodic: false));
    Equal(10, store.Count);
}

static void TestViewsAreCached()
{
    var store = new PersonalEventStore();
    store.Add(Event(0, 10));
    var first = Single(store.Snapshot());
    var unchanged = Single(store.Snapshot());
    True(ReferenceEquals(first, unchanged), "An unchanged row should reuse its immutable view.");

    store.Add(Event(1, 20));
    var updated = Single(store.Snapshot());
    True(!ReferenceEquals(first, updated), "A changed aggregate must invalidate its cached view.");
    Equal(30UL, updated.TotalAmount);
}

static PersonalCombatEvent Event(
    long time,
    ulong amount,
    bool periodic = true,
    CombatValueKind kind = CombatValueKind.Damage,
    CombatDirection directions = CombatDirection.Done,
    ulong sourceId = 1,
    ulong targetId = 10,
    uint effectId = 1,
    string effectName = "Effect",
    CombatEventFlags flags = CombatEventFlags.None,
    IReadOnlyList<StatusContext>? statuses = null) =>
    new(
        DateTimeOffset.UnixEpoch.AddMilliseconds(time),
        time,
        kind,
        directions,
        periodic ? CombatPeriodicity.Periodic : CombatPeriodicity.Direct,
        amount,
        effectId,
        effectName,
        100,
        new ActorRef(sourceId, sourceId == 1 ? "Du" : $"Source {sourceId}"),
        targetId == 0 ? ActorRef.Unknown : new ActorRef(targetId, $"Target {targetId}"),
        flags,
        statuses ?? Array.Empty<StatusContext>());

static StatusContext Status(uint id, string name, StatusDisposition disposition = StatusDisposition.Buff) =>
    new(id, name, $"Description for {name}", id + 1_000, disposition, 0, 10f, new ActorRef(1, "Du"));

static T Single<T>(IReadOnlyList<T> values)
{
    Equal(1, values.Count);
    return values[0];
}

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
}

static void True(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
}
