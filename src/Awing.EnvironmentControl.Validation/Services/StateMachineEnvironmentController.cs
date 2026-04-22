using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Runtime.Context;
using Awing.EnvironmentControl.Domain.Runtime.Controllers;
using Awing.EnvironmentControl.Domain.Runtime.Planning;
using Awing.EnvironmentControl.Domain.Decisions.StateMachine;

namespace Awing.EnvironmentControl.Validation.Services;

/// <summary>
/// 状态机版控制器。
/// 与现有 EnvironmentController 并存，便于在不替换旧实现的前提下并排验证。
/// </summary>
public sealed class StateMachineEnvironmentController : IEnvironmentController
{
    private readonly ContextResolver _contextResolver;
    private readonly StateMachineDecisionEngine _decisionEngine;
    private readonly CyclePlanner _cyclePlanner;
    private readonly PlanMergeService _planMergeService;

    public StateMachineEnvironmentController()
        : this(
            new ContextResolver(),
            new StateMachineDecisionEngine(),
            new CyclePlanner(),
            new PlanMergeService())
    {
    }

    public StateMachineEnvironmentController(
        ContextResolver contextResolver,
        StateMachineDecisionEngine decisionEngine,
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
        var publishedPlan = _planMergeService.Merge(configuration, currentPlan, candidatePlan, input.Timestamp, options.FreezeLeadTime);
        var publishedCycles = publishedPlan.Cycles.Select(ToRuntimeCycle).ToList();
        var currentCycle = ResolveCurrentCycle(publishedCycles, input.Timestamp);
        var nextState = BuildNextState(state, input, decision, publishedPlan, publishedCycles, currentCycle);
        var events = EnvironmentControlEventBuilder.BuildEvents(
            state,
            nextState,
            publishedCycles,
            currentCycle,
            candidatePlan,
            publishedPlan,
            input.Timestamp,
            decision.TriggeredRules);

        return new EnvironmentControlTickResult
        {
            Timestamp = input.Timestamp,
            InputFrame = input,
            StateBefore = state,
            StateAfter = nextState,
            Context = context,
            DesiredMode = decision.DesiredMode,
            Mode = decision.Mode,
            Level = decision.TargetLevel,
            RequestedLevel = decision.RequestedLevel,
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
            PreviousIndoorAverageTemperature = state.PreviousIndoorAverageTemperature,
            CurrentMode = state.CurrentMode,
            CurrentLevel = state.CurrentLevel,
            CurrentExecutionPhase = state.CurrentExecutionPhase,
            CurrentVariableFanFrequency = state.CurrentVariableFanFrequency,
            CurrentAirInletOpening = state.CurrentAirInletOpeningPercent,
            CurrentAlternateSlot = state.CurrentAlternateSlot,
            CurrentPlanRevision = state.CurrentPlanRevision,
            LastModeOrLevelChangeTimestamp = state.LastModeOrLevelChangeTimestamp,
            LastAirVolumeChangeTimestamp = state.LastAirVolumeChangeTimestamp,
            MiniTrend = state.MiniTrend,
            TranMiniAdjustmentTrend = state.TranMiniAdjustmentTrend,
            LongitudinalAdjustmentTrend = state.LongitudinalAdjustmentTrend,
            CrossModeTransition = state.CrossModeTransition,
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
            WasAdjustedInCycle = cycle.WasAdjustedInCycle,
            OriginalFanOpenDurationSeconds = cycle.OriginalFanOpenDurationSeconds,
            OriginalEndTime = cycle.OriginalEndTime,
            InCycleAdjustmentSummary = cycle.InCycleAdjustmentSummary,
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
            WasAdjustedInCycle = cycle.WasAdjustedInCycle,
            OriginalFanOpenDurationSeconds = cycle.OriginalFanOpenDurationSeconds,
            OriginalEndTime = cycle.OriginalEndTime,
            InCycleAdjustmentSummary = cycle.InCycleAdjustmentSummary,
            Commands = cycle.Commands
        };

    private static EnvironmentControlCycle? ResolveCurrentCycle(
        IReadOnlyList<EnvironmentControlCycle> cycles,
        DateTimeOffset timestamp) =>
        cycles.FirstOrDefault(cycle => cycle.StartTime <= timestamp && cycle.EndTime > timestamp)
        ?? cycles.FirstOrDefault(cycle => cycle.StartTime > timestamp);

    private static EnvironmentControlState BuildNextState(
        EnvironmentControlState previousState,
        EnvironmentControlInputFrame input,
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
            PreviousIndoorAverageTemperature = input.IndoorAvgTemp ?? previousState.PreviousIndoorAverageTemperature,
            CurrentAirInletOpeningPercent = currentCycle?.AirInletOpeningPercent ?? previousState.CurrentAirInletOpeningPercent,
            CurrentVariableFanFrequency = currentCycle?.VariableFanFrequency ?? previousState.CurrentVariableFanFrequency,
            CurrentAlternateSlot = ResolveNextAlternateSlot(previousState.CurrentAlternateSlot, decision.ExecutionTarget),
            CurrentPlanRevision = publishedPlan.PlanRevision,
            LastModeOrLevelChangeTimestamp = HasModeOrLevelChanged(previousState, decision)
                ? currentCycle?.StartTime ?? previousState.CurrentCycleStartTime ?? DateTimeOffset.MinValue
                : previousState.LastModeOrLevelChangeTimestamp,
            LastAirVolumeChangeTimestamp = HasDemandChanged(previousState, decision.FinalDemandAirVolume)
                ? currentCycle?.StartTime ?? previousState.CurrentCycleStartTime ?? DateTimeOffset.MinValue
                : previousState.LastAirVolumeChangeTimestamp,
            MiniTrend = decision.MiniTrend,
            TranMiniAdjustmentTrend = decision.TranMiniAdjustmentTrend,
            LongitudinalAdjustmentTrend = decision.LongitudinalAdjustmentTrend,
            CrossModeTransition = decision.CrossModeTransition,
            PublishedCycles = publishedCycles,
            EquipmentStates = previousState.EquipmentStates
        };
    }

    private static int ResolveNextAlternateSlot(int currentAlternateSlot, VentilationExecutionTarget target)
    {
        var alternateFanCount = target.TransitionalLevel?.FanUnitList.Count(fan => fan.OperationMode == FanOperationMode.Alternately) ?? 0;
        if (alternateFanCount == 0 || target.AlternateRunCount <= 0)
        {
            return currentAlternateSlot;
        }

        return (currentAlternateSlot + target.AlternateRunCount) % alternateFanCount;
    }

    private static bool HasModeOrLevelChanged(EnvironmentControlState previousState, VentilationDecision decision) =>
        previousState.CurrentMode != decision.Mode
        || !string.Equals(previousState.CurrentLevel, decision.TargetLevel, StringComparison.Ordinal);

    private static bool HasDemandChanged(EnvironmentControlState previousState, double? nextDemand)
    {
        if (previousState.PreviousFinalDemandAirVolume is null || nextDemand is null)
        {
            return nextDemand is not null;
        }

        return Math.Abs(previousState.PreviousFinalDemandAirVolume.Value - nextDemand.Value) > 1;
    }
}
