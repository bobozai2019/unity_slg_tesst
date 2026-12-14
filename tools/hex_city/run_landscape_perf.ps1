param(
    [ValidateSet('All', 'Tour')]
    [string]$Suite = 'All',
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath "$PSScriptRoot/../../sanguo").Path
$response = unity status --format json --project-path $project
if ($LASTEXITCODE -ne 0) { throw 'Unity status failed.' }
$editors = @((($response | ConvertFrom-Json).data.instances) | Where-Object {
    $_.projectPath -eq $project -and $_.role -eq 'main'
})
if ($editors.Count -ne 1) { throw 'Expected one main Unity editor for sanguo.' }
$editorId = $editors[0].pid

function Assert-LandscapeIdle {
    $response = unity command editor status --format json --project-path $project
    if ($LASTEXITCODE -ne 0) { throw 'Editor status failed.' }
    $state = $response | ConvertFrom-Json
    if ($state.projectPath -ne $project -or $state.unityVersion -ne '6000.4.0f1' -or
        $state.role -ne 'main' -or $state.status -ne 'ready' -or
        $state.compiling -ne $false -or $state.domainReloadInProgress -ne $false -or
        $state.playMode -ne 'stopped' -or $state.sceneDirty -ne $false -or
        $state.foreground -ne $true) {
        throw "Editor not ready for foreground capture. $response"
    }
    $editor = Get-Process -Id $editorId
    if ($editor.MainWindowTitle -notmatch 'FourBiomesWorld') {
        throw 'Open the saved FourBiomesWorld scene before capture.'
    }
    $workers = @(Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object {
        $_.CommandLine -match 'AssetImportWorker' -and
        ($_.ParentProcessId -eq $editorId -or
         $_.CommandLine.Replace('/', '\') -match [regex]::Escape($project))
    })
    if ($workers.Count -gt 0) { throw 'Import workers still running. Wait for idle shutdown.' }
    $recent = Get-ChildItem -LiteralPath "$project/Logs" -Filter 'AssetImportWorker*.log' |
        Where-Object { $_.LastWriteTimeUtc -gt [datetime]::UtcNow.AddSeconds(-15) }
    if ($recent) { throw 'Import worker log changed in the last 15 seconds.' }
    Write-Output "[$([datetime]::Now.ToString('o'))] editor=$editorId foreground=true workers=0 reload=$($state.codeLoadCount)"
    return $state.codeLoadCount
}

$first = @(Assert-LandscapeIdle)
Write-Output $first[0]
Start-Sleep -Seconds 15
$last = @(Assert-LandscapeIdle)
Write-Output $last[0]
if ($first[-1] -ne $last[-1]) { throw 'Code reloaded during preflight.' }
if ($CheckOnly) { return }
$filter = 'Sanguo.Tests.CityBaselineTests.LandscapePerf'
if ($Suite -eq 'Tour') { $filter += 'Tour' }
unity command test run --mode playmode --async-tests true --include-explicit true --filter $filter --format json --project-path $project
if ($LASTEXITCODE -ne 0) { throw 'Check test submission status before retrying.' }
