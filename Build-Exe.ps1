[CmdletBinding()]
param(
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$createdOutput = $null
$publishedExe = $null
$transcribing = $false
$buildLog = $null

try {
    $logFolders = @(
        (Join-Path $projectRoot 'Logi'),
        (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'DxfSorter/Logi')
    )
    foreach ($logFolder in $logFolders) {
        try {
            $null = New-Item -ItemType Directory -Path $logFolder -Force
            $logName = 'build-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + "-$PID-" + [Guid]::NewGuid().ToString('N').Substring(0, 8) + '.log'
            $buildLog = Join-Path $logFolder $logName
            Start-Transcript -Path $buildLog -NoClobber | Out-Null
            $transcribing = $true
            break
        } catch {
            $buildLog = $null
        }
    }
    if ($transcribing) {
        Write-Host "Build log: $buildLog"
        Write-Host "Source folder: $projectRoot"
    } else {
        Write-Warning 'Could not start the build log. Build output is still available in this console.'
    }
    $dotnet = Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue
    if ($null -eq $dotnet) {
        throw 'Install the .NET 8 SDK (or Visual Studio 2022 with .NET desktop development), then run Build-Exe.cmd again.'
    }
    $installedSdks = & $dotnet.Source --list-sdks
    if ($LASTEXITCODE -ne 0) { throw 'Could not read the installed .NET SDKs.' }
    if (-not ($installedSdks | Where-Object { $_ -match '^([0-9]+)\.' -and [int]$Matches[1] -ge 8 })) {
        throw 'A .NET SDK version 8 or newer is required. The .NET Runtime alone cannot build an EXE.'
    }

    $projectFile = Join-Path $projectRoot 'DxfSorter.App/DxfSorter.App.vbproj'
    [xml]$project = Get-Content -LiteralPath $projectFile -Raw
    $version = [string]$project.Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+(?:[-.][A-Za-z0-9.-]+)?$') {
        throw 'The application project does not contain a usable version number.'
    }

    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
    if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
        $OutputDirectory = Join-Path $projectRoot ("artifacts/Windows-$version")
        if (Test-Path -LiteralPath $OutputDirectory) {
            $OutputDirectory += "-$stamp"
        }
    } elseif (-not [IO.Path]::IsPathRooted($OutputDirectory)) {
        $OutputDirectory = Join-Path $projectRoot $OutputDirectory
    }
    $OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
    if (Test-Path -LiteralPath $OutputDirectory) {
        throw "The output path already exists. Choose a new folder: $OutputDirectory"
    }

    # Reserve a new destination. Existing folders and files are never removed.
    $null = New-Item -ItemType Directory -Path $OutputDirectory
    $createdOutput = $OutputDirectory
    Write-Host "Building Windows x64 EXE in $OutputDirectory"
    & $dotnet.Source publish $projectFile -c Release -r win-x64 --self-contained true '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' -o $OutputDirectory
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }
    if (-not (Test-Path -LiteralPath (Join-Path $OutputDirectory 'Lehemeister.exe'))) {
        throw 'Publishing did not produce Lehemeister.exe.'
    }
    $publishedExe = Join-Path $OutputDirectory 'Lehemeister.exe'
    Write-Host ''
    Write-Host "EXE: $publishedExe" -ForegroundColor Green

    # 1.13.37: Kalkulaator (Calculaator) on Lehemeistri repo osa (kaust Calculaator, tuuakse Liida-Calculaator.cmd abil).
    # Ehitatakse samas kaigus kausta Calculaator Lehemeister.exe korvale ja pakitakse eraldi ZIP-iks NAS-i jaoks.
    $calcProject = Join-Path $projectRoot 'Calculaator/src/Calculaator.App/Calculaator.csproj'
    $calcZip = $null
    if (Test-Path -LiteralPath $calcProject) {
        [xml]$calcXml = Get-Content -LiteralPath $calcProject -Raw
        $calcVersion = [string]($calcXml.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
        if ($calcVersion -notmatch '^\d+(\.\d+){1,3}$') { throw 'Calculaator.csproj does not contain a usable version number.' }
        $calcOutput = Join-Path $OutputDirectory 'Calculaator'
        Write-Host ''
        Write-Host "Building Calculaator $calcVersion in $calcOutput"
        & $dotnet.Source publish $calcProject -c Release -r win-x64 --self-contained true '-p:PublishSingleFile=false' -o $calcOutput
        if ($LASTEXITCODE -ne 0) { throw "Calculaator publish failed with exit code $LASTEXITCODE." }
        $calcServer = Join-Path $projectRoot 'Calculaator/src/Calculaator.Server/Calculaator.Server.csproj'
        if (Test-Path -LiteralPath $calcServer) {
            & $dotnet.Source publish $calcServer -c Release -r win-x64 --self-contained true -o (Join-Path $calcOutput 'ServerTools/App')
            if ($LASTEXITCODE -ne 0) { throw "Calculaator.Server publish failed with exit code $LASTEXITCODE." }
        }
        if (-not (Test-Path -LiteralPath (Join-Path $calcOutput 'Calculaator.exe'))) { throw 'Publishing did not produce Calculaator.exe.' }
        $calcZip = Join-Path (Split-Path -Parent $OutputDirectory) ("Calculaator-$calcVersion.zip")
        if (Test-Path -LiteralPath $calcZip) { $calcZip = Join-Path (Split-Path -Parent $OutputDirectory) ("Calculaator-$calcVersion-$stamp.zip") }
        Write-Host "Pakendan kalkulaatori ZIP-i NAS-i jaoks: $calcZip"
        Compress-Archive -Path (Join-Path $calcOutput '*') -DestinationPath $calcZip -CompressionLevel Optimal
    } else {
        Write-Host 'Kalkulaatori kausta (Calculaator) ei ole: kalkulaatorit ei ehitata. Kaivita Liida-Calculaator.cmd.' -ForegroundColor Yellow
    }
    Write-Host 'EXE on loodud. Koostan programmi paketi...'

    Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md') -Destination (Join-Path $OutputDirectory 'Kasutusjuhend.md')
    Copy-Item -LiteralPath (Join-Path $projectRoot 'ThirdParty') -Destination (Join-Path $OutputDirectory 'ThirdParty') -Recurse
    Copy-Item -LiteralPath (Join-Path $projectRoot 'docs') -Destination (Join-Path $OutputDirectory 'docs') -Recurse

    $logOutput = Join-Path $OutputDirectory 'Logi'
    $null = New-Item -ItemType Directory -Path $logOutput
    Copy-Item -LiteralPath (Join-Path $projectRoot 'docs/logging.md') -Destination (Join-Path $logOutput 'LoeMind.txt')

    $zipName = "Lehemeister-Windows-$version"
    $zipPath = Join-Path (Split-Path -Parent $OutputDirectory) ($zipName + '.zip')
    if (Test-Path -LiteralPath $zipPath) {
        $zipPath = Join-Path (Split-Path -Parent $OutputDirectory) ($zipName + "-$stamp.zip")
    }
    if (Test-Path -LiteralPath $zipPath) { throw "The ZIP path already exists: $zipPath" }
    $packageItems = @(Get-ChildItem -LiteralPath $OutputDirectory -Force | ForEach-Object { $_.FullName })
    Write-Host "Pakendan ZIP-i: $zipPath"
    Compress-Archive -LiteralPath $packageItems -DestinationPath $zipPath -CompressionLevel Optimal
    Write-Host ''
    Write-Host "EXE: $(Join-Path $OutputDirectory 'Lehemeister.exe')"
    Write-Host "ZIP: $zipPath"
    if ($null -ne $calcZip) {
        Write-Host "Kalkulaator: $calcZip"
        Write-Host 'NAS-i: Haldus -> Arvutid -> lohista korraga Lehemeister.exe ja selle Calculaator-*.zip.'
    }
} catch {
    Write-Host "Build failed: $($_.Exception.Message)" -ForegroundColor Red
    if ($null -ne $publishedExe -and (Test-Path -LiteralPath $publishedExe)) {
        Write-Host "EXE fail on olemas: $publishedExe" -ForegroundColor Yellow
        Write-Host 'Paketi koostamine ei saanud valmis. Vaata logi, milline kontroll voi pakkimise samm ebaonnestus.'
    }
    if ($null -ne $createdOutput) {
        Write-Host "Partial output was preserved for diagnosis: $createdOutput"
    }
    exit 1
} finally {
    if ($transcribing) {
        try { Stop-Transcript | Out-Null } catch { Write-Warning 'Could not finish the build transcript.' }
    }
}
