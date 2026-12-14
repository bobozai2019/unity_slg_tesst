param([string]$Editor = "C:/Program Files/Unity/Hub/Editor/6000.4.0f1/Editor/Unity.exe", [switch]$AfterEdit)
$ErrorActionPreference = 'Stop'
Set-Location "$PSScriptRoot/../.."
if (Test-Path 'sanguo/Temp/UnityLockfile') { throw "Unity project in use" }
$output = (New-Item -ItemType Directory -Path ("artifacts/tests/"+(Get-Date -Format yyyyMMdd-HHmmss)+"-battle-regression")).FullName
Write-Output $output
# Run both FourBiomes assemblies. Focused performance captures remain explicit.
$failed = @()
foreach ($mode in 'EditMode','PlayMode') {
    if ($AfterEdit -and $mode -eq "EditMode") { continue }
    $assembly = "Sanguo." + $mode + "Tests"
    $arguments = @(
        '-batchmode', '-projectPath', ('"{0}/sanguo"' -f $PWD),
        '-logFile', ('"{0}/{1}.log"' -f $output,$mode),
        '-runTests', '-testPlatform', $mode, '-assemblyNames', $assembly,
        '-testResults', ('"{0}/{1}.xml"' -f $output,$mode)
    )
    $p = Start-Process -FilePath $Editor -WindowStyle Hidden -PassThru -ArgumentList $arguments
    $p.WaitForExit()
    $results = Join-Path $output "$mode.xml"
    if (!(Test-Path -LiteralPath $results)) { throw "No results for $mode, check $output/$mode.log" }
    $result = ([xml](Get-Content -LiteralPath $results -Raw)).'test-run'
    Write-Output "$mode $($result.passed)/$($result.total) passed, $($result.skipped) skipped"
    if ($p.ExitCode -or $result.result -ne 'Passed' -or [int]$result.passed -le 0) { $failed += $mode }
}
if ($failed.Count) { throw "Regression failed $failed" }
