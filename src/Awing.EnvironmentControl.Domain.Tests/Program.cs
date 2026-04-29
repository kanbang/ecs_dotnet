using System.Reflection;
using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Controllers;
using Awing.EnvironmentControl.Domain.Runtime.Execution;
using Awing.EnvironmentControl.Domain.Runtime.Models;
using Awing.EnvironmentControl.Domain.Runtime.Planning;

var tests = new (string Name, Action Run)[]
{
    ("Scheduler catches up due commands on first plan application", SchedulerCatchesUpDueCommandsOnFirstPlanApplication),
    ("Planning state preserves previous indoor temperature when input is missing", PlanningStatePreservesPreviousIndoorTemperatureWhenInputIsMissing),
    ("Planning state separates demand and executed air volume writeback", PlanningStateSeparatesDemandAndExecutedAirVolumeWriteback),
    ("Runtime state separates demand and executed air volume writeback", RuntimeStateSeparatesDemandAndExecutedAirVolumeWriteback),
    ("Alternate slot does not advance within the same active cycle", AlternateSlotDoesNotAdvanceWithinTheSameActiveCycle),
    ("Alternate slot advances once after cycle transition", AlternateSlotAdvancesOnceAfterCycleTransition),
    ("Frozen future cycles shift forward without gaps after active cycle shortens", FrozenFutureCyclesShiftForwardWithoutGapsAfterActiveCycleShortens),
    ("Replanning preserves continuous cycle sequence numbers", ReplanningPreservesContinuousCycleSequenceNumbers),
    ("Dispatched logical command does not re-enter planned queue after replanning", DispatchedLogicalCommandDoesNotReenterPlannedQueueAfterReplanning),
    ("Executed logical command does not re-enter planned queue after replanning", ExecutedLogicalCommandDoesNotReenterPlannedQueueAfterReplanning),
    ("Cancelled logical command may be replanned as a new pending command", CancelledLogicalCommandMayBeReplannedAsNewPendingCommand)
};

var failures = new List<string>();
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception ex)
    {
        failures.Add($"{test.Name}: {ex.Message}");
        Console.WriteLine($"FAIL {test.Name}");
        Console.WriteLine(ex.Message);
    }
}

if (failures.Count > 0)
{
    Console.Error.WriteLine();
    Console.Error.WriteLine("Test failures:");
    foreach (var failure in failures)
    {
        Console.Error.WriteLine($"- {failure}");
    }

    Environment.ExitCode = 1;
}

static void SchedulerCatchesUpDueCommandsOnFirstPlanApplication()
{
    var scheduler = new ControlCommandScheduler();
    var now = new DateTimeOffset(2026, 4, 27, 10, 0, 10, TimeSpan.Zero);
    var cycleId = Guid.NewGuid();
    var plan = new VentilationCyclePlan
    {
        CycleId = cycleId,
        CycleSequence = 1,
        PlanRevision = 1,
        StartTime = now.AddSeconds(-10),
        EndTime = now.AddSeconds(50),
        IsFrozen = false,
        Mode = VentilationMode.TransitionalVentilation,
        Level = "L1",
        TargetAirVolume = 1000,
        PlannedAirVolume = 1000,
        VariableFanFrequency = 0,
        FanOpenDurationSeconds = 30,
        AlternateRunCount = 1,
        AirInletOpeningPercent = 20,
        WasAdjustedInCycle = false,
        Commands =
        [
            new ControlCommand
            {
                Timestamp = now.AddSeconds(-1),
                EquipmentType = ControlledEquipmentType.FixedFanGroup,
                EquipmentId = "Fan.A1",
                CommandType = ControlCommandType.TurnOn,
                CycleId = cycleId,
                CycleSequence = 1
            }
        ]
    };

    var update = scheduler.UpdatePlan(
        ControlCommandScheduleState.Empty,
        [plan],
        now,
        CommandCatchUpMode.DispatchDueCommands);

    AssertEqual(1, update.DueCommands.Count, "Expected first application to catch up one due command.");
    AssertEqual(ControlCommandLifecycleState.Dispatched, update.NextState.Commands.Single().State, "Caught-up command should be marked dispatched.");
}

