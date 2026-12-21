param([string]$InstallDir = 'C:\ProgramData\FinestSteelCalculator\Server', [string]$SetupFile)
$ErrorActionPreference = 'Stop'
try {
    if (-not $SetupFile) { throw 'Paigalda server programmi Seaded > Server ja failid kaudu. Seal saad määrata kasutaja ja parooli.' }
    $setup = Get-Content -LiteralPath $SetupFile -Raw | ConvertFrom-Json
    if ($setup.Port -lt 1 -or $setup.Port -gt 65535 -or $setup.Iterations -lt 100000 -or -not $setup.Username) { throw 'Vigased paigaldusandmed.' }
    $prebuilt = Join-Path $PSScriptRoot 'App'
    $project = Join-Path $PSScriptRoot '..\src\Calculaator.Server\Calculaator.Server.csproj'
    if (-not (Test-Path (Join-Path $prebuilt 'Calculaator.Server.exe')) -and -not (Test-Path $project)) { throw 'Serveri programm puudub. Ehita kogu pakett EHITA_WINDOWS.cmd abil.' }
    $tlsFile = Join-Path $InstallDir 'server.tls.json'
    $tls = $null
    if (Test-Path $tlsFile) { $tls = Get-Content $tlsFile -Raw | ConvertFrom-Json }
    if ($tls -and $tls.Host -ne $setup.Host) { throw 'Serveri nimi muutus. Uue sertifikaadi seadistamiseks pöördu administraatori poole; vana serveri sertifikaati ei asendata automaatselt.' }
    New-Item -ItemType Directory -Force $InstallDir | Out-Null
    # Private server files are only accessible to SYSTEM and local administrators.
    & icacls.exe $InstallDir /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Serveri kausta juurdepääsuõigusi ei saanud määrata.' }
    $existing = Get-ScheduledTask -TaskName 'FinestSteelCalculatorServer' -ErrorAction SilentlyContinue
    if ($existing -and $existing.State -eq 'Running') {
        Stop-ScheduledTask -TaskName 'FinestSteelCalculatorServer'
        $deadline = (Get-Date).AddSeconds(15)
        do {
            Start-Sleep -Milliseconds 250
            $state = (Get-ScheduledTask -TaskName 'FinestSteelCalculatorServer').State
        } while ($state -eq 'Running' -and (Get-Date) -lt $deadline)
        if ($state -eq 'Running') { throw 'Vana server ei peatunud; uuendamine katkestati.' }
    }
    if (Test-Path (Join-Path $prebuilt 'Calculaator.Server.exe')) {
        Copy-Item (Join-Path $prebuilt '*') $InstallDir -Recurse -Force
    } else {
        dotnet publish $project -c Release -r win-x64 --self-contained true -o $InstallDir
        if ($LASTEXITCODE -ne 0) { throw 'Serveri ehitamine ebaõnnestus.' }
    }
    $data = Join-Path $InstallDir 'Data'
    $store = Join-Path $data 'ConfigStore'
    New-Item -ItemType Directory -Force $store | Out-Null
    # Existing SQLite documents always win. Initial files seed only missing documents.
    $names = @('machines.json','materials.json','technologies.json','cut_time_calibration.json','human_factor.json','bysoft_par.json','trutops_rules.json','ltt_lst.json','clients.json')
    foreach ($name in $names) {
        $source = Join-Path $setup.ConfigDir $name
        $target = Join-Path $store $name
        if ((Test-Path -LiteralPath $source) -and -not (Test-Path -LiteralPath $target)) { Copy-Item -LiteralPath $source -Destination $target }
    }
    $settingsPath = Join-Path $setup.ConfigDir 'settings.json'
    $commonSettings = Join-Path $store 'cut_time_settings.json'
    if (Test-Path $settingsPath) { Copy-Item -LiteralPath $settingsPath -Destination (Join-Path $store 'settings.json') -Force }
    if ((Test-Path $settingsPath) -and -not (Test-Path $commonSettings)) {
        $settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
        $keys = @('cut_time_source','cut_time_source_by_machine','low_accuracy_mdape_pct','total_time_in_price','rapid_speed_mm_min','ltt_kk_factor','ltt_mk_factor','operator_hourly_rate','activity_factor_scales_time','human_factor_in_monitor','human_factor_in_pdf')
        $common = @{}
        foreach ($property in $settings.PSObject.Properties) { if ($keys -contains $property.Name) { $common[$property.Name] = $property.Value } }
        $common | ConvertTo-Json -Depth 50 | Set-Content -LiteralPath $commonSettings -Encoding UTF8
    }
    $cutting = Join-Path $setup.ConfigDir 'cutting_parameters.json'
    if ((Test-Path -LiteralPath $cutting) -and -not (Test-Path (Join-Path $data 'cutting_parameters.json'))) { Copy-Item -LiteralPath $cutting -Destination (Join-Path $data 'cutting_parameters.json') }
    $account = @{ Username=$setup.Username; Salt=$setup.Salt; Hash=$setup.Hash; Iterations=$setup.Iterations }
    $account | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $data 'server.auth.json') -Encoding UTF8
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    foreach ($name in @('server.key','server.admin.key')) {
        $file = Join-Path $InstallDir $name
        if (-not (Test-Path $file)) {
            $random = New-Object byte[] 48; $rng.GetBytes($random)
            [IO.File]::WriteAllText($file, [Convert]::ToBase64String($random))
        }
    }
    if (-not $tls) {
        $certNames = @($setup.Host, $env:COMPUTERNAME, 'localhost') | Select-Object -Unique
        $cert = New-SelfSignedCertificate -DnsName $certNames -CertStoreLocation 'Cert:\LocalMachine\My' -NotAfter (Get-Date).AddYears(3) -KeyExportPolicy Exportable
        $random = New-Object byte[] 48; $rng.GetBytes($random); $pfxPassword = [Convert]::ToBase64String($random)
        Export-PfxCertificate -Cert $cert -FilePath (Join-Path $InstallDir 'server.pfx') -Password (ConvertTo-SecureString $pfxPassword -AsPlainText -Force) | Out-Null
        Export-Certificate -Cert $cert -FilePath (Join-Path $InstallDir 'server.cer') | Out-Null
        Add-Type -AssemblyName System.Security
        $protected = [Security.Cryptography.ProtectedData]::Protect([Text.Encoding]::UTF8.GetBytes($pfxPassword), $null, [Security.Cryptography.DataProtectionScope]::LocalMachine)
        $sha = [Security.Cryptography.SHA256]::Create()
        $fingerprint = ([BitConverter]::ToString($sha.ComputeHash($cert.RawData))).Replace('-','')
        $sha.Dispose()
        $tls = @{ Host=$setup.Host; Port=$setup.Port; ProtectedPassword=[Convert]::ToBase64String($protected); Fingerprint=$fingerprint }
    }
    # Trust only the certificate created by this installer on the host. Export the public .cer for workstations.
    Import-Certificate -FilePath (Join-Path $InstallDir 'server.cer') -CertStoreLocation 'Cert:\LocalMachine\Root' | Out-Null
    $tls.Port = $setup.Port
    $tls | ConvertTo-Json | Set-Content -LiteralPath $tlsFile -Encoding UTF8
    $rng.Dispose()
    Copy-Item (Join-Path $PSScriptRoot 'Start-Server.ps1') (Join-Path $InstallDir 'Start-Server.ps1') -Force
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument ('-NoProfile -ExecutionPolicy Bypass -File "{0}" -InstallDir "{1}"' -f (Join-Path $InstallDir 'Start-Server.ps1'), $InstallDir)
    $trigger = New-ScheduledTaskTrigger -AtStartup
    $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    Register-ScheduledTask -TaskName 'FinestSteelCalculatorServer' -Action $action -Trigger $trigger -Principal $principal -Force | Out-Null
    Get-NetFirewallRule -Name 'CalculaatorServer' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    New-NetFirewallRule -Name 'CalculaatorServer' -DisplayName 'Calculaator shared database' -Direction Inbound -Action Allow -Protocol TCP -LocalPort $setup.Port -Profile Domain,Private -RemoteAddress LocalSubnet | Out-Null
    Start-ScheduledTask -TaskName 'FinestSteelCalculatorServer'
    @{ Fingerprint=$tls.Fingerprint; Port=$setup.Port; PublicCertificate=[Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $InstallDir 'server.cer'))) } | ConvertTo-Json | Set-Content -LiteralPath ($SetupFile + '.result.json') -Encoding UTF8
    Write-Host "Server paigaldatud: https://$($setup.Host):$($setup.Port). Uhenduse kontroll on programmi seadetes."
    exit 0
} catch {
    Write-Host "Paigaldus ebaonnestus: $_" -ForegroundColor Red
    Read-Host 'Vajuta Enter, et aken sulgeda'
    exit 1
}
