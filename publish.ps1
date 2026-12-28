<#
.SYNOPSIS
    Publishes Native AOT single-file 64-bit native executables for ISPFEditor.
    Supported 64-bit targets: win-x64, linux-x64, linux-arm64 (aarch64). No 32-bit builds.

.NOTES
    Native AOT (PublishAot=true) inherently compiles to a single standalone native binary
    (PublishSingleFile is mutually exclusive with PublishAot).
    Cross-OS Native AOT requires the target OS native toolchain/linker:
      - win-x64     : Run on Windows with Visual Studio 2026 C++ Build Tools (MSVC linker).
      - linux-x64   : Run on Linux (clang/lld) or via WSL/Docker Linux container.
      - linux-arm64 : Run on Linux ARM64 (native) or Linux x64 with aarch64 cross-toolchain/sysroot.

.EXAMPLE
    .\publish.ps1
    .\publish.ps1 -Targets win-x64
    .\publish.ps1 -Targets linux-x64,linux-arm64 -SkipTests
#>
param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",

    [ValidateSet("win-x64", "linux-x64", "linux-arm64")]
    [string[]]$Targets = @(),

    [string]$OutputRoot = "",
    [switch]$SkipTests,
    [switch]$IncludeSymbols
)

$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$Solution = Join-Path $RepoRoot "ISPFEditor.slnx"
$Project  = Join-Path $RepoRoot "src\ISPFEditor\ISPFEditor.vbproj"

if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $RepoRoot "artifacts"
}

$isWindowsHost = ($env:OS -eq "Windows_NT")
if ($Targets.Count -eq 0) {
    if ($isWindowsHost) {
        $Targets = @("win-x64")
    } else {
        $Targets = @("linux-x64", "linux-arm64")
    }
}

Write-Host "=== ISPFEditor 64-bit Native AOT Single-File Publish ===" -ForegroundColor Cyan
Write-Host "Configuration : $Configuration"
Write-Host "Targets       : $($Targets -join ', ')"
Write-Host "Output        : $OutputRoot"
Write-Host ""

if (-not $SkipTests) {
    Write-Host "Running unit tests..." -ForegroundColor Yellow
    dotnet test $Solution -c $Configuration
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Unit tests failed. Aborting publish."
        exit $LASTEXITCODE
    }
    Write-Host ""
}

foreach ($rid in $Targets) {
    if ($isWindowsHost -and $rid.StartsWith("linux-")) {
        Write-Warning "Native AOT for '$rid' requires a Linux native linker (clang/lld). Run ./publish.sh on Linux or inside WSL/Docker for Linux targets."
    }

    $outDir = Join-Path $OutputRoot $rid
    if (Test-Path $outDir) {
        Remove-Item -Recurse -Force $outDir
    }

    Write-Host "Publishing Native AOT single-file binary for $rid..." -ForegroundColor Green
    $publishArgs = @(
        "publish", $Project,
        "-c", $Configuration,
        "-r", $rid,
        "-p:PublishAot=true",
        "-p:IlcOptimizationPreference=Size",
        "-o", $outDir
    )

    if (-not $IncludeSymbols) {
        $publishArgs += "-p:StripSymbols=true"
        $publishArgs += "-p:DebugType=None"
        $publishArgs += "-p:DebugSymbols=false"
    }

    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Native AOT publish failed for target $rid."
        exit $LASTEXITCODE
    }
}

Write-Host ""
Write-Host "=== Native AOT Publish Summary ===" -ForegroundColor Cyan
foreach ($rid in $Targets) {
    $outDir = Join-Path $OutputRoot $rid
    $exeName = if ($rid.StartsWith("win-")) { "ISPFEditor.exe" } else { "ISPFEditor" }
    $exePath = Join-Path $outDir $exeName
    if (Test-Path $exePath) {
        $sizeMB = [Math]::Round((Get-Item $exePath).Length / 1MB, 2)
        Write-Host ("  {0,-12} -> {1} ({2} MB)" -f $rid, $exePath, $sizeMB) -ForegroundColor Green
    } else {
        Write-Warning "  $rid -> Expected binary not found at $exePath"
    }
}
