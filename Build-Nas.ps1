[CmdletBinding()]
param(
    # Kaust, kuhu .spk tehakse (vaikimisi artifacts\NAS-<versioon>).
    [string]$OutputDirectory,
    # Soovi korral kopeeritakse valmis .spk ka siia (nt NAS-i jagatud kaust \\NAS\docker voi \\NAS\home).
    [string]$CopyTo
)

$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$transcribing = $false

try {
    $logFolder = Join-Path $projectRoot 'Logi'
    try {
        $null = New-Item -ItemType Directory -Path $logFolder -Force
        $buildLog = Join-Path $logFolder ('build-nas-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + "-$PID.log")
        Start-Transcript -Path $buildLog -NoClobber | Out-Null
        $transcribing = $true
        Write-Host "Build log: $buildLog"
    } catch {
        Write-Warning 'Could not start the build log. Build output is still available in this console.'
    }

    $dotnet = Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue
    if ($null -eq $dotnet) {
        throw 'Install the .NET 8 SDK (or Visual Studio 2022 with ASP.NET and web development), then run Build-Nas.cmd again.'
    }
    $installedSdks = & $dotnet.Source --list-sdks
    if ($LASTEXITCODE -ne 0) { throw 'Could not read the installed .NET SDKs.' }
    if (-not ($installedSdks | Where-Object { $_ -match '^([0-9]+)\.' -and [int]$Matches[1] -ge 8 })) {
        throw 'A .NET SDK version 8 or newer is required.'
    }

    # Versioon tuleb Windowsi programmi projektist, et NAS-i ja EXE versioon klapiksid.
    [xml]$project = Get-Content -LiteralPath (Join-Path $projectRoot 'DxfSorter.App/DxfSorter.App.vbproj') -Raw
    $version = [string]$project.Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "The application project does not contain a usable version number: $version" }

    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
    if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
        $OutputDirectory = Join-Path $projectRoot ("artifacts/NAS-$version")
        if (Test-Path -LiteralPath $OutputDirectory) { $OutputDirectory += "-$stamp" }
    } elseif (-not [IO.Path]::IsPathRooted($OutputDirectory)) {
        $OutputDirectory = Join-Path $projectRoot $OutputDirectory
    }
    $OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
    if (Test-Path -LiteralPath $OutputDirectory) { throw "The output path already exists. Choose a new folder: $OutputDirectory" }
    $null = New-Item -ItemType Directory -Path $OutputDirectory

    $webPublish = Join-Path $OutputDirectory 'veeb'
    Write-Host "Publishing the web version (Blazor WebAssembly) to $webPublish"
    & $dotnet.Source publish (Join-Path $projectRoot 'DxfSorter.Web/DxfSorter.Web.csproj') -c Release -o $webPublish
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }
    $wwwroot = Join-Path $webPublish 'wwwroot'
    if (-not (Test-Path -LiteralPath (Join-Path $wwwroot '_framework/blazor.webassembly.js'))) {
        throw 'Publishing did not produce wwwroot/_framework/blazor.webassembly.js.'
    }

    $spk = Join-Path $OutputDirectory "Lehemeister-$version.spk"
    Write-Host "Creating the Synology package $spk"
    & $dotnet.Source run --project (Join-Path $projectRoot 'DxfSorter.NasPackage/DxfSorter.NasPackage.csproj') -c Release -- `
        --web $wwwroot --out $spk --version $version --icons (Join-Path $projectRoot 'DxfSorter.Web/nas')
    if ($LASTEXITCODE -ne 0) { throw "Creating the .spk failed with exit code $LASTEXITCODE." }
    if (-not (Test-Path -LiteralPath $spk)) { throw 'The .spk file was not created.' }

    if (-not [string]::IsNullOrWhiteSpace($CopyTo)) {
        $target = Join-Path $CopyTo (Split-Path $spk -Leaf)
        if (Test-Path -LiteralPath $target) { throw "The file already exists on the NAS share: $target" }
        Copy-Item -LiteralPath $spk -Destination $target
        Write-Host "Copied to $target"
    }

    Write-Host ''
    Write-Host "SPK: $spk" -ForegroundColor Green
    Write-Host 'Install: DSM > Package Center > Manual Install > choose the .spk (Web Station is installed automatically if missing).'
    Write-Host 'Open: http://<NAS address>/lehemeister/'
    exit 0
} catch {
    Write-Host ''
    Write-Host $_.Exception.Message -ForegroundColor Red
    exit 1
} finally {
    if ($transcribing) { try { Stop-Transcript | Out-Null } catch { } }
}
