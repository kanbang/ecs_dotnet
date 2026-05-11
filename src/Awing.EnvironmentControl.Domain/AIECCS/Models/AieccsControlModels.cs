namespace Awing.EnvironmentControl.Domain.AIECCS.Models;

public sealed record FanCommand(
    string FanId,
    bool ShouldRun,
    double? FrequencyPercent);

public sealed record InletCommand(
    string InletId,
    double? OpeningPercent);

public sealed record CoolingCommand(
    string DeviceId,
    bool Enabled,
    double? IntensityPercent);

public sealed record ControlCandidate(
    string CandidateId,
    string Mode,
    IReadOnlyList<FanCommand> FanCommands,
    IReadOnlyList<InletCommand> InletCommands,
    IReadOnlyList<CoolingCommand> CoolingCommands,
    double Score,
    IReadOnlyList<string> ScoreReasons);

public sealed record ControlDecision(
    string Mode,
    IReadOnlyList<FanCommand> FanCommands,
    IReadOnlyList<InletCommand> InletCommands,
    IReadOnlyList<CoolingCommand> CoolingCommands,
    double Score,
    IReadOnlyList<string> Reasons);
