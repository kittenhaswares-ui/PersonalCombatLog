using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Network;
using PersonalCombatLog.Core;
using PersonalCombatLog.Plugin.Models;

namespace PersonalCombatLog.Plugin.Services;

internal unsafe sealed class CombatCaptureService : IDisposable
{
    private enum ActionEffectType : byte
    {
        Nothing = 0,
        Miss = 1,
        FullResist = 2,
        Damage = 3,
        Heal = 4,
        BlockedDamage = 5,
        ParriedDamage = 6,
    }

    private const uint HotCategory = 0x604;
    private const uint DotCategory = 0x605;
    private const byte CriticalFlag = 0x20;
    private const byte DirectHitFlag = 0x40;
    private const byte HasHighAmountBytesFlag = 0x40;
    private const byte FromTargetFlag = 0x20;
    private const byte AtSourceFlag = 0x80;
    private const int MaximumQueuedInputs = 8_192;
    private const int MaximumInputsPerFrame = 4_096;
    private const double MaximumProcessingMillisecondsPerFrame = 3d;
    private const int PveConfirmationFrames = 2;

    private readonly IGameInteropProvider interop;
    private readonly IFramework framework;
    private readonly IClientState clientState;
    private readonly IPluginLog log;
    private readonly MetadataService metadata;
    private readonly PersonalEventStore store;
    private readonly PluginConfiguration configuration;
    private readonly ConcurrentQueue<RawCombatInput> pendingInputs = new();

    private Hook<ActionEffectHandler.Delegates.Receive>? actionEffectHook;
    private Hook<PacketDispatcher.Delegates.HandleActorControlPacket>? actorControlHook;
    private long captureErrors;
    private long droppedRawInputs;
    private int queuedInputCount;
    private int captureBlocked = 1;
    private int confirmedPveFrames;
    private bool frameworkSubscribed;
    private bool disposed;

    public CombatCaptureService(
        IGameInteropProvider interop,
        IFramework framework,
        IClientState clientState,
        IPluginLog log,
        MetadataService metadata,
        PersonalEventStore store,
        PluginConfiguration configuration)
    {
        this.interop = interop;
        this.framework = framework;
        this.clientState = clientState;
        this.log = log;
        this.metadata = metadata;
        this.store = store;
        this.configuration = configuration;
    }

    public bool IsRunning { get; private set; }
    public string LastError { get; private set; } = string.Empty;
    public long CapturedEvents { get; private set; }
    public long IgnoredAmbiguousOutgoingTicks { get; private set; }
    public long DroppedRawInputs => Interlocked.Read(ref droppedRawInputs);
    public int QueueDepth => Math.Max(0, Volatile.Read(ref queuedInputCount));
    public bool PvPBlocked { get; private set; }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (IsRunning) return;

        try
        {
            actionEffectHook = interop.HookFromAddress(
                (nint)ActionEffectHandler.MemberFunctionPointers.Receive,
                new ActionEffectHandler.Delegates.Receive(ActionEffectDetour));
            actorControlHook = interop.HookFromAddress(
                (nint)PacketDispatcher.MemberFunctionPointers.HandleActorControlPacket,
                new PacketDispatcher.Delegates.HandleActorControlPacket(ActorControlDetour));
            actionEffectHook.Enable();
            actorControlHook.Enable();
            framework.Update += OnFrameworkUpdate;
            frameworkSubscribed = true;
            IsRunning = true;
            LastError = string.Empty;
            log.Information("Personal Combat Log capture hooks enabled.");
        }
        catch (Exception exception)
        {
            LastError = exception.Message;
            log.Error(exception, "Could not enable Personal Combat Log capture hooks.");
            DisposeRuntime();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Volatile.Write(ref captureBlocked, 1);
        DisposeRuntime();
        DrainPendingInputs();
    }

