using System.Reflection;
using Awing.EnvironmentControl.Domain.AIECCS.Models;
using Awing.EnvironmentControl.Domain.AIECCS.Runtime;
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
    ("Cancelled logical command may be replanned as a new pending command", CancelledLogicalCommandMayBeReplannedAsNewPendingCommand),
    ("AIECCS V1 perceived temperature drops with air speed", AieccsV1PerceivedTemperatureDropsWithAirSpeed),
    ("AIECCS V1 demand increases with ammonia and humidity", AieccsV1DemandIncreasesWithAmmoniaAndHumidity),
    ("AIECCS cycle engine produces a pulse-ventilation-safe decision", AieccsCycleEngineProducesPulseVentilationSafeDecision),
    ("AIECCS V1 dynamic parameter estimator emits L_f and C_d", AieccsV1DynamicParameterEstimatorEmitsLeakAndDischargeCoefficients),
    ("AIECCS V1 dynamic parameter estimator smooths repeated updates", AieccsV1DynamicParameterEstimatorSmoothsRepeatedUpdates),
    ("AIECCS ventilation demand increases minimum airflow with higher L_f", AieccsVentilationDemandIncreasesMinimumAirflowWithHigherLeakage),
    ("AIECCS ventilation demand compensates for lower C_d", AieccsVentilationDemandCompensatesForLowerDischargeCoefficient),
    ("AIECCS V1 dynamic parameter estimator emits moisture production coefficient", AieccsV1DynamicParameterEstimatorEmitsMoistureProductionCoefficient),
    ("AIECCS ventilation demand increases with higher moisture production coefficient", AieccsVentilationDemandIncreasesWithHigherMoistureProductionCoefficient),
    ("AIECCS V1 dynamic parameter estimator emits wet pad efficiency", AieccsV1DynamicParameterEstimatorEmitsWetPadEfficiency),
    ("AIECCS cooling demand increases with higher wet pad efficiency", AieccsCoolingDemandIncreasesWithHigherWetPadEfficiency),
    ("AIECCS cooling demand stays off below threshold", AieccsCoolingDemandStaysOffBelowThreshold),
    ("AIECCS control solver emits cooling commands when cooling is enabled", AieccsControlSolverEmitsCoolingCommandsWhenCoolingEnabled),
    ("AIECCS cycle engine carries cooling commands into safety decision", AieccsCycleEngineCarriesCoolingCommandsIntoSafetyDecision),
    ("AIECCS safety judge keeps cooling on for minimum hold cycles", AieccsSafetyJudgeKeepsCoolingOnForMinimumHoldCycles),
    ("AIECCS safety judge suppresses wet pad under high humidity", AieccsSafetyJudgeSuppressesWetPadUnderHighHumidity),
    ("AIECCS safety judge links wet pad with ventilation", AieccsSafetyJudgeLinksWetPadWithVentilation),
    ("AIECCS safety judge honors custom cooling constraint parameters", AieccsSafetyJudgeHonorsCustomCoolingConstraintParameters)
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

static void AieccsV1PerceivedTemperatureDropsWithAirSpeed()
{
    var calculator = new V1PerceivedTemperatureCalculator();
    var lowAirSpeedState = new EstimatedEnvironmentState(
        DateTimeOffset.UtcNow,
        IndoorTemperatureC: 30,
        IndoorHumidityPercent: 80,
        OutdoorTemperatureC: 20,
        OutdoorHumidityPercent: 50,
        StaticPressurePa: 25,
        AirSpeedMetersPerSecond: 0.2,
        AmmoniaPpm: 5,
        CarbonDioxidePpm: 1500,
        new StateQualityReport(false, Array.Empty<string>()));
    var highAirSpeedState = lowAirSpeedState with { AirSpeedMetersPerSecond = 2.0 };

    var lowAirSpeedResult = calculator.Calculate(lowAirSpeedState, new PsychrometricState(null, null, null), new Dictionary<string, ParameterEstimate>());
    var highAirSpeedResult = calculator.Calculate(highAirSpeedState, new PsychrometricState(null, null, null), new Dictionary<string, ParameterEstimate>());

    AssertTrue(lowAirSpeedResult.ValueC > highAirSpeedResult.ValueC, "Higher air speed should reduce V1 perceived temperature.");
}

