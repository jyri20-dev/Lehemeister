# Sorteerija: kopeerib Jüri DxfSorter.Core failid kohalikust DXF korrastaja kloonist antud commit'ilt (git show, võrku ei kasutata) kausta
# third-party\dxfsorter\DxfSorter.Core. Failid jäävad baitideni muutmata. Pärast käivitamist uuenda käsitsi: SORTER_SOURCE.md (commit + räsid),
# src\Calculaator.App\Services\Sorter\SorterSource.cs (Commit), ehita 0 hoiatusega, käivita Test-SorterSource.ps1 ja Ui.Smoke, MUUDATUSTE_LOGI.
# Kasutus: powershell -ExecutionPolicy Bypass -File tools\sorter\Update-SorterSource.ps1 -Repo "C:\...\DXF_korrastaja" -Commit <sha>
param(
    [Parameter(Mandatory = $true)][string]$Repo,
    [Parameter(Mandatory = $true)][string]$Commit
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$target = Join-Path $root 'third-party\dxfsorter\DxfSorter.Core'
$names = & git -C $Repo ls-tree --name-only $Commit 'DxfSorter.Core/'
if ($LASTEXITCODE -ne 0) { throw "git ls-tree ebaõnnestus: $Commit" }
Get-ChildItem -LiteralPath $target -Filter '*.vb' -File | Remove-Item
foreach ($name in $names) {
    if ($name -notmatch '\.(vb|vbproj)$') { continue }
    $out = Join-Path $target (Split-Path -Leaf $name)
    # git show läbi cmd /c, et baidid ei läbiks PowerShelli tekstitorustikku (kodeering, reavahetused).
    cmd /c "git -C `"$Repo`" show `"${Commit}:$name`" > `"$out`""
    if ($LASTEXITCODE -ne 0) { throw "git show ebaõnnestus: $name" }
}
Write-Output "Kopeeritud: $((Get-ChildItem -LiteralPath $target -Filter '*.vb' -File).Count) .vb faili commit'ilt $Commit"
