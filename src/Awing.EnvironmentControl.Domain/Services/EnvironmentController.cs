using Awing.EnvironmentControl.Domain.Models;

namespace Awing.EnvironmentControl.Domain.Services;

public interface IEnvironmentController
{
    EnvironmentControlTickResult Tick(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInputFrame input,
        EnvironmentControlState state,
        EnvironmentControlPlannerOptions? options = null);
}

public sealed class EnvironmentController : IEnvironmentController
{
    private readonly ContextResolver _contextResolver;
    private readonly DecisionEngine _decisionEngine;
    private readonly CyclePlanner _cyclePlanner;
    private readonly PlanMergeService _planMergeService;

    public EnvironmentController()
        : this(
            new ContextResolver(),
            new DecisionEngine(),
            new CyclePlanner(),
            new PlanMergeService())
    {
    }

    public EnvironmentController(
        ContextResolver contextResolver,
        DecisionEngine decisionEngine,
        CyclePlanner cyclePlanner,
        PlanMergeService planMergeService)
    {
        _contextResolver = contextResolver;
        _decisionEngine = decisionEngine;
        _cyclePlanner = cyclePlanner;
        _planMergeService = planMergeService;
    }

    public EnvironmentControlTickResult Tick(
        EnvironmentControlConfiguration configuration,
        EnvironmentControlInputFrame input,
        EnvironmentControlState state,
        EnvironmentControlPlannerOptions? options = null)
    {
        options ??= new EnvironmentControlPlannerOptions();

        var snapshot = input.ToSnapshot();
        var planningState = ToPlanningState(state);
        var currentPlan = ToPlan(state);
        var context = _contextResolver.Resolve(configuration, snapshot, options);
        var decision = _decisionEngine.Decide(configuration, snapshot, planningState, context);
        var nextRevision = Math.Max(state.CurrentPlanRevision, currentPlan?.PlanRevision ?? 0) + 1;
        var candidatePlan = _cyclePlanner.BuildCandidatePlan(configuration, snapshot, planningState, decision, options, nextRevision);
        var publishedPlan = _planMergeService.Merge(currentPlan, candidatePlan, input.Timestamp, options.FreezeLeadTime);
        var publishedCycles = publishedPlan.Cycles.Select(ToRuntimeCycle).ToList();
        var currentCycle = ResolveCurrentCycle(publishedCycles, input.Timestamp);
        var nextState = BuildNextState(state, decision, publishedPlan, publishedCycles, currentCycle);
        var events = BuildEvents(state, nextState, publishedCycles, currentCycle, candidatePlan, publishedPlan, input.Timestamp);

        return new EnvironmentControlTickResult
        {
            Timestamp = input.Timestamp,
            InputFrame = input,
            StateBefore = state,
            StateAfter = nextState,
            Context = context,
            Mode = decision.Mode,
            Level = decision.TargetLevel,
            ExecutionPhase = decision.ExecutionPhase,
            DemandAirVolume = decision.FinalDemandAirVolume,
            PlannedAirVolume = currentCycle?.PlannedAirVolume ?? publishedCycles.FirstOrDefault()?.PlannedAirVolume,
            CurrentCycle = currentCycle,
            PlannedCycles = publishedCycles,
            Commands = publishedPlan.Cycles.SelectMany(cycle => cycle.Commands).OrderBy(command => command.Timestamp).ToList(),
            Events = events,
            TriggeredRules = decision.TriggeredRules,
            Reason = decision.Reason
        };
    }

    private static VentilationControlState ToPlanningState(EnvironmentControlState state) =>
        new()
        {
            PreviousFinalDemandAirVolume = state.PreviousFinalDemandAirVolume,
            CurrentMode = state.CurrentMode,
            CurrentLevel = state.CurrentLevel,
            CurrentExecutionPhase = state.CurrentExecutionPhase,
            CurrentVariableFanFrequency = state.CurrentVariableFanFrequency,
            CurrentAirInletOpening = state.CurrentAirInletOpeningPercent,
            CurrentAlternateSlot = state.CurrentAlternateSlot,
            CurrentPlanRevision = state.CurrentPlanRevision,
            EquipmentStates = state.EquipmentStates
        };

    private static VentilationPlan? ToPlan(EnvironmentControlState state)
    {
        if (state.PublishedCycles.Count == 0)
        {
            return null;
        }

        return new VentilationPlan
        {
            PlanRevision = state.CurrentPlanRevision,
            GeneratedAt = state.CurrentCycleStartTime ?? state.PublishedCycles.Min(cycle => cycle.StartTime),
            FreezeLeadTime = state.FreezeLeadTime,
            Cycles = state.PublishedCycles.Select(ToPlanningCycle).ToList()
        };
    }

    private static VentilationCyclePlan ToPlanningCycle(EnvironmentControlCycle cycle) =>
        new()
        {
            CycleId = cycle.CycleId,
            CycleSequence = cycle.CycleSequence,
            PlanRevision = 0,
            StartTime = cycle.StartTime,
            EndTime = cycle.EndTime,
            IsFrozen = cycle.IsFrozen,
            Mode = cycle.Mode,
            Level = cycle.Level,
            TargetAirVolume = cycle.TargetAirVolume,
            PlannedAirVolume = cycle.PlannedAirVolume,
            VariableFanFrequency = cycle.VariableFanFrequency,
            FanOpenDurationSeconds = cycle.FanOpenDurationSeconds,
            AlternateRunCount = cycle.AlternateRunCount,
            AirInletOpeningPercent = cycle.AirInletOpeningPercent,
            Commands = cycle.Commands
        };