static void AieccsV1DemandIncreasesWithAmmoniaAndHumidity()
{
    var generator = new V1VentilationDemandGenerator();
    var input = CreateAieccsInput(ammoniaPpm: 5, humidityPercent: 65);
    var badAirInput = CreateAieccsInput(ammoniaPpm: 25, humidityPercent: 82);

    var normalDemand = generator.Generate(
        input,
        CreateEstimatedState(input),
        new PsychrometricState(null, null, null),
        new PerceivedTemperature(24, "v1", ["test"]),
        new Dictionary<string, ParameterEstimate>());
    var badAirDemand = generator.Generate(
        badAirInput,
        CreateEstimatedState(badAirInput),
        new PsychrometricState(null, null, null),
        new PerceivedTemperature(24, "v1", ["test"]),
        new Dictionary<string, ParameterEstimate>());

    AssertTrue(
        badAirDemand.TargetAirflowCubicMetersPerHour > normalDemand.TargetAirflowCubicMetersPerHour,
        "High ammonia and humidity should increase ventilation demand.");
}

static void AieccsCycleEngineProducesPulseVentilationSafeDecision()
{
    var engine = new AieccsCycleEngine(
        new PassThroughEnvironmentStateEstimator(),
        new V1PhysicsStateCalculator(),
        new V1PerceivedTemperatureCalculator(),
        new V1DynamicParameterEstimator(),
        new V1DemandCoordinator(new V1VentilationDemandGenerator()),
        new V1ControlSolver(),
        new ApproveFirstCandidateSafetyJudge());

    var input = CreateAieccsInput(
        indoorTemperatureC: 22.1,
        humidityPercent: 60,
        airSpeedMetersPerSecond: 0.3,
        ammoniaPpm: 5,
        fanCount: 2,
        inletCount: 1,
        quantity: 100);

    var result = engine.RunCycle(input);

    AssertEqual(true, result.SafetyDecision.Approved, "Stage1 safety judge should approve the primary candidate.");
    AssertEqual("PulseVentilation", result.SafetyDecision.Decision.Mode, "Low demand scenario should allow pulse ventilation in V1.");
    AssertEqual(1, result.Candidates.Count, "V1 solver should currently return one candidate.");
}

static void AieccsV1DynamicParameterEstimatorEmitsLeakAndDischargeCoefficients()
{
    var estimator = new V1DynamicParameterEstimator();
    var input = CreateAieccsInput(staticPressurePa: 28, inletCount: 2);
    var state = CreateEstimatedState(input);

    var result = estimator.Estimate(input, state, null);

    AssertTrue(result.ContainsKey("L_f"), "Dynamic parameter estimator should emit L_f.");
    AssertTrue(result.ContainsKey("C_d"), "Dynamic parameter estimator should emit C_d.");
    AssertTrue(result["L_f"].Value >= 0.02 && result["L_f"].Value <= 0.35, "L_f should stay in physical placeholder range.");
    AssertTrue(result["C_d"].Value >= 0.5 && result["C_d"].Value <= 0.85, "C_d should stay in physical placeholder range.");
}

static void AieccsV1DynamicParameterEstimatorSmoothsRepeatedUpdates()
{
    var estimator = new V1DynamicParameterEstimator();
    var firstInput = CreateAieccsInput(staticPressurePa: 18, inletCount: 1);
    var secondInput = CreateAieccsInput(staticPressurePa: 45, inletCount: 1);
    var firstState = CreateEstimatedState(firstInput);
    var firstEstimates = estimator.Estimate(firstInput, firstState, null);
    var previousState = new AieccsCycleState(null, firstEstimates);
    var secondState = CreateEstimatedState(secondInput);
    var secondEstimates = estimator.Estimate(secondInput, secondState, previousState);

    AssertTrue(firstEstimates["L_f"].Value != secondEstimates["L_f"].Value, "L_f should update across repeated estimates.");
    AssertTrue(firstEstimates["C_d"].Value != secondEstimates["C_d"].Value, "C_d should update across repeated estimates.");
}