    private void ActionEffectDetour(
        uint casterEntityId,
        Character* casterPointer,
        Vector3* targetPosition,
        ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects,
        GameObjectId* targetEntityIds)
    {
        RawActionInput? captured = null;
        try
        {
            if (Volatile.Read(ref captureBlocked) == 0)
                captured = CopyActionInput(casterEntityId, header, effects, targetEntityIds);
        }
        catch (Exception exception)
        {
            ReportCaptureError(exception, "action-effect copy");
        }
        finally
        {
            actionEffectHook!.OriginalDisposeSafe(
                casterEntityId,
                casterPointer,
                targetPosition,
                header,
                effects,
                targetEntityIds);
        }

        if (captured != null) Enqueue(captured);
    }

    private static RawActionInput? CopyActionInput(
        uint casterEntityId,
        ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects,
        GameObjectId* targetEntityIds)
    {
        if (header == null || effects == null || targetEntityIds == null || header->NumTargets == 0) return null;

        var values = new List<RawResolvedEffect>();
        var targetCount = Math.Min((int)header->NumTargets, 32);
        for (var targetIndex = 0; targetIndex < targetCount; targetIndex++)
        {
            var targetEntityId = targetEntityIds[targetIndex].ObjectId;
            for (var effectIndex = 0; effectIndex < 8; effectIndex++)
            {
                ref var effect = ref effects[targetIndex].Effects[effectIndex];
                var type = (ActionEffectType)effect.Type;
                var amount = DecodeAmount(effect);
                var fromTarget = (effect.Param4 & FromTargetFlag) != 0;
                var atSource = (effect.Param4 & AtSourceFlag) != 0;
                switch (type)
                {
                    case ActionEffectType.Damage:
                    case ActionEffectType.BlockedDamage:
                    case ActionEffectType.ParriedDamage:
                        {
                            var flags = CombatEventFlags.None;
                            if ((effect.Param0 & CriticalFlag) != 0) flags |= CombatEventFlags.Critical;
                            if ((effect.Param0 & DirectHitFlag) != 0) flags |= CombatEventFlags.DirectHit;
                            if (type == ActionEffectType.BlockedDamage) flags |= CombatEventFlags.Blocked;
                            if (type == ActionEffectType.ParriedDamage) flags |= CombatEventFlags.Parried;
                            var participants = PersonalScopeClassifier.ResolveActionParticipants(
                                casterEntityId,
                                targetEntityId,
                                fromTarget,
                                atSource);
                            values.Add(new RawResolvedEffect(
                                (uint)participants.SourceEntityId,
                                (uint)participants.TargetEntityId,
                                CombatValueKind.Damage,
                                amount,
                                flags));
                            break;
                        }

                    case ActionEffectType.Heal:
                        {
                            var flags = (effect.Param1 & CriticalFlag) != 0
                                ? CombatEventFlags.Critical
                                : CombatEventFlags.None;
                            var participants = PersonalScopeClassifier.ResolveActionParticipants(
                                casterEntityId,
                                targetEntityId,
                                fromTarget,
                                atSource);
                            values.Add(new RawResolvedEffect(
                                (uint)participants.SourceEntityId,
                                (uint)participants.TargetEntityId,
                                CombatValueKind.Healing,
                                amount,
                                flags));
                            break;
                        }
                }
            }
        }

        if (values.Count == 0) return null;
        var actionId = header->SpellId != 0 ? header->SpellId : header->ActionId;
        return new RawActionInput(
            DateTimeOffset.Now,
            MonotonicMilliseconds(),
            actionId,
            values.ToArray());
    }

