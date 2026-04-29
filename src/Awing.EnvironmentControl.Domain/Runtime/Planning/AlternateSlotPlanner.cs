using Awing.EnvironmentControl.Domain.Configurations;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Planning;

internal static class AlternateSlotPlanner
{
    public static int Advance(int currentAlternateSlot, VentilationExecutionTarget target)
    {
        var alternateFanCount = target.TransitionalLevel?.FanUnitList.Count(fan => fan.OperationMode == FanOperationMode.Alternately) ?? 0;
        return Advance(currentAlternateSlot, alternateFanCount, target.AlternateRunCount);
    }

    public static int Advance(int currentAlternateSlot, int alternateFanCount, int alternateRunCount) =>
        alternateFanCount == 0 || alternateRunCount <= 0
            ? currentAlternateSlot
            : (currentAlternateSlot + alternateRunCount) % alternateFanCount;

    public static int ResolveAlternatingFanCount(EnvironmentControlConfiguration configuration, VentilationCyclePlan cycle)
    {
        if (cycle.Mode != VentilationMode.TransitionalVentilation || string.IsNullOrWhiteSpace(cycle.Level))
        {
            return 0;
        }

        return configuration.Ventilation.TransitionalLevels
            .FirstOrDefault(level => string.Equals(level.LevelName, cycle.Level, StringComparison.Ordinal))
            ?.FanUnitList.Count(fan => fan.OperationMode == FanOperationMode.Alternately)
            ?? 0;
    }
}