static void AieccsV1DynamicParameterEstimatorEmitsMoistureProductionCoefficient()
{
    var estimator = new V1DynamicParameterEstimator();
    var input = CreateAieccsInput(humidityPercent: 82, quantity: 1200);
    var state = CreateEstimatedState(input);

    var result = estimator.Estimate(input, state, null);

    AssertTrue(result.ContainsKey("MoistureProductionCoefficient"), "Dynamic parameter estimator should emit moisture production coefficient.");
    AssertTrue(
        result["MoistureProductionCoefficient"].Value >= 0.6 && result["MoistureProductionCoefficient"].Value <= 2.5,
        "Moisture production coefficient should stay in physical placeholder range.");
}

static void AieccsVentilationDemandIncreasesMinimumAirflowWithHigherLeakage()
{
    var generator = new V1VentilationDemandGenerator();
    var input = CreateAieccsInput(quantity: 1000, humidityPercent: 60, ammoniaPpm: 5);
    var state = CreateEstimatedState(input);
    var psychrometricState = new PsychrometricState(null, null, null);
    var perceivedTemperature = new PerceivedTemperature(22.0, "v1", ["test"]);

    var lowLeakDemand = generator.Generate(
        input,
        state,
        psychrometricState,
        perceivedTemperature,
        new Dictionary<string, ParameterEstimate>
        {
            ["L_f"] = new("L_f", 0.05, 0.5, input.Timestamp, "test"),
            ["C_d"] = new("C_d", 0.62, 0.5, input.Timestamp, "test")
        });
    var highLeakDemand = generator.Generate(
        input,
        state,
        psychrometricState,
        perceivedTemperature,
        new Dictionary<string, ParameterEstimate>
        {
            ["L_f"] = new("L_f", 0.25, 0.5, input.Timestamp, "test"),
            ["C_d"] = new("C_d", 0.62, 0.5, input.Timestamp, "test")
        });

    AssertTrue(
        highLeakDemand.MinimumAirflowCubicMetersPerHour > lowLeakDemand.MinimumAirflowCubicMetersPerHour,
        "Higher L_f should increase minimum airflow compensation.");
}

static void AieccsVentilationDemandCompensatesForLowerDischargeCoefficient()
{
    var generator = new V1VentilationDemandGenerator();
    var input = CreateAieccsInput(quantity: 1000, indoorTemperatureC: 26.0, humidityPercent: 70, ammoniaPpm: 5);
    var state = CreateEstimatedState(input);
    var psychrometricState = new PsychrometricState(null, null, null);
    var perceivedTemperature = new PerceivedTemperature(25.0, "v1", ["test"]);

    var highCdDemand = generator.Generate(
        input,
        state,
        psychrometricState,
        perceivedTemperature,
        new Dictionary<string, ParameterEstimate>
        {
            ["L_f"] = new("L_f", 0.10, 0.5, input.Timestamp, "test"),
            ["C_d"] = new("C_d", 0.75, 0.5, input.Timestamp, "test")
        });
    var lowCdDemand = generator.Generate(
        input,
        state,
        psychrometricState,
        perceivedTemperature,
        new Dictionary<string, ParameterEstimate>
        {
            ["L_f"] = new("L_f", 0.10, 0.5, input.Timestamp, "test"),
            ["C_d"] = new("C_d", 0.50, 0.5, input.Timestamp, "test")
        });

    AssertTrue(
        lowCdDemand.TargetAirflowCubicMetersPerHour > highCdDemand.TargetAirflowCubicMetersPerHour,
        "Lower C_d should require higher airflow target compensation.");
}

static void AieccsVentilationDemandIncreasesWithHigherMoistureProductionCoefficient()
{
    var generator = new V1VentilationDemandGenerator();
    var input = CreateAieccsInput(quantity: 1000, indoorTemperatureC: 22.0, humidityPercent: 82, ammoniaPpm: 5);
    var state = CreateEstimatedState(input);
    var psychrometricState = new PsychrometricState(null, null, null);
    var perceivedTemperature = new PerceivedTemperature(22.0, "v1", ["test"]);

    var lowMoistureDemand = generator.Generate(
        input,
        state,
        psychrometricState,
        perceivedTemperature,
        new Dictionary<string, ParameterEstimate>
        {
            ["L_f"] = new("L_f", 0.10, 0.5, input.Timestamp, "test"),
            ["C_d"] = new("C_d", 0.62, 0.5, input.Timestamp, "test"),
            ["MoistureProductionCoefficient"] = new("MoistureProductionCoefficient", 0.8, 0.4, input.Timestamp, "test")
        });
    var highMoistureDemand = generator.Generate(
        input,
        state,
        psychrometricState,
        perceivedTemperature,
        new Dictionary<string, ParameterEstimate>
        {
            ["L_f"] = new("L_f", 0.10, 0.5, input.Timestamp, "test"),
            ["C_d"] = new("C_d", 0.62, 0.5, input.Timestamp, "test"),
            ["MoistureProductionCoefficient"] = new("MoistureProductionCoefficient", 1.8, 0.4, input.Timestamp, "test")
        });

    AssertTrue(
        highMoistureDemand.TargetAirflowCubicMetersPerHour > lowMoistureDemand.TargetAirflowCubicMetersPerHour,
        "Higher moisture production coefficient should increase humidity-driven airflow compensation.");
}