    private void ActorControlDetour(
        uint entityId,
        uint category,
        uint argument1,
        uint argument2,
        uint argument3,
        uint argument4,
        uint argument5,
        uint argument6,
        uint argument7,
        uint argument8,
        GameObjectId targetId,
        bool isRecorded)
    {
        RawPeriodicInput? captured = null;
        try
        {
            if (Volatile.Read(ref captureBlocked) == 0 && argument2 <= int.MaxValue)
            {
                captured = category switch
                {
                    DotCategory => new RawPeriodicInput(
                        DateTimeOffset.Now,
                        MonotonicMilliseconds(),
                        entityId,
                        argument3,
                        CombatValueKind.Damage,
                        argument1,
                        argument2),
                    HotCategory => new RawPeriodicInput(
                        DateTimeOffset.Now,
                        MonotonicMilliseconds(),
                        entityId,
                        argument3,
                        CombatValueKind.Healing,
                        argument1,
                        argument2),
                    _ => null,
                };
            }
        }
        catch (Exception exception)
        {
            ReportCaptureError(exception, "actor-control copy");
        }
        finally
        {
            actorControlHook!.OriginalDisposeSafe(
                entityId,
                category,
                argument1,
                argument2,
                argument3,
                argument4,
                argument5,
                argument6,
                argument7,
                argument8,
                targetId,
                isRecorded);
        }

        if (captured != null) Enqueue(captured);
    }

    private void OnFrameworkUpdate(IFramework frameworkInstance)
    {
        _ = frameworkInstance;
        if (disposed) return;
        var isPvP = clientState.IsPvP;
        PvPBlocked = isPvP;
        if (isPvP)
        {
            confirmedPveFrames = 0;
            Volatile.Write(ref captureBlocked, 1);
            DrainPendingInputs();
            return;
        }

        if (Volatile.Read(ref captureBlocked) != 0)
        {
            DrainPendingInputs();
            confirmedPveFrames++;
            if (confirmedPveFrames < PveConfirmationFrames) return;
            Volatile.Write(ref captureBlocked, 0);
        }

        var processed = 0;
        var processingStartedAt = Stopwatch.GetTimestamp();
        while (processed < MaximumInputsPerFrame &&
               Stopwatch.GetElapsedTime(processingStartedAt).TotalMilliseconds < MaximumProcessingMillisecondsPerFrame &&
               pendingInputs.TryDequeue(out var input))
        {
            Interlocked.Decrement(ref queuedInputCount);
            processed++;
            try
            {
                switch (input)
                {
                    case RawActionInput action:
                        ProcessActionInput(action);
                        break;
                    case RawPeriodicInput periodic:
                        ProcessPeriodicInput(periodic);
                        break;
                }
            }
            catch (Exception exception)
            {
                ReportCaptureError(exception, "framework processing");
            }
        }
    }

    private void ProcessActionInput(RawActionInput input)
    {
        List<(RawResolvedEffect Effect, CombatDirection Directions)>? personalEffects = null;
        foreach (var value in input.Effects)
        {
            var sourceIsMine = metadata.IsOwnedByLocalPlayer(
                value.SourceEntityId,
                configuration.IncludeOwnedEntities);
            var directions = PersonalScopeClassifier.Classify(
                sourceIsMine,
                metadata.IsLocalPlayer(value.TargetEntityId));
            if (directions == CombatDirection.None) continue;

            personalEffects ??= new List<(RawResolvedEffect, CombatDirection)>();
            personalEffects.Add((value, directions));
        }

        if (personalEffects == null) return;

        var action = metadata.ResolveAction(input.ActionId);
        var playerStatuses = metadata.CaptureLocalPlayerStatuses();
        foreach (var (value, directions) in personalEffects)
        {

            store.Add(new PersonalCombatEvent(
                input.OccurredAt,
                input.MonotonicMilliseconds,
                value.Kind,
                directions,
                CombatPeriodicity.Direct,
                value.Amount,
                action.Id,
                action.Name,
                action.IconId,
                metadata.ResolveActor(value.SourceEntityId),
                metadata.ResolveActor(value.TargetEntityId),
                value.Flags,
                playerStatuses));
            CapturedEvents++;
        }
    }

