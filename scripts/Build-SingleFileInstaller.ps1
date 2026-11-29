<#
.SYNOPSIS
    Packages SetupWizard, DevExpress dependencies, Prerequisites, and Payloads into ONE standalone
    self-extracting Windows installer (.exe) with zero third-party tools.

.EXAMPLE
    .\scripts\Build-SingleFileInstaller.ps1
    Builds Release binaries and creates dist\EnterpriseWebSuite_Setup_v1.0.0.exe

.EXAMPLE
    .\scripts\Build-SingleFileInstaller.ps1 -SkipBuild
    Repacks updated Payloads\ or installer.config.json without recompiling C# projects.
#>
[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$SourceDir = "",
    [string]$OutputDir = "dist",
    [switch]$SkipBuild,
    [switch]$KeepAllCultures
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot

try {
    if (-not $SkipBuild) {
        Write-Host "[1/5] Building SetupWizard and SetupBootstrapper ($Configuration)..." -ForegroundColor Cyan
        dotnet build "src\SetupWizard\SetupWizard.csproj" -c $Configuration
        if ($LASTEXITCODE -ne 0) { throw "SetupWizard build failed." }

        dotnet build "src\SetupBootstrapper\SetupBootstrapper.csproj" -c $Configuration
        if ($LASTEXITCODE -ne 0) { throw "SetupBootstrapper build failed." }
    } else {
        Write-Host "[1/5] Skipping C# build (-SkipBuild specified)." -ForegroundColor Yellow
    }

    if ([string]::IsNullOrWhiteSpace($SourceDir)) {
        $SourceDir = Join-Path $repoRoot "src\SetupWizard\bin\$Configuration\net48"
    }
    $stubExe = Join-Path $repoRoot "src\SetupBootstrapper\bin\$Configuration\net48\SetupBootstrapper.exe"

    if (-not (Test-Path $SourceDir)) { throw "Source release folder not found: $SourceDir" }
    if (-not (Test-Path $stubExe))   { throw "SetupBootstrapper.exe not found: $stubExe. Run without -SkipBuild first." }

    # Read ProductName and ProductVersion from installer.config.json
    $configPath = Join-Path $SourceDir "installer.config.json"
    $productName = "SetupWizard"
    $productVersion = "1.0.0"
    if (Test-Path $configPath) {
        $cfg = Get-Content $configPath -Raw | ConvertFrom-Json
        if ($cfg.ProductName)    { $productName = ($cfg.ProductName -replace '[^a-zA-Z0-9_-]', '') }
        if ($cfg.ProductVersion) { $productVersion = ($cfg.ProductVersion -replace '[^a-zA-Z0-9._-]', '') }
    }

    $stagingDir = Join-Path $env:TEMP ("SetupWizard_Stage_" + [guid]::NewGuid().ToString("N").Substring(0, 8))
    $tempZip    = Join-Path $env:TEMP ("SetupWizard_Payload_" + [guid]::NewGuid().ToString("N").Substring(0, 8) + ".zip")

    Write-Host "[2/5] Staging clean release files into $stagingDir..." -ForegroundColor Cyan
    New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null

    # Copy everything except SetupLogs, *.pdb, *.xml debug/doc noise, and optionally non-English satellite culture folders
    $excludedRootDirs = @("SetupLogs")
    if (-not $KeepAllCultures) {
        $excludedRootDirs += @("de", "es", "fr", "it", "ja", "ko", "pt", "ru", "zh-Hans", "zh-Hant")
    }

    Get-ChildItem -Path $SourceDir | ForEach-Object {
        if ($_.PSIsContainer) {
            if ($excludedRootDirs -notcontains $_.Name) {
                Copy-Item -Path $_.FullName -Destination (Join-Path $stagingDir $_.Name) -Recurse -Force
            }
        } else {
            if ($_.Extension -notin @(".pdb", ".xml")) {
                Copy-Item -Path $_.FullName -Destination (Join-Path $stagingDir $_.Name) -Force
            }
        }
    }

    $stagedMb = [math]::Round(((Get-ChildItem $stagingDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB), 2)
    Write-Host "      Staged uncompressed size: $stagedMb MB" -ForegroundColor Gray

    Write-Host "[3/5] Compressing release payload (Optimal ZIP)..." -ForegroundColor Cyan
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($stagingDir, $tempZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

    $zipMb = [math]::Round(((Get-Item $tempZip).Length / 1MB), 2)
    Write-Host "      Compressed archive size: $zipMb MB" -ForegroundColor Gray

    $outDirFull = if ([System.IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $repoRoot $OutputDir }
    New-Item -ItemType Directory -Path $outDirFull -Force | Out-Null
    $outputExe = Join-Path $outDirFull "${productName}_Setup_v${productVersion}.exe"

    Write-Host "[4/5] Building single-file SFX executable: $outputExe..." -ForegroundColor Cyan
    $outStream = [System.IO.File]::Create($outputExe)
    try {
        $stubStream = [System.IO.File]::OpenRead($stubExe)
        try { $stubStream.CopyTo($outStream) } finally { $stubStream.Dispose() }

        [long]$zipOffset = $outStream.Position

        $zipStream = [System.IO.File]::OpenRead($tempZip)
        try { $zipStream.CopyTo($outStream) } finally { $zipStream.Dispose() }

        $offsetBytes = [System.BitConverter]::GetBytes($zipOffset)
        $magicBytes  = [System.Text.Encoding]::ASCII.GetBytes("ATRSFX01")
        $outStream.Write($offsetBytes, 0, $offsetBytes.Length)
        $outStream.Write($magicBytes, 0, $magicBytes.Length)
    } finally {
        $outStream.Dispose()
    }

    Write-Host "[5/5] Verifying output & computing SHA-256 checksum..." -ForegroundColor Cyan
    $finalInfo = Get-Item $outputExe
    $finalMb   = [math]::Round(($finalInfo.Length / 1MB), 2)
    $hash      = (Get-FileHash -Path $outputExe -Algorithm SHA256).Hash

    Write-Host ""
    Write-Host "========================================================================" -ForegroundColor Green
    Write-Host " Single-File Installer Created Successfully!" -ForegroundColor Green
    Write-Host " File    : $($finalInfo.FullName)" -ForegroundColor White
    Write-Host " Size    : $finalMb MB (from $stagedMb MB staged)" -ForegroundColor White
    Write-Host " SHA-256 : $hash" -ForegroundColor White
    Write-Host "========================================================================" -ForegroundColor Green

    # Clean up temp staging artifacts
    Remove-Item $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item $tempZip -Force -ErrorAction SilentlyContinue
}
finally {
    Pop-Location
}
