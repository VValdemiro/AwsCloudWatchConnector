#Requires -Version 5.1
<#
.SYNOPSIS
    Builds, tests and packages AwsCloudWatchConnector for upload to OutSystems ODC.

.DESCRIPTION
    Runs: dotnet clean -> dotnet test -> dotnet publish (linux-x64, Release, framework-dependent)
    Produces: AwsCloudWatchConnector.zip in the workspace root containing only the DLLs
    needed by the ODC External Logic runtime (excludes test and SDK tool assemblies).

.NOTES
    ODC requires a linux-x64, framework-dependent publish for External Logic uploads.
    The ZIP must be uploaded via the ODC Portal -> External Logic section.
#>

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$workspace   = $PSScriptRoot
$mainProject = Join-Path $workspace "src\AwsCloudWatchConnector\AwsCloudWatchConnector.csproj"
$publishDir  = Join-Path $workspace "publish"
$zipPath     = Join-Path $workspace "AwsCloudWatchConnector.zip"

function Write-Step([string]$msg) {
    Write-Host ""
    Write-Host "------------------------------------------" -ForegroundColor Cyan
    Write-Host " $msg" -ForegroundColor Cyan
    Write-Host "------------------------------------------" -ForegroundColor Cyan
}

# -- 1. Clean -----------------------------------------------------------------
Write-Step "1/4  Cleaning solution"
dotnet clean "$workspace" --configuration Release --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet clean failed (exit $LASTEXITCODE)" }

# -- 2. Test ------------------------------------------------------------------
Write-Step "2/4  Running tests"
dotnet test "$workspace" --configuration Release --nologo --logger "console;verbosity=minimal"
if ($LASTEXITCODE -ne 0) { throw "dotnet test failed (exit $LASTEXITCODE) -- package NOT created." }

# -- 3. Publish ---------------------------------------------------------------
Write-Step "3/4  Publishing (linux-x64, framework-dependent)"

if (Test-Path $publishDir) {
    Remove-Item $publishDir -Recurse -Force
}

dotnet publish "$mainProject" `
    --configuration Release `
    --runtime linux-x64 `
    --self-contained false `
    --output "$publishDir" `
    --nologo

if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)" }

# -- 4. Package ---------------------------------------------------------------
Write-Step "4/4  Creating ZIP package"

# Collect only the DLLs that belong to the connector and its direct dependencies.
# Excludes: *.pdb, test assemblies, and native runtime stubs not needed at ODC runtime.
$excludePatterns = @(
    "*.pdb",
    "createdump.exe",
    "*.dbg",
    "Microsoft.TestPlatform.*",
    "xunit.*",
    "Moq.*",
    "Castle.*"
)

$filesToZip = Get-ChildItem -Path $publishDir -File | Where-Object {
    $name = $_.Name
    $keep = $true
    foreach ($pattern in $excludePatterns) {
        if ($name -like $pattern) { $keep = $false; break }
    }
    $keep
}

if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}

Compress-Archive -Path $filesToZip.FullName -DestinationPath $zipPath

$sizeKB = [math]::Round((Get-Item $zipPath).Length / 1KB, 1)
Write-Host ""
Write-Host "[OK] Package created: $zipPath  ($sizeKB KB)" -ForegroundColor Green
Write-Host ""
Write-Host "Next steps:" -ForegroundColor Yellow
Write-Host "  1. Open the ODC Portal"
Write-Host "  2. Go to External Logic -> Upload"
Write-Host "  3. Select AwsCloudWatchConnector.zip"
Write-Host "  4. Configure ODC Settings (AccessKeyId, SecretAccessKey, Region) in each consuming app"
