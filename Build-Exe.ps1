[CmdletBinding()]
param(
    [string]$OutputDirectory,
    [switch]$SkipStepEngine
)

$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$createdOutput = $null

try {
    if (-not $SkipStepEngine -and $env:OS -ne 'Windows_NT') {
        throw 'The complete STEP package must be built on Windows. Use -SkipStepEngine for a DXF-only cross-publish.'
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
    if (-not (Test-Path -LiteralPath (Join-Path $OutputDirectory 'DxfSorter.App.exe'))) {
        throw 'Publishing did not produce DxfSorter.App.exe.'
    }

    Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md') -Destination (Join-Path $OutputDirectory 'Kasutusjuhend.md')
    Copy-Item -LiteralPath (Join-Path $projectRoot 'ThirdParty') -Destination (Join-Path $OutputDirectory 'ThirdParty') -Recurse
    Copy-Item -LiteralPath (Join-Path $projectRoot 'docs') -Destination (Join-Path $OutputDirectory 'docs') -Recurse

    $logOutput = Join-Path $OutputDirectory 'Logi'
    $null = New-Item -ItemType Directory -Path $logOutput
    Copy-Item -LiteralPath (Join-Path $projectRoot 'docs/logging.md') -Destination (Join-Path $logOutput 'LoeMind.txt')
    $cadOutput = Join-Path $OutputDirectory 'CadTools'
    $null = New-Item -ItemType Directory -Path $cadOutput
    Get-ChildItem -LiteralPath (Join-Path $projectRoot 'CadTools') -File | Copy-Item -Destination $cadOutput
    if (-not $SkipStepEngine) {
        $stepOutput = Join-Path $OutputDirectory 'StepTools'
        $null = New-Item -ItemType Directory -Path $stepOutput
        foreach ($name in @('step_splitter.py', 'requirements.txt')) {
            Copy-Item -LiteralPath (Join-Path $projectRoot "StepTools/$name") -Destination (Join-Path $stepOutput $name)
        }
        $stepReadme = Join-Path $projectRoot 'StepTools/README.md'
        if (Test-Path -LiteralPath $stepReadme) {
            Copy-Item -LiteralPath $stepReadme -Destination (Join-Path $stepOutput 'README.md')
        }
        $initializer = Join-Path $projectRoot 'StepTools/Initialize-StepEngine.ps1'
        Copy-Item -LiteralPath $initializer -Destination (Join-Path $stepOutput 'Initialize-StepEngine.ps1')
        & $initializer -RuntimeDirectory (Join-Path $stepOutput 'runtime')
    }

    $zipName = "DxfSorter-Windows-$version"
    if ($SkipStepEngine) { $zipName += '-DXF-only' }
    $zipPath = Join-Path (Split-Path -Parent $OutputDirectory) ($zipName + '.zip')
    if (Test-Path -LiteralPath $zipPath) {
        $zipPath = Join-Path (Split-Path -Parent $OutputDirectory) ($zipName + "-$stamp.zip")
    }
    if (Test-Path -LiteralPath $zipPath) { throw "The ZIP path already exists: $zipPath" }
    $packageItems = @(Get-ChildItem -LiteralPath $OutputDirectory -Force | ForEach-Object { $_.FullName })
    Compress-Archive -LiteralPath $packageItems -DestinationPath $zipPath -CompressionLevel Optimal
    Write-Host ''
    Write-Host "EXE: $(Join-Path $OutputDirectory 'DxfSorter.App.exe')"
    Write-Host "ZIP: $zipPath"
    if ($SkipStepEngine) { Write-Host 'This package supports DXF; the STEP engine was omitted.' }
} catch {
    Write-Host "Build failed: $($_.Exception.Message)" -ForegroundColor Red
    if ($null -ne $createdOutput) {
        Write-Host "Partial output was preserved for diagnosis: $createdOutput"
    }
    exit 1
}