static void PlanningStatePreservesPreviousIndoorTemperatureWhenInputIsMissing()
{
    var currentState = new VentilationControlState
    {
        PreviousIndoorAverageTemperature = 24.5,
        CurrentAlternateSlot = 2,
        CurrentVariableFanFrequency = 35,
        CurrentAirInletOpening = 18
    };
    var input = new EnvironmentControlInput
    {
        Timestamp = new DateTimeOffset(2026, 4, 27, 10, 0, 0, TimeSpan.Zero)
    };
    var decision = CreateDecision();
    var mergeResult = new VentilationPlanMergeResult
    {
        PublishedPlan = new VentilationPlan
        {
            PlanRevision = 7,
            GeneratedAt = input.Timestamp,
            FreezeLeadTime = TimeSpan.FromSeconds(15),
            Cycles = [CreateCycle(input.Timestamp, input.Timestamp.AddMinutes(1))]
        },
        ActiveCycleResult = new ActiveCycleAdjustmentResult
        {
            FinalCycle = null,
            EffectivePlannedAirVolume = 1200
        }
    };

    var method = typeof(EnvironmentControlService).GetMethod("BuildPlanningState", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("BuildPlanningState not found.");
    var result = (VentilationControlState?)method.Invoke(null, [currentState, input, decision, mergeResult])
        ?? throw new InvalidOperationException("BuildPlanningState returned null.");

    AssertEqual(24.5, result.PreviousIndoorAverageTemperature, "Missing indoor temperature should preserve previous effective value.");
    AssertEqual(2, result.CurrentAlternateSlot, "Planning state should not advance alternate slot during replanning.");
}

static void AlternateSlotDoesNotAdvanceWithinTheSameActiveCycle()
{
    var configuration = CreateConfiguration();
    var cycle = CreateCycle(
        new DateTimeOffset(2026, 4, 27, 10, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 4, 27, 10, 1, 0, TimeSpan.Zero),
        alternateRunCount: 1);
    var previousState = new EnvironmentControlState
    {
        CurrentAlternateSlot = 1,
        CurrentCycleSequence = cycle.CycleSequence,
        CurrentCycleStartTime = cycle.StartTime,
        CurrentCycleEndTime = cycle.EndTime,
        PublishedCycles = [cycle]
    };

    var method = typeof(EnvironmentControlService).GetMethod("ResolveNextRuntimeAlternateSlot", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("ResolveNextRuntimeAlternateSlot not found.");
    var result = (int)method.Invoke(null, [configuration, previousState, cycle, cycle.StartTime.AddSeconds(20)])!;

    AssertEqual(1, result, "Alternate slot should not advance while still in the same active cycle.");
}

static void PlanningStateSeparatesDemandAndExecutedAirVolumeWriteback()
{
    var currentState = new VentilationControlState
    {
        PreviousDemandAirVolume = 800,
        PreviousExecutedAirVolume = 650,
        PreviousIndoorAverageTemperature = 24.5
    };
    var input = new EnvironmentControlInput
    {
        Timestamp = new DateTimeOffset(2026, 4, 27, 10, 0, 0, TimeSpan.Zero),
        IndoorAvgTemp = 25.1
    };
    var decision = CreateDecision(selectedDemandAirVolume: 1200, executedAirVolume: 900);
    var mergeResult = new VentilationPlanMergeResult
    {
        PublishedPlan = new VentilationPlan
        {
            PlanRevision = 7,
            GeneratedAt = input.Timestamp,
            FreezeLeadTime = TimeSpan.FromSeconds(15),
            Cycles = [CreateCycle(input.Timestamp, input.Timestamp.AddMinutes(1), plannedAirVolume: 900)]
        },
        ActiveCycleResult = new ActiveCycleAdjustmentResult
        {
            FinalCycle = null,
            EffectivePlannedAirVolume = 900
        }
    };

    var method = typeof(EnvironmentControlService).GetMethod("BuildPlanningState", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("BuildPlanningState not found.");
    var result = (VentilationControlState?)method.Invoke(null, [currentState, input, decision, mergeResult])
        ?? throw new InvalidOperationException("BuildPlanningState returned null.");

    AssertEqual(1200d, result.PreviousDemandAirVolume, "Planning state should write back the selected demand air volume.");
    AssertEqual(900d, result.PreviousExecutedAirVolume, "Planning state should write back the executed/planned air volume separately.");
}

static void RuntimeStateSeparatesDemandAndExecutedAirVolumeWriteback()
{
    var configuration = CreateConfiguration();
    var previousState = new EnvironmentControlState
    {
        PreviousDemandAirVolume = 800,
        PreviousExecutedAirVolume = 650,
        CurrentCycleSequence = 1,
        CurrentCycleStartTime = new DateTimeOffset(2026, 4, 27, 10, 0, 0, TimeSpan.Zero),
        CurrentCycleEndTime = new DateTimeOffset(2026, 4, 27, 10, 1, 0, TimeSpan.Zero),
        PublishedCycles = []
    };
    var input = new EnvironmentControlInput
    {
        Timestamp = new DateTimeOffset(2026, 4, 27, 10, 0, 10, TimeSpan.Zero),
        IndoorAvgTemp = 25.2
    };
    var decision = CreateDecision(selectedDemandAirVolume: 1200, executedAirVolume: 900);
    var currentCycle = CreateCycle(
        input.Timestamp,
        input.Timestamp.AddMinutes(1),
        cycleSequence: 2,
        plannedAirVolume: 900);
    var mergeResult = new VentilationPlanMergeResult
    {
        PublishedPlan = new VentilationPlan
        {
            PlanRevision = 8,
            GeneratedAt = input.Timestamp,
            FreezeLeadTime = TimeSpan.FromSeconds(15),
            Cycles = [currentCycle]
        },
        ActiveCycleResult = new ActiveCycleAdjustmentResult
        {
            FinalCycle = currentCycle,
            EffectivePlannedAirVolume = 900,
            EffectiveEndTime = currentCycle.EndTime
        }
    };

    var method = typeof(EnvironmentControlService).GetMethod("BuildRuntimeState", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("BuildRuntimeState not found.");
    var result = (EnvironmentControlState?)method.Invoke(null, [configuration, previousState, input, decision, mergeResult, (IReadOnlyList<VentilationCyclePlan>)[currentCycle], currentCycle])
        ?? throw new InvalidOperationException("BuildRuntimeState returned null.");

    AssertEqual(1200d, result.PreviousDemandAirVolume, "Runtime state should write back selected demand for next demand constraint.");
    AssertEqual(900d, result.PreviousExecutedAirVolume, "Runtime state should write back executed/planned air volume separately.");
}

static void AlternateSlotAdvancesOnceAfterCycleTransition()
{
    var configuration = CreateConfiguration();
    var previousCycle = CreateCycle(
        new DateTimeOffset(2026, 4, 27, 10, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 4, 27, 10, 1, 0, TimeSpan.Zero),
        cycleSequence: 1,
        alternateRunCount: 1);
    var currentCycle = CreateCycle(
        new DateTimeOffset(2026, 4, 27, 10, 1, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 4, 27, 10, 2, 0, TimeSpan.Zero),
        cycleSequence: 2,
        alternateRunCount: 1);
    var previousState = new EnvironmentControlState
    {
        CurrentAlternateSlot = 1,
        CurrentCycleSequence = previousCycle.CycleSequence,
        CurrentCycleStartTime = previousCycle.StartTime,
        CurrentCycleEndTime = previousCycle.EndTime,
        PublishedCycles = [previousCycle, currentCycle]
    };

    var method = typeof(EnvironmentControlService).GetMethod("ResolveNextRuntimeAlternateSlot", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("ResolveNextRuntimeAlternateSlot not found.");
    var result = (int)method.Invoke(null, [configuration, previousState, currentCycle, currentCycle.StartTime])!;

    AssertEqual(2, result, "Alternate slot should advance exactly once after cycle transition.");
}

static void FrozenFutureCyclesShiftForwardWithoutGapsAfterActiveCycleShortens()
{
    var configuration = CreateConfiguration();
    var mergeService = new PlanMergeService();
    var now = new DateTimeOffset(2026, 4, 27, 10, 1, 0, TimeSpan.Zero);
    var freezeLeadTime = TimeSpan.FromMinutes(3);

    var activeCycle = CreateCycle(
        new DateTimeOffset(2026, 4, 27, 10, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 4, 27, 10, 2, 0, TimeSpan.Zero),
        cycleSequence: 1,
        plannedAirVolume: 1000,
        fanOpenDurationSeconds: 20);
    var frozenCycle1 = CreateCycle(
        new DateTimeOffset(2026, 4, 27, 10, 2, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 4, 27, 10, 3, 0, TimeSpan.Zero),
        cycleSequence: 2,
        plannedAirVolume: 1000);
    var frozenCycle2 = CreateCycle(
        new DateTimeOffset(2026, 4, 27, 10, 3, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 4, 27, 10, 4, 0, TimeSpan.Zero),
        cycleSequence: 3,
        plannedAirVolume: 1000);

    var currentPlan = new VentilationPlan
    {
        PlanRevision = 1,
        GeneratedAt = now.AddSeconds(-10),
        FreezeLeadTime = freezeLeadTime,
        Cycles = [activeCycle, frozenCycle1, frozenCycle2]
    };

    var candidatePlan = new VentilationPlan
    {
        PlanRevision = 2,
        GeneratedAt = now,
        FreezeLeadTime = freezeLeadTime,
        Cycles =
        [
            CreateCycle(now, now.AddMinutes(1), cycleSequence: 1, plannedAirVolume: 2000),
            CreateCycle(now.AddMinutes(1), now.AddMinutes(2), cycleSequence: 2, plannedAirVolume: 2000)
        ]
    };

    var result = mergeService.Merge(
        configuration,
        currentPlan,
        candidatePlan,
        now,
        freezeLeadTime,
        ControlCommandExecutionSnapshot.Empty);

    var publishedCycles = result.PublishedPlan.Cycles.OrderBy(cycle => cycle.StartTime).ToList();
    AssertEqual(true, result.ActiveCycleResult.WasAdjusted, "Active cycle should be adjusted.");
    AssertEqual("ShortenCycle", result.ActiveCycleResult.Action, "Active cycle should shorten after fans have stopped.");
    AssertEqual(now, publishedCycles[0].EndTime, "Shortened active cycle should end at the current time.");
    AssertEqual(now, publishedCycles[1].StartTime, "First frozen cycle should shift forward to remove the gap.");

    for (var index = 1; index < publishedCycles.Count; index++)
    {
        AssertEqual(
            publishedCycles[index - 1].EndTime,
            publishedCycles[index].StartTime,
            $"Cycle {index + 1} should start exactly when cycle {index} ends.");
    }
}

static void ReplanningPreservesContinuousCycleSequenceNumbers()
{
    var configuration = CreateConfiguration();
    var mergeService = new PlanMergeService();
    var now = new DateTimeOffset(2026, 4, 27, 10, 1, 0, TimeSpan.Zero);
    var freezeLeadTime = TimeSpan.FromMinutes(2);

    var activeCycle = CreateCycle(
        new DateTimeOffset(2026, 4, 27, 10, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 4, 27, 10, 2, 0, TimeSpan.Zero),
        cycleSequence: 5);
    var frozenCycle = CreateCycle(
        new DateTimeOffset(2026, 4, 27, 10, 2, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 4, 27, 10, 3, 0, TimeSpan.Zero),
        cycleSequence: 6);
    var replaceableCycle = CreateCycle(
        new DateTimeOffset(2026, 4, 27, 10, 4, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 4, 27, 10, 5, 0, TimeSpan.Zero),
        cycleSequence: 7);

    var currentPlan = new VentilationPlan
    {
        PlanRevision = 10,
        GeneratedAt = now.AddSeconds(-10),
        FreezeLeadTime = freezeLeadTime,
        Cycles = [activeCycle, frozenCycle, replaceableCycle]
    };

    var candidatePlan = new VentilationPlan
    {
        PlanRevision = 11,
        GeneratedAt = now,
        FreezeLeadTime = freezeLeadTime,
        Cycles =
        [
            CreateCycle(now, now.AddMinutes(1), cycleSequence: 1, plannedAirVolume: 1100),
            CreateCycle(now.AddMinutes(1), now.AddMinutes(2), cycleSequence: 2, plannedAirVolume: 1200),
            CreateCycle(now.AddMinutes(2), now.AddMinutes(3), cycleSequence: 3, plannedAirVolume: 1300),
            CreateCycle(now.AddMinutes(3), now.AddMinutes(4), cycleSequence: 4, plannedAirVolume: 1400)
        ]
    };

    var result = mergeService.Merge(
        configuration,
        currentPlan,
        candidatePlan,
        now,
        freezeLeadTime,
        ControlCommandExecutionSnapshot.Empty);

    var publishedCycles = result.PublishedPlan.Cycles.OrderBy(cycle => cycle.StartTime).ToList();

    AssertEqual(5, publishedCycles[0].CycleSequence, "Active cycle should preserve its original continuous sequence number.");
    AssertEqual(6, publishedCycles[1].CycleSequence, "Frozen cycle should preserve its original continuous sequence number.");
    AssertEqual(7, publishedCycles[2].CycleSequence, "First replacement cycle should continue after preserved sequences.");
    AssertEqual(8, publishedCycles[3].CycleSequence, "Second replacement cycle should increment continuously.");
}

static void DispatchedLogicalCommandDoesNotReenterPlannedQueueAfterReplanning()
{
    var scheduler = new ControlCommandScheduler();
    var cycleId = Guid.NewGuid();
    var t0 = new DateTimeOffset(2026, 4, 27, 10, 0, 0, TimeSpan.Zero);
    var t1 = t0.AddSeconds(10);
    var t2 = t0.AddSeconds(25);

    var initialPlan = new VentilationPlan
    {
        PlanRevision = 1,
        GeneratedAt = t0,
        FreezeLeadTime = TimeSpan.FromSeconds(15),
        Cycles =
        [
            CreateCycle(
                t0,
                t0.AddMinutes(1),
                cycleId: cycleId,
                cycleSequence: 1,
                equipmentId: "Fan.A1",
                commandTimestamp: t1)
        ]
    };

    var initialized = scheduler.UpdatePlan(
        ControlCommandScheduleState.Empty,
        initialPlan.Cycles,
        t0,
        CommandCatchUpMode.DispatchDueCommands);

    var dispatched = scheduler.AdvanceTo(initialized.NextState, t1);
    AssertEqual(1, dispatched.DueCommands.Count, "Original command should dispatch once.");

    var replannedPlan = new VentilationPlan
    {
        PlanRevision = 2,
        GeneratedAt = t1.AddSeconds(1),
        FreezeLeadTime = TimeSpan.FromSeconds(15),
        Cycles =
        [
            CreateCycle(
                t1.AddSeconds(1),
                t1.AddMinutes(1),
                cycleId: cycleId,
                cycleSequence: 1,
                equipmentId: "Fan.A1",
                commandTimestamp: t2)
        ]
    };

    var updated = scheduler.UpdatePlan(
        dispatched.NextState,
        replannedPlan.Cycles,
        t1.AddSeconds(1),
        CommandCatchUpMode.DispatchDueCommands);

    var matchingCommands = updated.NextState.Commands
        .Where(item => item.Command.CycleId == cycleId
            && item.Command.EquipmentId == "Fan.A1"
            && item.Command.CommandType == ControlCommandType.TurnOn)
        .ToList();

    AssertEqual(0, updated.DueCommands.Count, "Replanned logical command should not re-enter due dispatch collection.");
    AssertEqual(1, matchingCommands.Count, "Scheduler should keep only one logical command record after replanning.");
    AssertEqual(ControlCommandLifecycleState.Dispatched, matchingCommands[0].State, "Existing dispatched command should be preserved.");
}

static void ExecutedLogicalCommandDoesNotReenterPlannedQueueAfterReplanning()
{
    var scheduler = new ControlCommandScheduler();
    var cycleId = Guid.NewGuid();
    var t0 = new DateTimeOffset(2026, 4, 27, 11, 0, 0, TimeSpan.Zero);
    var t1 = t0.AddSeconds(10);
    var t2 = t0.AddSeconds(25);
    var replanAt = t1.AddSeconds(1);

    var initialPlan = new VentilationPlan
    {
        PlanRevision = 1,
        GeneratedAt = t0,
        FreezeLeadTime = TimeSpan.FromSeconds(15),
        Cycles =
        [
            CreateCycle(
                t0,
                t0.AddMinutes(1),
                cycleId: cycleId,
                cycleSequence: 1,
                equipmentId: "Fan.B1",
                commandTimestamp: t1)
        ]
    };

    var initialized = scheduler.UpdatePlan(
        ControlCommandScheduleState.Empty,
        initialPlan.Cycles,
        t0,
        CommandCatchUpMode.DispatchDueCommands);

    var dispatched = scheduler.AdvanceTo(initialized.NextState, t1);
    AssertEqual(1, dispatched.DueCommands.Count, "Original command should dispatch once before execution acknowledgement.");

    var executedState = new ControlCommandScheduleState
    {
        Commands = dispatched.NextState.Commands
            .Select(item => item.Command.CycleId == cycleId
                && item.Command.EquipmentId == "Fan.B1"
                && item.Command.CommandType == ControlCommandType.TurnOn
                ? new ScheduledControlCommand
                {
                    CommandKey = item.CommandKey,
                    LogicalCommandKey = item.LogicalCommandKey,
                    Command = item.Command,
                    State = ControlCommandLifecycleState.Executed,
                    DispatchedAt = t1,
                    ExecutedAt = replanAt
                }
                : item)
            .ToList(),
        PlanFingerprint = dispatched.NextState.PlanFingerprint
    };

    var replannedPlan = new VentilationPlan
    {
        PlanRevision = 2,
        GeneratedAt = replanAt,
        FreezeLeadTime = TimeSpan.FromSeconds(15),
        Cycles =
        [
            CreateCycle(
                replanAt,
                replanAt.AddMinutes(1),
                cycleId: cycleId,
                cycleSequence: 1,
                equipmentId: "Fan.B1",
                commandTimestamp: t2)
        ]
    };

    var updated = scheduler.UpdatePlan(
        executedState,
        replannedPlan.Cycles,
        replanAt,
        CommandCatchUpMode.DispatchDueCommands);

    var matchingCommands = updated.NextState.Commands
        .Where(item => item.Command.CycleId == cycleId
            && item.Command.EquipmentId == "Fan.B1"
            && item.Command.CommandType == ControlCommandType.TurnOn)
        .ToList();

    AssertEqual(0, updated.DueCommands.Count, "Executed logical command should not re-enter due dispatch collection.");
    AssertEqual(1, matchingCommands.Count, "Scheduler should keep only one logical command record after executed command replanning.");
    AssertEqual(ControlCommandLifecycleState.Executed, matchingCommands[0].State, "Existing executed command should be preserved.");
}

static void CancelledLogicalCommandMayBeReplannedAsNewPendingCommand()
{
    var scheduler = new ControlCommandScheduler();
    var cycleId = Guid.NewGuid();
    var t0 = new DateTimeOffset(2026, 4, 27, 12, 0, 0, TimeSpan.Zero);
    var t1 = t0.AddSeconds(20);
    var t2 = t0.AddSeconds(35);
    var cancelAt = t0.AddSeconds(10);

    var initialPlan = new VentilationPlan
    {
        PlanRevision = 1,
        GeneratedAt = t0,
        FreezeLeadTime = TimeSpan.FromSeconds(15),
        Cycles =
        [
            CreateCycle(
                t0,
                t0.AddMinutes(1),
                cycleId: cycleId,
                cycleSequence: 1,
                equipmentId: "Fan.C1",
                commandTimestamp: t1)
        ]
    };

    var initialized = scheduler.UpdatePlan(
        ControlCommandScheduleState.Empty,
        initialPlan.Cycles,
        t0,
        CommandCatchUpMode.DispatchDueCommands);

    var emptyReplan = scheduler.UpdatePlan(
        initialized.NextState,
        [],
        cancelAt,
        CommandCatchUpMode.DispatchDueCommands);

    var cancelledCommands = emptyReplan.NextState.Commands
        .Where(item => item.Command.CycleId == cycleId
            && item.Command.EquipmentId == "Fan.C1"
            && item.Command.CommandType == ControlCommandType.TurnOn)
        .ToList();

    AssertEqual(1, cancelledCommands.Count, "Original command should remain as a cancelled record after removal.");
    AssertEqual(ControlCommandLifecycleState.Cancelled, cancelledCommands[0].State, "Removed future command should become cancelled.");

    var replannedPlan = new VentilationPlan
    {
        PlanRevision = 2,
        GeneratedAt = cancelAt,
        FreezeLeadTime = TimeSpan.FromSeconds(15),
        Cycles =
        [
            CreateCycle(
                cancelAt,
                cancelAt.AddMinutes(1),
                cycleId: cycleId,
                cycleSequence: 1,
                equipmentId: "Fan.C1",
                commandTimestamp: t2)
        ]
    };

    var updated = scheduler.UpdatePlan(
        emptyReplan.NextState,
        replannedPlan.Cycles,
        cancelAt,
        CommandCatchUpMode.DispatchDueCommands);

    var matchingCommands = updated.NextState.Commands
        .Where(item => item.Command.CycleId == cycleId
            && item.Command.EquipmentId == "Fan.C1"
            && item.Command.CommandType == ControlCommandType.TurnOn)
        .OrderBy(item => item.Command.Timestamp)
        .ToList();

    AssertEqual(0, updated.DueCommands.Count, "Future replanned command should stay pending instead of entering due dispatch collection.");
    AssertEqual(2, matchingCommands.Count, "Cancelled record and new planned record should coexist after replanning.");
    AssertEqual(ControlCommandLifecycleState.Cancelled, matchingCommands[0].State, "Earlier logical command should remain cancelled.");
    AssertEqual(ControlCommandLifecycleState.Planned, matchingCommands[1].State, "New logical command should be reintroduced as planned.");
    AssertEqual(t2, matchingCommands[1].Command.Timestamp, "Replanned command should use the new future timestamp.");
}

static EnvironmentControlConfiguration CreateConfiguration() =>
    new()
    {
        Breeding = new BreedingInformationConfiguration
        {
            DayAge = 1,
            CurrentQuantity = 1
        },
        Ventilation = new VentilationBusinessConfiguration
        {
            Strategy = new VentilationStrategyConfiguration
            {
                OperatingModeCycle = new VentilationOperatingModeCycle(),
                MiniVentilation = new MiniVentilationStrategy(),
                TransitionalVentilation = new TransitionalVentilationStrategy(),
                LongitudinalVentilation = new LongitudinalVentilationStrategy(),
                AirVolumeChangeLimit = new AirVolumeChangeLimitConfiguration()
            },
            NegativePressure = new NegativePressureConfiguration
            {
                Transitional = new TransitionalNegativePressureConfiguration(),
                Longitudinal = new LongitudinalNegativePressureConfiguration()
            },
            Rectification = new VentilationRectificationConfiguration(),
            ApparentTemperatureCompensation = new ApparentTemperatureCompensationConfiguration
            {
                HumidityHeat = new HumidityHeatCompensationConfiguration(),
                AirCooling = new AirCoolingCompensationConfiguration()
            },
            Dehumidification = new DehumidificationBusinessConfiguration(),
            GasRules = [],
            AirInlet = new AirInletBusinessConfiguration
            {
                TempDiffAdjust = new AirInletTempDiffAdjustConfiguration(),
                Equipments = [],
                LevelMappings = []
            },
            TransitionalLevels =
            [
                new TransitionalVentilationLevelConfiguration
                {
                    LevelName = "L1",
                    FanUnitList =
                    [
                        new FanUnitConfiguration { Name = "Alt1", OperatingMode = "Alternately" },
                        new FanUnitConfiguration { Name = "Alt2", OperatingMode = "Alternately" },
                        new FanUnitConfiguration { Name = "Alt3", OperatingMode = "Alternately" }
                    ]
                }
            ],
            LongitudinalLevels = [],
            VariableFanSettings = [],
            FanModelAirVolumeContrasts = [],
            VariableFanModelAirVolumeContrasts = [],
            DayAgeVentilationCurves = [],
            DayAgeRespiratoryCurves = [],
            DayAgeTemperatureCurves = [],
            DayAgeWeatherCurves = [],
            DayAgeWeightCurves = []
        },
        FanUnitSettings = [],
        StirringFan = new StirringFanBusinessConfiguration()
    };

static VentilationDecision CreateDecision(
    double selectedDemandAirVolume = 1200,
    double executedAirVolume = 1200) =>
    new()
    {
        Mode = VentilationMode.TransitionalVentilation,
        DesiredMode = VentilationMode.TransitionalVentilation,
        RawDemandAirVolume = selectedDemandAirVolume,
        ConstrainedDemandAirVolume = selectedDemandAirVolume,
        SelectedDemandAirVolume = selectedDemandAirVolume,
        ExecutedAirVolume = executedAirVolume,
        TargetLevel = "L1",
        ExecutionPhase = VentilationExecutionPhase.Holding,
        Reason = "test",
        ExecutionTarget = new VentilationExecutionTarget
        {
            Mode = VentilationMode.TransitionalVentilation,
            LevelName = "L1",
            CycleTimeSeconds = 60,
            MinimumOpenDurationSeconds = 10,
            SustainAirVolume = 0,
            VariableFanFrequency = 35,
            FanOpenDurationSeconds = 20,
            AlternateRunCount = 1,
            AirInletOpeningPercent = 18,
            PlannedAirVolume = executedAirVolume
        }
    };

static VentilationCyclePlan CreateCycle(
    DateTimeOffset start,
    DateTimeOffset end,
    Guid? cycleId = null,
    int cycleSequence = 1,
    int alternateRunCount = 1,
    double plannedAirVolume = 1000,
    int fanOpenDurationSeconds = 20,
    string? equipmentId = null,
    DateTimeOffset? commandTimestamp = null)
{
    var resolvedCycleId = cycleId ?? Guid.NewGuid();
    return new VentilationCyclePlan
    {
        CycleId = resolvedCycleId,
        CycleSequence = cycleSequence,
        PlanRevision = 1,
        StartTime = start,
        EndTime = end,
        IsFrozen = false,
        Mode = VentilationMode.TransitionalVentilation,
        Level = "L1",
        TargetAirVolume = plannedAirVolume,
        PlannedAirVolume = plannedAirVolume,
        VariableFanFrequency = 35,
        FanOpenDurationSeconds = fanOpenDurationSeconds,
        AlternateRunCount = alternateRunCount,
        AirInletOpeningPercent = 18,
        WasAdjustedInCycle = false,
        Commands =
        [
            new ControlCommand
            {
                Timestamp = commandTimestamp ?? start,
                EquipmentType = ControlledEquipmentType.FixedFanGroup,
                EquipmentId = equipmentId ?? $"Fan-{cycleSequence}",
                CommandType = ControlCommandType.TurnOn,
                CycleId = resolvedCycleId,
                CycleSequence = cycleSequence
            }
        ]
    };
}

static void AssertEqual<T>(T expected, T actual, string message)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"{message} Expected: {expected}. Actual: {actual}.");
    }
}