static void AieccsV1DynamicParameterEstimatorEmitsWetPadEfficiency()
{
    var estimator = new V1DynamicParameterEstimator();
    var input = CreateAieccsInput(
        indoorTemperatureC: 29,
        outdoorTemperatureC: 34,
        outdoorHumidityPercent: 48,
        humidityPercent: 68);
    var state = CreateEstimatedState(input);

    var result = estimator.Estimate(input, state, null);

    AssertTrue(result.ContainsKey("WetPadEfficiency"), "Dynamic parameter estimator should emit wet pad efficiency.");
    AssertTrue(
        result["WetPadEfficiency"].Value >= 0.45 && result["WetPadEfficiency"].Value <= 0.90,
        "Wet pad efficiency should stay in physical placeholder range.");
}

static void AieccsCoolingDemandIncreasesWithHigherWetPadEfficiency()
{
    var coordinator = new V1DemandCoordinator(new V1VentilationDemandGenerator());
    var input = CreateAieccsInput(
        quantity: 1000,
        indoorTemperatureC: 31.0,
        outdoorTemperatureC: 35.0,
        outdoorHumidityPercent: 45,
        humidityPercent: 65,
        airSpeedMetersPerSecond: 0.2);
    var state = CreateEstimatedState(input);
    var psychrometricState = new PsychrometricState(null, null, null);
    var perceivedTemperature = new PerceivedTemperature(30.5, "v1", ["test"]);

    var lowEfficiencyDemand = coordinator.BuildDemand(
        input,
        state,
        psychrometricState,
        perceivedTemperature,
        new Dictionary<string, ParameterEstimate>
        {
            ["WetPadEfficiency"] = new("WetPadEfficiency", 0.50, 0.4, input.Timestamp, "test")
        });
    var highEfficiencyDemand = coordinator.BuildDemand(
        input,
        state,
        psychrometricState,
        perceivedTemperature,
        new Dictionary<string, ParameterEstimate>
        {
            ["WetPadEfficiency"] = new("WetPadEfficiency", 0.85, 0.4, input.Timestamp, "test")
        });

    AssertTrue(highEfficiencyDemand.Cooling.Enabled, "Higher wet pad efficiency scenario should enable cooling demand.");
    AssertTrue(
        highEfficiencyDemand.Cooling.TargetCoolingPowerKw > lowEfficiencyDemand.Cooling.TargetCoolingPowerKw,
        "Higher wet pad efficiency should increase cooling-side effective demand.");
}

static void AieccsCoolingDemandStaysOffBelowThreshold()
{
    var coordinator = new V1DemandCoordinator(new V1VentilationDemandGenerator());
    var input = CreateAieccsInput(
        quantity: 1000,
        indoorTemperatureC: 24.0,
        outdoorTemperatureC: 27.0,
        outdoorHumidityPercent: 55,
        humidityPercent: 60,
        airSpeedMetersPerSecond: 0.6);
    var state = CreateEstimatedState(input);
    var psychrometricState = new PsychrometricState(null, null, null);
    var perceivedTemperature = new PerceivedTemperature(25.0, "v1", ["test"]);

    var demand = coordinator.BuildDemand(
        input,
        state,
        psychrometricState,
        perceivedTemperature,
        new Dictionary<string, ParameterEstimate>
        {
            ["WetPadEfficiency"] = new("WetPadEfficiency", 0.80, 0.4, input.Timestamp, "test")
        });

    AssertEqual(false, demand.Cooling.Enabled, "Cooling demand should stay off below perceived temperature threshold.");
    AssertEqual(null, demand.Cooling.TargetCoolingPowerKw, "Cooling power should remain null below threshold.");
}

