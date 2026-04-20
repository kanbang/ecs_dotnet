namespace Awing.EnvironmentControl.Domain.Configurations;

public enum DayAgeSelectionMode
{
    Nearest = 0,
    MaxBelowOrEqual = 1,
    MinAboveOrEqual = 2,
    LinearInterpolation = 3
}