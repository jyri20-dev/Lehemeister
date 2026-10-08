[CmdletBinding()]
param(
    [string]$RuntimeDirectory = (Join-Path $PSScriptRoot 'runtime')
)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') {
    throw 'The portable STEP runtime must be initialized on Windows x64.'
}
if (-not [Environment]::Is64BitOperatingSystem) {
    throw 'The STEP engine requires Windows x64.'
}
if (-not [IO.Path]::IsPathRooted($RuntimeDirectory)) {
    $RuntimeDirectory = Join-Path $PSScriptRoot $RuntimeDirectory
}
$RuntimeDirectory = [IO.Path]::GetFullPath($RuntimeDirectory)
if (Test-Path -LiteralPath $RuntimeDirectory) {
    throw "The runtime path already exists. Choose a new folder: $RuntimeDirectory"
}

$pythonVersion = '3.11.9'
$ocpVersion = '7.8.1.1.post1'
$packageUrl = "https://api.nuget.org/v3-flatcontainer/python/$pythonVersion/python.$pythonVersion.nupkg"
$staging = Join-Path ([IO.Path]::GetTempPath()) ('DxfSorter-python-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $staging
try {
    # Use the official Python Software Foundation NuGet runtime. The complete
    # tools directory retains the standard library, pip and Python licenses.
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $download = Join-Path $staging 'python.zip'
    Write-Host "Downloading Python $pythonVersion (official NuGet package)..."
    Invoke-WebRequest -Uri $packageUrl -OutFile $download -UseBasicParsing
    $packageHash = (Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash
    $unpacked = Join-Path $staging 'package'
    Expand-Archive -LiteralPath $download -DestinationPath $unpacked
    $tools = Join-Path $unpacked 'tools'
    if (-not (Test-Path -LiteralPath (Join-Path $tools 'python.exe'))) {
        throw 'The downloaded Python package does not contain tools/python.exe.'
    }
    $null = New-Item -ItemType Directory -Path $RuntimeDirectory
    Get-ChildItem -LiteralPath $tools -Force | Copy-Item -Destination $RuntimeDirectory -Recurse
    foreach ($license in @(Get-ChildItem -LiteralPath $unpacked -File | Where-Object { $_.Name -match '^(LICENSE|COPYING)' })) {
        Copy-Item -LiteralPath $license.FullName -Destination (Join-Path $RuntimeDirectory ('NuGet-' + $license.Name))
    }

    $python = Join-Path $RuntimeDirectory 'python.exe'
    Write-Host "Installing STEP engine cadquery-ocp-novtk $ocpVersion..."
    & $python -I -m pip install --disable-pip-version-check --no-cache-dir '--only-binary=:all:' "cadquery-ocp-novtk==$ocpVersion" -r (Join-Path $PSScriptRoot "../CadTools/requirements.txt")
    if ($LASTEXITCODE -ne 0) { throw "Installing the STEP engine failed with exit code $LASTEXITCODE." }
    # A file avoids Windows PowerShell 5.1 native argument quote conversion.
    $checkFile = Join-Path $staging 'check_step_engine.py'
    'from OCP.STEPCAFControl import STEPCAFControl_Reader, STEPCAFControl_Writer; from OCP.XCAFDoc import XCAFDoc_DocumentTool; print("STEP engine ready")' | Set-Content -LiteralPath $checkFile -Encoding ASCII
    & $python -I $checkFile
    if ($LASTEXITCODE -ne 0) { throw "The STEP engine import check failed with exit code $LASTEXITCODE." }

    [ordered]@{
        python = $pythonVersion
        python_source = $packageUrl
        python_package_sha256 = $packageHash
        step_package = 'cadquery-ocp-novtk'
        step_version = $ocpVersion
        initialized_utc = [DateTime]::UtcNow.ToString('o')
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $RuntimeDirectory 'runtime-source.json') -Encoding UTF8
} finally {
    # This directory was created with a private GUID for this invocation only.
    Remove-Item -LiteralPath $staging -Recurse -Force
}
