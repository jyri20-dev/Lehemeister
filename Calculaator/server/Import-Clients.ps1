param(
    [Parameter(Mandatory=$true)][string]$File,
    [string]$ServerUrl = 'http://127.0.0.1:5088',
    [string]$KeyFile = 'C:\ProgramData\FinestSteelCalculator\Server\server.key'
)
$ErrorActionPreference = 'Stop'
$headers = @{ 'X-FS-Key' = (Get-Content $KeyFile -Raw).Trim() }
$url = $ServerUrl.TrimEnd('/') + '/api/v1/clients'
$old = Invoke-RestMethod -Uri $url -Headers $headers
if (@($old.clients).Count -gt 0) { throw 'Serveris on kliendid juba olemas. Automaatne import ei asenda neid.' }
$clients = @(Get-Content $File -Raw | ConvertFrom-Json)
$payload = @{ revision = [long]$old.revision; clients = @($clients | ForEach-Object { @{ id = $_.Id; name = $_.Name } }) } | ConvertTo-Json -Depth 5
Invoke-RestMethod -Method Put -Uri $url -Headers $headers -ContentType 'application/json' -Body $payload | Out-Null
Write-Host "$($clients.Count) klienti imporditud."
