using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Awing.EnvironmentControl.Domain.Runtime.Models;

namespace Awing.EnvironmentControl.Domain.Runtime.Execution;

internal static class ControlCommandKeyBuilder
{
    public static string BuildCommandKey(ControlCommand command)
    {
        var raw = string.Create(
            CultureInfo.InvariantCulture,
            $"{command.Timestamp.UtcTicks}|{(int)command.EquipmentType}|{command.EquipmentId}|{(int)command.CommandType}|{command.Value?.ToString("R", CultureInfo.InvariantCulture) ?? "-"}|{command.Unit ?? "-"}|{command.CycleId}|{command.CycleSequence}");
        return Hash(raw);
    }

    public static string BuildLogicalCommandKey(ControlCommand command)
    {
        var raw = string.Create(
            CultureInfo.InvariantCulture,
            $"{(int)command.EquipmentType}|{command.EquipmentId}|{(int)command.CommandType}|{command.Value?.ToString("R", CultureInfo.InvariantCulture) ?? "-"}|{command.Unit ?? "-"}|{command.CycleId}");
        return Hash(raw);
    }

    private static string Hash(string raw)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes);
    }
}
