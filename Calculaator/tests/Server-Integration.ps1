param([string]$ServerDll = (Join-Path $PSScriptRoot '..\src\Calculaator.Server\bin\Release\net8.0\Calculaator.Server.dll'))
$ErrorActionPreference = 'Stop'
$server = (Resolve-Path $ServerDll).Path
$temp = Join-Path ([IO.Path]::GetTempPath()) ('CalculaatorServerTest-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$listener.Start(); $port = $listener.LocalEndpoint.Port; $listener.Stop()
$base = "http://127.0.0.1:$port"
$old = @{}
foreach ($name in @('FS_SERVER_DATA','FS_PROJECTS_DIR','FS_TRUSTED_PROXIES','FS_SERVER_KEY','FS_SERVER_ADMIN_KEY','ASPNETCORE_URLS','Kestrel__Certificates__Default__Path','Kestrel__Certificates__Default__Password')) {
    $old[$name] = [Environment]::GetEnvironmentVariable($name,'Process')
    [Environment]::SetEnvironmentVariable($name,$null,'Process')
}
$env:FS_SERVER_DATA = $temp
$env:FS_SERVER_KEY = [Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')
$env:FS_SERVER_ADMIN_KEY = [Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')
$env:ASPNETCORE_URLS = $base
$user = 'integration'; $password = [Guid]::NewGuid().ToString('N')
$salt = New-Object byte[] 24; $rng=[Security.Cryptography.RandomNumberGenerator]::Create(); $rng.GetBytes($salt); $rng.Dispose()
$derive = [Security.Cryptography.Rfc2898DeriveBytes]::new($password,$salt,100000,[Security.Cryptography.HashAlgorithmName]::SHA256)
$hash = $derive.GetBytes(32); $derive.Dispose()
@{ Username=$user; Salt=[Convert]::ToBase64String($salt); Hash=[Convert]::ToBase64String($hash); Iterations=100000 } | ConvertTo-Json | Set-Content (Join-Path $temp 'server.auth.json') -Encoding UTF8
$headers = @{ Authorization='Basic ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($user + ':' + $password)) }
$process = $null
function Start-TestServer {
    $script:process = Start-Process dotnet -ArgumentList @('"' + $server + '"') -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $temp 'stdout.log') -RedirectStandardError (Join-Path $temp 'stderr.log')
    $ready=$false
    for ($i=0;$i -lt 100;$i++) {
        if ($script:process.HasExited) {
            $serverError = Get-Content -LiteralPath (Join-Path $temp 'stderr.log') -Raw -ErrorAction SilentlyContinue
            throw "Server exited before becoming ready: $serverError"
        }
        try { $null = Invoke-WebRequest ($base + '/health') -UseBasicParsing -TimeoutSec 1; $ready=$true; break } catch { Start-Sleep -Milliseconds 100 }
    }
    if (-not $ready) { throw 'Server did not become ready.' }
}
function Request([string]$method,[string]$path,$body=$null,$auth=$headers) {
    $requestArguments = @{ Uri=$base+$path; Method=$method; Headers=$auth; UseBasicParsing=$true; TimeoutSec=10 }
    if ($null -ne $body) { $requestArguments.ContentType='application/json'; $requestArguments.Body=($body | ConvertTo-Json -Depth 50 -Compress) }
    try { $response=Invoke-WebRequest @requestArguments; return @{ Status=[int]$response.StatusCode; Body=$response.Content } }
    catch { if ($_.Exception.Response) { return @{ Status=[int]$_.Exception.Response.StatusCode; Body='' } }; throw }
}
function Check($result,[int]$status,[string]$message) {
    if ($result.Status -ne $status) { throw "$message expected $status, got $($result.Status)" }
    Write-Host "PASS: $message"
}
try {
    Start-TestServer
    $index=Invoke-WebRequest ($base+'/') -UseBasicParsing
    if ($index.Content -notmatch 'loginForm' -or -not $index.Headers['Content-Security-Policy']) { throw 'Browser entry point or CSP missing' }
    Write-Host 'PASS: Browser entry point and CSP'
    Check (Request GET '/api/v1/clients' $null @{}) 401 'Unauthenticated read rejected'
    $wrong=@{ Authorization='Basic '+[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($user+':wrong-password')) }
    Check (Request GET '/api/v1/clients' $null $wrong) 401 'Wrong password rejected'
    $clients=Request GET '/api/v1/clients'; Check $clients 200 'Password authentication accepted'
    $revision=($clients.Body | ConvertFrom-Json).revision
    $update=@{ Revision=$revision; Clients=@(@{ Id=[Guid]::NewGuid().ToString(); Name='Shared test customer' }) }
    Check (Request PUT '/api/v1/clients' $update) 200 'Customer saved'
    Check (Request PUT '/api/v1/clients' $update) 409 'Stale customer write rejected'
    Check (Request GET '/api/v1/config/settings.json') 404 'Personal settings excluded from shared API'
    Check (Request GET '/api/v1/config/machines.json') 404 'Missing shared document reported'
    $config=@{ Revision=0; Json='[{"id":"test","name":"Test machine"}]' }
    Check (Request PUT '/api/v1/config/machines.json' $config) 200 'Shared machine document saved'
    Check (Request PUT '/api/v1/config/machines.json' $config) 409 'Stale machine write rejected'
    $loaded=Request GET '/api/v1/config/machines.json'; Check $loaded 200 'Shared machine document read'
    $document=$loaded.Body | ConvertFrom-Json
    if ($document.revision -ne 1 -or ($document.json | ConvertFrom-Json)[0].name -ne 'Test machine') { throw 'Incorrect shared document contents' }
    Check (Request PUT '/api/v1/config/materials.json' @{ Revision=0; Json='[]' }) 400 'Wrong document shape rejected'
    Check (Request PUT '/api/v1/cutting-parameters/' @{} @{ 'X-FS-Key'=$env:FS_SERVER_KEY }) 404 'Trailing slash cannot bypass authorization'
    Check (Request PUT '/api/v1/cutting-parameters' @{} @{ 'X-FS-Key'=$env:FS_SERVER_KEY }) 403 'Legacy regular key cannot replace cutting table'
    Check (Request GET '/api/v1/users') 200 'Administrator can list users'
    Check (Request POST '/api/v1/users' @{Username='worker';Role='user';Enabled=$true;Password='worker-password-123';Revision=0}) 200 'Administrator creates user'
    $worker=@{ Authorization='Basic '+[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('worker:worker-password-123')) }
    Check (Request GET '/api/v1/clients' $null $worker) 200 'Regular user reads shared data'
    Check (Request GET '/api/v1/users' $null $worker) 403 'Regular user cannot list users'
    Check (Request PUT '/api/v1/config/machines.json' @{Revision=1;Json='[]'} $worker) 403 'Regular user cannot change settings'
    Check (Request POST '/api/v1/users' @{Username=$user;Role='user';Enabled=$true;Password='';Revision=1}) 400 'Last administrator cannot be demoted'
    # Ühised tööd ja pakkumised (/api/v1/projects, /api/v1/quotes)
    Check (Request POST '/api/v1/users' @{Username='worker2';Role='user';Enabled=$true;Password='worker2-password-123';Revision=0}) 200 'Administrator creates second user'
    $worker2=@{ Authorization='Basic '+[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('worker2:worker2-password-123')) }
    $project=[Guid]::NewGuid().ToString(); $fsp=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('{"test":1}'))
    Check (Request PUT "/api/v1/projects/$project" @{name='Integratsioon';client='Klient';summary='';revision=0;contentBase64=$fsp} $worker) 200 'Shared project created'
    Check (Request PUT "/api/v1/projects/$project" @{name='Integratsioon';client='';summary='';revision=0;contentBase64=$fsp} $worker2) 409 'Stale project write rejected'
    Check (Request POST "/api/v1/projects/$project/lock" @{machine='PC1'} $worker) 200 'Project locked by its editor'
    Check (Request POST "/api/v1/projects/$project/lock" @{machine='PC2'} $worker2) 423 'Lock held by another user reported'
    Check (Request PUT "/api/v1/projects/$project" @{name='Integratsioon';client='';summary='';revision=1;contentBase64=$fsp} $worker2) 423 'Locked project cannot be saved by another user'
    Check (Request POST "/api/v1/projects/$project/unlock" $null $worker2) 403 'Non-holder cannot unlock'
    Check (Request PUT "/api/v1/projects/$project" @{name='Integratsioon';client='';summary='';revision=1;contentBase64=$fsp} $worker) 200 'Lock holder saves'
    Check (Request GET "/api/v1/projects/$project/file" $null $worker2) 200 'Shared project file downloaded'
    if (-not (Test-Path (Join-Path $temp 'projects\Integratsioon__*.fsp.bak'))) { throw 'Previous project version (.bak) missing' }
    Check (Request DELETE "/api/v1/projects/$project" $null $worker) 403 'Regular user cannot delete shared project'
    Check (Request DELETE "/api/v1/projects/$project") 200 'Administrator deletes shared project'
    $number=((Request POST '/api/v1/quotes/next-number' $null $worker).Body | ConvertFrom-Json).quoteNumber
    if ($number -notmatch '^FSC-\d{6}-\d{4}$') { throw "Unexpected quote number $number" }
    $quote=[Guid]::NewGuid().ToString(); $quoteBody=@{quoteNumber=$number;clientName='Klient';machineId='laser';materialKey='m';status='draft';rowsJson='[]';totalEur=1;totalKg=1;totalMin=1;notes='';revision=0}
    Check (Request PUT "/api/v1/quotes/$quote" $quoteBody $worker) 200 'Quote saved on server'
    Check (Request PUT "/api/v1/quotes/$quote" $quoteBody $worker2) 409 'Stale quote write rejected'
    Check (Request DELETE "/api/v1/quotes/$quote" $null $worker) 403 'Regular user cannot delete quote'
    Check (Request POST '/api/v1/users' @{Username='worker';Role='user';Enabled=$false;Password='';Revision=1}) 200 'Administrator disables user'
    Check (Request GET '/api/v1/clients' $null $worker) 401 'Disabled user loses access'
    $webSession=New-Object Microsoft.PowerShell.Commands.WebRequestSession
    $loginHeaders=@{Origin=$base}
    $loginBody=@{username=$user;password=$password}|ConvertTo-Json
    $login=Invoke-WebRequest ($base+'/api/web/login') -Method POST -Headers $loginHeaders -ContentType 'application/json' -Body $loginBody -WebSession $webSession -UseBasicParsing
    $loginData=$login.Content|ConvertFrom-Json
    if($loginData.role -ne 'admin' -or -not $loginData.csrf){throw 'Web login did not issue an administrator session'}
    $web=Invoke-WebRequest ($base+'/api/web/users') -WebSession $webSession -UseBasicParsing
    if([int]$web.StatusCode -ne 200){throw 'Web administrator session failed'}
    try { $null=Invoke-WebRequest ($base+'/api/web/logout') -Method POST -WebSession $webSession -UseBasicParsing; throw 'Missing CSRF accepted' } catch { if(-not $_.Exception.Response -or [int]$_.Exception.Response.StatusCode -ne 403){throw} }
    $null=Invoke-WebRequest ($base+'/api/web/logout') -Method POST -Headers @{Origin=$base;'X-Calculaator-CSRF'=$loginData.csrf} -WebSession $webSession -UseBasicParsing
    Write-Host 'PASS: Browser session, administrator role and CSRF checks'
    Stop-Process -Id $process.Id -Force; $process.WaitForExit(); $process=$null
    Start-TestServer
    $persisted=(Request GET '/api/v1/config/machines.json').Body | ConvertFrom-Json
    if ($persisted.revision -ne 1) { throw 'Shared configuration did not survive restart' }
    $persistedClients=(Request GET '/api/v1/clients').Body | ConvertFrom-Json
    if ($persistedClients.clients[0].name -ne 'Shared test customer') { throw 'Customers did not survive restart' }
    Write-Host 'PASS: SQLite persistence after restart'
    Write-Host 'Server integration checks passed. HTTPS installation and WPF require separate Windows checks.'
} finally {
    if ($process -and -not $process.HasExited) { Stop-Process -Id $process.Id -Force; $process.WaitForExit() }
    foreach ($name in $old.Keys) { [Environment]::SetEnvironmentVariable($name,$old[$name],'Process') }
    $resolvedTestDirectory = [IO.Path]::GetFullPath($temp)
    $resolvedTempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if (-not $resolvedTestDirectory.StartsWith($resolvedTempRoot, [StringComparison]::OrdinalIgnoreCase) -or
        -not [IO.Path]::GetFileName($resolvedTestDirectory).StartsWith('CalculaatorServerTest-', [StringComparison]::Ordinal)) {
        throw 'Refusing to clean up a path outside the integration test temporary directory.'
    }
    Remove-Item -LiteralPath $resolvedTestDirectory -Recurse -Force -ErrorAction SilentlyContinue
}