    private static EnvironmentControlCycle ToRuntimeCycle(VentilationCyclePlan cycle) =>
        new()
        {
            CycleId = cycle.CycleId,
            CycleSequence = cycle.CycleSequence,
            StartTime = cycle.StartTime,
            EndTime = cycle.EndTime,
            IsFrozen = cycle.IsFrozen,
            Mode = cycle.Mode,
            Level = cycle.Level,
            TargetAirVolume = cycle.TargetAirVolume,
            PlannedAirVolume = cycle.PlannedAirVolume,
            VariableFanFrequency = cycle.VariableFanFrequency,
            FanOpenDurationSeconds = cycle.FanOpenDurationSeconds,
            AlternateRunCount = cycle.AlternateRunCount,
            AirInletOpeningPercent = cycle.AirInletOpeningPercent,
            Commands = cycle.Commands
        };

    private static EnvironmentControlCycle? ResolveCurrentCycle(
        IReadOnlyList<EnvironmentControlCycle> cycles,
        DateTimeOffset timestamp) =>
        cycles.FirstOrDefault(cycle => cycle.StartTime <= timestamp && cycle.EndTime > timestamp)
        ?? cycles.FirstOrDefault(cycle => cycle.StartTime > timestamp);

    private static EnvironmentControlState BuildNextState(
        EnvironmentControlState previousState,
        VentilationDecision decision,
        VentilationPlan publishedPlan,
        IReadOnlyList<EnvironmentControlCycle> publishedCycles,
        EnvironmentControlCycle? currentCycle)
    {
        return new EnvironmentControlState
        {
            CurrentMode = decision.Mode,
            CurrentLevel = decision.TargetLevel,
            CurrentExecutionPhase = decision.ExecutionPhase,
            CurrentCycleSequence = currentCycle?.CycleSequence ?? previousState.CurrentCycleSequence,
            CurrentCycleStartTime = currentCycle?.StartTime ?? previousState.CurrentCycleStartTime,
            CurrentCycleEndTime = currentCycle?.EndTime ?? previousState.CurrentCycleEndTime,
            FreezeLeadTime = publishedPlan.FreezeLeadTime,
            PreviousFinalDemandAirVolume = decision.FinalDemandAirVolume,
            CurrentAirInletOpeningPercent = currentCycle?.AirInletOpeningPercent ?? previousState.CurrentAirInletOpeningPercent,
            CurrentVariableFanFrequency = currentCycle?.VariableFanFrequency ?? previousState.CurrentVariableFanFrequency,
            CurrentAlternateSlot = previousState.CurrentAlternateSlot,
            CurrentPlanRevision = publishedPlan.PlanRevision,
            PublishedCycles = publishedCycles,
            EquipmentStates = previousState.EquipmentStates
        };
    }

    private static IReadOnlyList<EnvironmentControlEvent> BuildEvents(
        EnvironmentControlState previousState,
        EnvironmentControlState nextState,
        IReadOnlyList<EnvironmentControlCycle> publishedCycles,
        EnvironmentControlCycle? currentCycle,
        VentilationPlan candidatePlan,
        VentilationPlan publishedPlan,
        DateTimeOffset timestamp)
    {
        var events = new List<EnvironmentControlEvent>();

        if (previousState.CurrentMode != nextState.CurrentMode && nextState.CurrentMode is not null)
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.ModeChanged, $"模式切换为 {nextState.CurrentMode}"));
        }

        if (!string.Equals(previousState.CurrentLevel, nextState.CurrentLevel, StringComparison.Ordinal) && nextState.CurrentLevel is not null)
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.LevelChanged, $"档位切换为 {nextState.CurrentLevel}"));
        }

        if (previousState.CurrentExecutionPhase != nextState.CurrentExecutionPhase)
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.ExecutionPhaseChanged, $"执行阶段 {nextState.CurrentExecutionPhase}"));
        }

        foreach (var cycle in publishedCycles.Where(cycle => cycle.IsFrozen))
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.CycleFrozen, $"周期 {cycle.CycleSequence} 已冻结", cycle));
        }

        foreach (var cycle in publishedPlan.Cycles.Where(published => candidatePlan.Cycles.All(candidate => candidate.CycleId != published.CycleId)))
        {
            events.Add(CreateEvent(timestamp, EnvironmentControlEventType.CycleReplanned, $"周期 {cycle.CycleSequence} 来自冻结保留", ToRuntimeCycle(cycle)));
        }

        if (currentCycle is not null)
        {
            events.AddRange(
                publishedPlan.Cycles
                    .Where(cycle => cycle.CycleId == currentCycle.CycleId)
                    .SelectMany(cycle => cycle.Commands)
                    .Select(command => new EnvironmentControlEvent
                    {
                        Timestamp = command.Timestamp,
                        Type = command.EquipmentType == ControlledEquipmentType.AirInlet
                            ? EnvironmentControlEventType.AirInletActionScheduled
                            : EnvironmentControlEventType.FanActionScheduled,
                        Label = $"{command.EquipmentId} {command.CommandType}",
                        Details = command.Reason,
                        CycleId = command.CycleId,
                        CycleSequence = command.CycleSequence
                    }));
        }

        return events
            .OrderBy(item => item.Timestamp)
            .ThenBy(item => item.Type)
            .ToList();
    }

    private static EnvironmentControlEvent CreateEvent(
        DateTimeOffset timestamp,
        EnvironmentControlEventType type,
        string label,
        EnvironmentControlCycle? cycle = null) =>
        new()
        {
            Timestamp = timestamp,
            Type = type,
            Label = label,
            CycleId = cycle?.CycleId,
            CycleSequence = cycle?.CycleSequence
        };
}
