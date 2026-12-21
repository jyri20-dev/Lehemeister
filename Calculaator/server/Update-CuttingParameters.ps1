param(
    [Parameter(Mandatory=$true)][string]$File,
    [string]$ServerUrl = 'http://127.0.0.1:5088',
    [string]$KeyFile = 'C:\ProgramData\FinestSteelCalculator\Server\server.admin.key'
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $File)) { throw "Faili ei leitud: $File" }
$key = (Get-Content $KeyFile -Raw).Trim()
$headers = @{ 'X-FS-Key' = $key }
$result = Invoke-RestMethod -Method Put -Uri ($ServerUrl.TrimEnd('/') + '/api/v1/cutting-parameters') -Headers $headers -ContentType 'application/json' -InFile $File
Write-Host "Lõikeparameetrid uuendatud serveris: $($result.bytes) baiti; $($result.updatedAt)"
