$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $root
try
{
    dotnet run --project ".\Awing.EnvironmentControl.Ecs.Simulator\Awing.EnvironmentControl.Ecs.Simulator.csproj" --no-build
}
finally
{
    Pop-Location
}
