using Awing.EnvironmentControl.Infrastructure;
using Awing.EnvironmentControl.Validation.Services;

var root = args.Length > 0 ? args[0] : @"e:\tfs\ESC\codex";
var databasePath = Path.Combine(root, "AwingIoT.db");

try
{
    var repository = new EnvironmentControlConfigurationRepository();
    var configuration = repository.Load(databasePath);
    var verifier = new VentilationScenarioVerificationService();
    var result = verifier.VerifyMinimumToLongitudinal(
        configuration,
        new DateTimeOffset(2026, 4, 18, 8, 0, 0, TimeSpan.FromHours(8)));

    foreach (var line in result.Logs)
    {
        Console.WriteLine(line);
    }

    Console.WriteLine();
    Console.WriteLine(result.Passed ? "VERIFICATION PASSED" : "VERIFICATION FAILED");
    Environment.ExitCode = result.Passed ? 0 : 1;
}
catch (Exception exception)
{
    Console.WriteLine($"EXCEPTION: {exception.GetType().FullName}");
    Console.WriteLine($"MESSAGE: {exception.Message}");
    if (exception.InnerException is not null)
    {
        Console.WriteLine($"INNER: {exception.InnerException.GetType().FullName}");
        Console.WriteLine($"INNER MESSAGE: {exception.InnerException.Message}");
    }

    Environment.ExitCode = 2;
}
