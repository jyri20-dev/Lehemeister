[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
try {
    if ($env:OS -ne 'Windows_NT') { throw 'CAD/STEP mootori seadistus vajab Windows x64 keskkonda.' }
    $initializer = Join-Path $PSScriptRoot 'StepTools/Initialize-StepEngine.ps1'
    if (-not (Test-Path -LiteralPath $initializer)) { throw "Paigaldusskript puudub: $initializer. Paki kogu lähtekoodi ZIP lahti." }
    & $initializer -RuntimeDirectory (Join-Path $PSScriptRoot 'StepTools/runtime')
    Write-Host 'CAD/PDF/STEP mootor on valmis. Visual Studios koosta projekt uuesti ja vajuta F5.'
} catch {
    Write-Host "Mootori seadistus ebaonnestus: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