static void AieccsControlSolverEmitsCoolingCommandsWhenCoolingEnabled()
{
    var solver = new V1ControlSolver();
    var demand = new CoordinatedDemand(
        Ventilation: new VentilationDemand(1800, 700, 8000, 800, false, null, ["TransitionalVentilation"], ["test"]),
        Heating: new HeatingDemand(null, false, ["test"]),
        Cooling: new CoolingDemand(4.2, true, ["test"]),
        PriorityMode: "VentilationFirst",
        CoordinationReasons: ["test"]);
    var state = new EstimatedEnvironmentState(
        DateTimeOffset.UtcNow,
        IndoorTemperatureC: 31,
        IndoorHumidityPercent: 65,
        OutdoorTemperatureC: 35,
        OutdoorHumidityPercent: 45,
        StaticPressurePa: 25,
        AirSpeedMetersPerSecond: 0.2,
        AmmoniaPpm: 5,
        CarbonDioxidePpm: 1600,
        new StateQualityReport(false, Array.Empty<string>()));
    var input = CreateAieccsInput(fanCount: 3, inletCount: 2);

    var candidates = solver.Solve(demand, state, input.Equipment);

    AssertEqual(1, candidates.Count, "V1 solver should emit one candidate.");
    AssertTrue(candidates[0].CoolingCommands.Any(command => command.Enabled), "Cooling-enabled demand should produce enabled cooling commands.");
    AssertTrue(candidates[0].Mode.Contains("Cooling", StringComparison.Ordinal), "Cooling-enabled candidate mode should expose cooling suffix.");
}

static void AieccsCycleEngineCarriesCoolingCommandsIntoSafetyDecision()
{
    var engine = new AieccsCycleEngine(
        new PassThroughEnvironmentStateEstimator(),
        new V1PhysicsStateCalculator(),
        new V1PerceivedTemperatureCalculator(),
        new V1DynamicParameterEstimator(),
        new V1DemandCoordinator(new V1VentilationDemandGenerator()),
        new V1ControlSolver(),
        new ApproveFirstCandidateSafetyJudge());
    var input = CreateAieccsInput(
        indoorTemperatureC: 31.0,
        outdoorTemperatureC: 35.0,
        outdoorHumidityPercent: 45,
        humidityPercent: 65,
        airSpeedMetersPerSecond: 0.2,
        quantity: 1000);

    var result = engine.RunCycle(input);

    AssertTrue(result.CoordinatedDemand.Cooling.Enabled, "Hot scenario should enable cooling demand.");
    AssertTrue(result.SafetyDecision.Decision.CoolingCommands.Any(command => command.Enabled), "Safety decision should carry enabled cooling commands.");
}

static void AieccsSafetyJudgeKeepsCoolingOnForMinimumHoldCycles()
{
    var judge = new ApproveFirstCandidateSafetyJudge();
    var demand = new CoordinatedDemand(
        new VentilationDemand(900, 700, 8000, 800, true, TimeSpan.FromMinutes(5), ["MiniVentilation"], ["test"]),
        new HeatingDemand(null, false, ["test"]),
        new CoolingDemand(null, false, ["test"]),
        "VentilationFirst",
        ["test"]);
    var state = new EstimatedEnvironmentState(
        DateTimeOffset.UtcNow,
        IndoorTemperatureC: 26,
        IndoorHumidityPercent: 70,
        OutdoorTemperatureC: 28,
        OutdoorHumidityPercent: 50,
        StaticPressurePa: 25,
        AirSpeedMetersPerSecond: 0.5,
        AmmoniaPpm: 5,
        CarbonDioxidePpm: 1500,
        new StateQualityReport(false, Array.Empty<string>()));
    var candidates = new[]
    {
        new ControlCandidate(
            "test",
            "MiniVentilation",
            [new FanCommand("Fan-1", true, 35)],
            [new InletCommand("Inlet-1", 20)],
            [new CoolingCommand("CoolingLoop", false, 0), new CoolingCommand("WetPad", false, 0)],
            0,
            ["test"])
    };
    var previousState = new AieccsCycleState(
        null,
        new Dictionary<string, ParameterEstimate>(),
        new CoolingConstraintState(true, 1, true, 1));

    var decision = judge.Evaluate(CreateAieccsInput(), demand, state, candidates, previousState).Decision;

    AssertTrue(decision.CoolingCommands.Any(command => command.DeviceId == "CoolingLoop" && command.Enabled), "Cooling loop should stay on during minimum hold cycles.");
    AssertTrue(decision.CoolingCommands.Any(command => command.DeviceId == "WetPad" && command.Enabled), "Wet pad should stay on during minimum hold cycles.");
}