    private void ProcessPeriodicInput(RawPeriodicInput input)
    {
        var reportedSourceIsMine = metadata.IsOwnedByLocalPlayer(
            input.ReportedSourceEntityId,
            configuration.IncludeOwnedEntities);
        var hasExplicitSource = input.StatusId != 0 && input.ReportedSourceEntityId != 0;
        var sourceEntityId = hasExplicitSource ? input.ReportedSourceEntityId : 0;
        var sourceIsMine = hasExplicitSource && reportedSourceIsMine;
        var targetIsLocal = metadata.IsLocalPlayer(input.TargetEntityId);
        var directions = PersonalScopeClassifier.Classify(sourceIsMine, targetIsLocal);
        if (input.StatusId == 0 && reportedSourceIsMine)
            IgnoredAmbiguousOutgoingTicks++;
        if (directions == CombatDirection.None)
            return;

        var status = metadata.ResolveStatus(input.StatusId, input.Kind);
        store.Add(new PersonalCombatEvent(
            input.OccurredAt,
            input.MonotonicMilliseconds,
            input.Kind,
            directions,
            CombatPeriodicity.Periodic,
            input.Amount,
            status.Id,
            status.Name,
            status.IconId,
            metadata.ResolveActor(sourceEntityId, sourceEntityId == 0 ? "Quelle nicht einzeln ausgewiesen" : null),
            metadata.ResolveActor(input.TargetEntityId),
            CombatEventFlags.None,
            metadata.CaptureLocalPlayerStatuses()));
        CapturedEvents++;
    }

    private void Enqueue(RawCombatInput input)
    {
        if (disposed || Volatile.Read(ref captureBlocked) != 0) return;
        var count = Interlocked.Increment(ref queuedInputCount);
        if (count > MaximumQueuedInputs)
        {
            Interlocked.Decrement(ref queuedInputCount);
            Interlocked.Increment(ref droppedRawInputs);
            return;
        }

        pendingInputs.Enqueue(input);
    }

    private static ulong DecodeAmount(ActionEffectHandler.Effect effect)
    {
        var amount = (uint)effect.Value;
        if ((effect.Param4 & HasHighAmountBytesFlag) != 0)
            amount += (uint)effect.Param3 << 16;
        return amount;
    }

    private static long MonotonicMilliseconds() =>
        (long)(Stopwatch.GetTimestamp() * (1000d / Stopwatch.Frequency));

    private void ReportCaptureError(Exception exception, string area)
    {
        var count = Interlocked.Increment(ref captureErrors);
        LastError = exception.Message;
        if (count <= 3 || count % 100 == 0)
            log.Error(exception, "Personal Combat Log failed while capturing {Area}; error #{Count}.", area, count);
    }

    private void DisposeRuntime()
    {
        Volatile.Write(ref captureBlocked, 1);
        if (frameworkSubscribed)
        {
            framework.Update -= OnFrameworkUpdate;
            frameworkSubscribed = false;
        }

        actionEffectHook?.Dispose();
        actorControlHook?.Dispose();
        IsRunning = false;
    }

    private void DrainPendingInputs()
    {
        while (pendingInputs.TryDequeue(out _))
            Interlocked.Decrement(ref queuedInputCount);
    }

    private abstract record RawCombatInput(DateTimeOffset OccurredAt, long MonotonicMilliseconds);

    private sealed record RawActionInput(
        DateTimeOffset OccurredAt,
        long MonotonicMilliseconds,
        uint ActionId,
        IReadOnlyList<RawResolvedEffect> Effects)
        : RawCombatInput(OccurredAt, MonotonicMilliseconds);

    private sealed record RawPeriodicInput(
        DateTimeOffset OccurredAt,
        long MonotonicMilliseconds,
        uint TargetEntityId,
        uint ReportedSourceEntityId,
        CombatValueKind Kind,
        uint StatusId,
        uint Amount)
        : RawCombatInput(OccurredAt, MonotonicMilliseconds);

    private readonly record struct RawResolvedEffect(
        uint SourceEntityId,
        uint TargetEntityId,
        CombatValueKind Kind,
        ulong Amount,
        CombatEventFlags Flags);
}
