param([switch]$Check)

$project = Join-Path $PSScriptRoot '../PeripheralBatteryMonitor.csproj'
$options = @()
if ($Check) {
    $options += '--verify-no-changes'
}
dotnet format whitespace $project @options
exit $LASTEXITCODE