static void AieccsSafetyJudgeSuppressesWetPadUnderHighHumidity()
{
    var judge = new ApproveFirstCandidateSafetyJudge();
    var demand = new CoordinatedDemand(
        new VentilationDemand(1800, 700, 8000, 800, false, null, ["TransitionalVentilation"], ["test"]),
        new HeatingDemand(null, false, ["test"]),
        new CoolingDemand(4.0, true, ["test"]),
        "VentilationFirst",
        ["test"]);
    var state = new EstimatedEnvironmentState(
        DateTimeOffset.UtcNow,
        IndoorTemperatureC: 31,
        IndoorHumidityPercent: 88,
        OutdoorTemperatureC: 35,
        OutdoorHumidityPercent: 45,
        StaticPressurePa: 25,
        AirSpeedMetersPerSecond: 0.3,
        AmmoniaPpm: 5,
        CarbonDioxidePpm: 1500,
        new StateQualityReport(false, Array.Empty<string>()));
    var candidates = new[]
    {
        new ControlCandidate(
            "test",
            "TransitionalVentilation+Cooling",
            [new FanCommand("Fan-1", true, 40)],
            [new InletCommand("Inlet-1", 30)],
            [new CoolingCommand("CoolingLoop", true, 40), new CoolingCommand("WetPad", true, 40)],
            0,
            ["test"])
    };

    var decision = judge.Evaluate(CreateAieccsInput(), demand, state, candidates, null).Decision;

    AssertTrue(decision.CoolingCommands.Any(command => command.DeviceId == "CoolingLoop" && command.Enabled), "Cooling loop may remain enabled under high humidity.");
    AssertTrue(decision.CoolingCommands.Any(command => command.DeviceId == "WetPad" && !command.Enabled), "Wet pad should be suppressed under high humidity.");
}

static void AieccsSafetyJudgeLinksWetPadWithVentilation()
{
    var judge = new ApproveFirstCandidateSafetyJudge();
    var demand = new CoordinatedDemand(
        new VentilationDemand(500, 400, 8000, 800, true, TimeSpan.FromMinutes(5), ["MiniVentilation"], ["test"]),
        new HeatingDemand(null, false, ["test"]),
        new CoolingDemand(3.5, true, ["test"]),
        "VentilationFirst",
        ["test"]);
    var state = new EstimatedEnvironmentState(
        DateTimeOffset.UtcNow,
        IndoorTemperatureC: 30,
        IndoorHumidityPercent: 70,
        OutdoorTemperatureC: 34,
        OutdoorHumidityPercent: 45,
        StaticPressurePa: 25,
        AirSpeedMetersPerSecond: 0.2,
        AmmoniaPpm: 5,
        CarbonDioxidePpm: 1500,
        new StateQualityReport(false, Array.Empty<string>()));
    var candidates = new[]
    {
        new ControlCandidate(
            "test",
            "PulseVentilation+Cooling",
            [new FanCommand("Fan-1", false, 0)],
            [new InletCommand("Inlet-1", 10)],
            [new CoolingCommand("CoolingLoop", true, 40), new CoolingCommand("WetPad", true, 40)],
            0,
            ["test"])
    };

    var decision = judge.Evaluate(CreateAieccsInput(), demand, state, candidates, null).Decision;

    AssertTrue(decision.FanCommands.Any(command => command.ShouldRun), "Wet pad should force at least one fan on.");
    AssertTrue(decision.InletCommands.All(command => (command.OpeningPercent ?? 0) >= 25), "Wet pad should raise minimum inlet opening.");
}

