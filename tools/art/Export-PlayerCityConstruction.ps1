# Bake the build menu's 10 PNG pairs from the selected transparent masters with ImageMagick 7.
# The RGB image and the team-mask data share a fixed canvas. Never trim either separately.
[CmdletBinding()]
param([ValidateRange(30, 39)][int[]] $Type = (30..39))
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$source = Join-Path $root 'asset-sources/PlayerCity/Construction/r1'
$runtime = Join-Path $root 'sanguo/Assets/Game/Content/Shared/PlayerCity'
foreach ($id in $Type) {
    $side = if ($id -lt 36) { 512 } else { 256 }
    $inset = $side * 31 / 32
    $art = Join-Path $runtime "$id.png"
    $team = Join-Path $runtime "Team$id.png"
    & magick (Join-Path $source "$id.png") -filter Lanczos -resize "${inset}x${inset}" `
        -background none -gravity center -extent "${side}x${side}" -strip "PNG32:$art"
    if ($LASTEXITCODE) { throw "Building $id export failed." }

    # Warm lanterns over the inn curtains suppress their blue channel.
    $mask = if ($id -eq 31) { 'a>0.2 ? clamp((min(g,b+0.04)-r-0.005)*20) : 0' }
            else { 'a>0.2 ? clamp((min(g,b)-r-0.01)*8) : 0' }
    & magick $art -channel R -fx $mask `
        -separate +channel -alpha off -strip "PNG24:$team"
    if ($LASTEXITCODE) { throw "Team $id export failed." }
    Write-Output "$id  ${side}x${side}  $((Get-FileHash -LiteralPath $art).Hash)  $((Get-FileHash -LiteralPath $team).Hash)"
}
