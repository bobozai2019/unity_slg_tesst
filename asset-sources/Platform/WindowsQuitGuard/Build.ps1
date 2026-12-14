param([switch]$Probe, [switch]$Contract)
if ($Probe -and $Contract) { throw 'Choose one native test tool.' }
$testTool = $Probe -or $Contract
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install the Visual Studio C++ x64 build tools to rebuild this native artifact.' }
$vc = Get-ChildItem -LiteralPath (Join-Path $vs 'VC/Tools/MSVC') -Directory | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'lib/x64/libcmt.lib') } | Sort-Object { [version]$_.Name } | Select-Object -Last 1 -ExpandProperty FullName
$sdk = (Get-ItemProperty -LiteralPath 'HKLM:/SOFTWARE/WOW6432Node/Microsoft/Microsoft SDKs/Windows/v10.0').InstallationFolder
$version = Get-ChildItem -LiteralPath (Join-Path $sdk 'Lib') -Directory | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'um/x64/User32.lib') } | Sort-Object { [version]$_.Name } | Select-Object -Last 1 -ExpandProperty Name
$stage = Join-Path $repo '.tmp/four-biomes/native-windows-quit-guard'
New-Item -ItemType Directory -Force -Path $stage | Out-Null
$source = if ($Probe) { Join-Path $repo 'sanguo/Assets/Game/Tests/Fixtures/Native/WindowsQuitProbe.cpp' } elseif ($Contract) { Join-Path $repo 'sanguo/Assets/Game/Tests/Fixtures/Native/WindowsQuitGuardContract.cpp' } else { Join-Path $PSScriptRoot 'WindowsQuitGuard.cpp' }
$name = if ($Probe) { 'WindowsQuitProbe' } elseif ($Contract) { 'WindowsQuitGuardContract' } else { 'SanguoWindowGuard' }
$extension = if ($testTool) { '.exe' } else { '.dll' }
$binary = Join-Path $stage ($name+$extension)
$arguments = @('/nologo','/std:c++17','/EHsc','/MT','/O2','/W4','/WX','/guard:cf','/DUNICODE','/D_UNICODE','/D_WIN32_WINNT=0x0A00',('/I'+$vc+'/include'),('/I'+$sdk+'/Include/'+$version+'/ucrt'),('/I'+$sdk+'/Include/'+$version+'/shared'),('/I'+$sdk+'/Include/'+$version+'/um'),('/Fo'+$stage+'/'+$name+'.obj'),('/Fe'+$binary))
if (!$testTool) { $arguments += '/LD' }
$arguments += @($source,'/link',('/LIBPATH:'+$vc+'/lib/x64'),('/LIBPATH:'+$sdk+'/Lib/'+$version+'/ucrt/x64'),('/LIBPATH:'+$sdk+'/Lib/'+$version+'/um/x64'),'User32.lib','/DYNAMICBASE','/NXCOMPAT','/GUARD:CF')
if ($Probe) { $arguments += @('Ole32.lib','OleAut32.lib','Uuid.lib') } else { $arguments += 'Comctl32.lib' }
& ($vc+'/bin/Hostx64/x64/cl.exe') @arguments
if ($LASTEXITCODE -ne 0) { throw 'Native compilation failed' }
if (!$testTool)
{
    $destination = Join-Path $repo 'sanguo/Assets/Game/Runtime/Platform/Plugins/x86_64/SanguoWindowGuard.dll'
    New-Item -ItemType Directory -Force -Path (Split-Path $destination) | Out-Null
    Copy-Item -LiteralPath $binary -Destination $destination
    @{ schemaVersion=1; target='Windows x86_64'; sourceSha256=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant(); binarySha256=(Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash.ToLowerInvariant(); compilerVersion=(Split-Path $vc -Leaf); sdkVersion=$version } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'build-receipt.json') -Encoding utf8
}
Write-Output $binary