static void AieccsSafetyJudgeHonorsCustomCoolingConstraintParameters()
{
    var judge = new ApproveFirstCandidateSafetyJudge();
    var input = CreateAieccsInput() with
    {
        ControlParameters = new AieccsControlParameters(
            new CoolingConstraintParameters(
                MinimumEnabledHoldCycles: 1,
                WetPadHumiditySuppressionPercent: 90.0,
                WetPadMinimumInletOpeningPercent: 40.0,
                WetPadMinimumFanFrequencyPercent: 55.0))
    };
    var demand = new CoordinatedDemand(
        new VentilationDemand(500, 400, 8000, 800, true, TimeSpan.FromMinutes(5), ["MiniVentilation"], ["test"]),
        new HeatingDemand(null, false, ["test"]),
        new CoolingDemand(3.5, true, ["test"]),
        "VentilationFirst",
        ["test"]);
    var state = new EstimatedEnvironmentState(
        DateTimeOffset.UtcNow,
        IndoorTemperatureC: 30,
        IndoorHumidityPercent: 88,
        OutdoorTemperatureC: 34,
        OutdoorHumidityPercent: 45,
        StaticPressurePa: 25,
        AirSpeedMetersPerSecond: 0.2,
        AmmoniaPpm: 5,
        CarbonDioxidePpm: 1500,
        new StateQualityReport(false, Array.Empty<string>()));
    var candidates = new[]
    {
        new ControlCandidate(
            "test",
            "PulseVentilation+Cooling",
            [new FanCommand("Fan-1", false, 0)],
            [new InletCommand("Inlet-1", 10)],
            [new CoolingCommand("CoolingLoop", true, 40), new CoolingCommand("WetPad", true, 40)],
            0,
            ["test"])
    };
    var previousState = new AieccsCycleState(
        null,
        new Dictionary<string, ParameterEstimate>(),
        new CoolingConstraintState(true, 1, true, 1));

    var decision = judge.Evaluate(input, demand, state, candidates, previousState).Decision;

    AssertTrue(decision.CoolingCommands.Any(command => command.DeviceId == "WetPad" && command.Enabled), "Custom humidity threshold should allow wet pad at 88% humidity.");
    AssertTrue(decision.FanCommands.Any(command => command.ShouldRun && (command.FrequencyPercent ?? 0) >= 55), "Custom fan frequency floor should be applied.");
    AssertTrue(decision.InletCommands.All(command => (command.OpeningPercent ?? 0) >= 40), "Custom inlet opening floor should be applied.");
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

static AieccsCycleInput CreateAieccsInput(
    double indoorTemperatureC = 24,
    double humidityPercent = 70,
    double outdoorTemperatureC = 18,
    double outdoorHumidityPercent = 55,
    double staticPressurePa = 25,
    double airSpeedMetersPerSecond = 0.5,
    double ammoniaPpm = 8,
    double carbonDioxidePpm = 1500,
    int quantity = 1000,
    int fanCount = 3,
    int inletCount = 2)
{
    var fans = Enumerable.Range(1, fanCount)
        .Select(index => new FanStatusSnapshot($"Fan-{index}", false, 0, null))
        .ToArray();
    var inlets = Enumerable.Range(1, inletCount)
        .Select(index => new InletStatusSnapshot($"Inlet-{index}", 0))
        .ToArray();

    return new AieccsCycleInput(
        Timestamp: DateTimeOffset.UtcNow,
        Sensors: new SensorSnapshot(
            indoorTemperatureC,
            humidityPercent,
            outdoorTemperatureC,
            outdoorHumidityPercent,
            staticPressurePa,
            airSpeedMetersPerSecond,
            ammoniaPpm,
            carbonDioxidePpm),
        Equipment: new EquipmentStatusSnapshot(
            fans,
            inlets,
            HeatingEnabled: false,
            CoolingEnabled: false,
            WetPadEnabled: false),
        Flock: new FlockSnapshot(
            DayAge: 7,
            Quantity: quantity,
            AverageWeightKg: 0.2),
        ControlParameters: AieccsControlParameters.Default);
}

static EstimatedEnvironmentState CreateEstimatedState(AieccsCycleInput input) =>
    new(
        input.Timestamp,
        input.Sensors.IndoorTemperatureC,
        input.Sensors.IndoorHumidityPercent,
        input.Sensors.OutdoorTemperatureC,
        input.Sensors.OutdoorHumidityPercent,
        input.Sensors.StaticPressurePa,
        input.Sensors.AirSpeedMetersPerSecond,
        input.Sensors.AmmoniaPpm,
        input.Sensors.CarbonDioxidePpm,
        new StateQualityReport(false, Array.Empty<string>()));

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

static void AssertTrue(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}
