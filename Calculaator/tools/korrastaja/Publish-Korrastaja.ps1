<#
.SYNOPSIS
  Ehitab DXF korrastaja (repo jyri20-dev/DXF_korrastaja) ja paneb selle Calculaatori kõrvale kausta DxfKorrastaja\,
  kust päise nupp „DXF korrastaja” selle leiab (Services/KorrastajaLauncher.cs).

.EXAMPLE
  .\tools\korrastaja\Publish-Korrastaja.ps1 -Repo C:\src\DXF_korrastaja
  .\tools\korrastaja\Publish-Korrastaja.ps1 -Repo C:\src\DXF_korrastaja -Target "C:\Program Files\Calculaator"

.NOTES
  Korrastaja reeglid jäävad korrastaja reposse – siin ainult ehitatakse selle oma Build-Exe.ps1-ga.
  -SkipStepEngine jätab STEP-mootori (Python CAD runtime) välja, kui seda pole vaja või see pole saadaval.
#>
param(
    [Parameter(Mandatory = $true)][string]$Repo,
    [string]$Target,
    [string]$Configuration = 'Debug',
    [switch]$SkipStepEngine
)
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path -LiteralPath $Repo).Path
$build = Join-Path $repoRoot 'Build-Exe.ps1'
if (-not (Test-Path -LiteralPath $build)) { throw "Build-Exe.ps1 puudub: $build (kas see on DXF_korrastaja repo?)" }

if ([string]::IsNullOrWhiteSpace($Target)) {
    $calcRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
    $Target = Join-Path $calcRoot "src\Calculaator.App\bin\$Configuration\net8.0-windows"
}
$Target = [IO.Path]::GetFullPath($Target)
if (-not (Test-Path -LiteralPath $Target)) { throw "Calculaatori kausta ei leitud: $Target (ehita Calculaator enne või anna -Target)" }

# Build-Exe.ps1 nõuab uut kausta: ehitame ajutisse ja vahetame DxfKorrastaja\ alles pärast õnnestumist.
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$temp = Join-Path ([IO.Path]::GetTempPath()) "DxfKorrastaja-$stamp"
$buildArgs = @{ OutputDirectory = $temp }
if ($SkipStepEngine) { $buildArgs.SkipStepEngine = $true }
& $build @buildArgs
if (-not (Test-Path -LiteralPath (Join-Path $temp 'DxfSorter.App.exe'))) { throw "Ehitus ei andnud DxfSorter.App.exe-d ($temp)" }

$dest = Join-Path $Target 'DxfKorrastaja'
if (Get-Process -Name 'DxfSorter.App' -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$dest*" }) {
    Remove-Item -LiteralPath $temp -Recurse -Force
    throw "DXF korrastaja on lahti ($dest). Sulge see ja proovi uuesti."
}
if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Recurse -Force }
Copy-Item -LiteralPath $temp -Destination $dest -Recurse   # Move-Item ei tööta teisele kettale
Remove-Item -LiteralPath $temp -Recurse -Force
Write-Host "DXF korrastaja: $dest\DxfSorter.App.exe"
