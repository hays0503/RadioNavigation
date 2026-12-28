<#
.SYNOPSIS
    Stages a clean, runtime-only RadioNavigation release directory (and optional zip)
    excluding Dev/, docs/, Tools/, git metadata, caches, and debug probe data.
#>
[CmdletBinding()]
param(
    [string]$OutputDir = "",
    [switch]$Zip
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\release\RadioNavigation"
} elseif (-not [System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir = Join-Path $repoRoot $OutputDir
}

$manifestPath = Join-Path $repoRoot "Manifest.json"
if (-not (Test-Path -LiteralPath $manifestPath)) {
    throw "Manifest.json not found at $manifestPath"
}
$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
$version = if ($manifest.version) { [string]$manifest.version } else { "dev" }

Write-Host "[pack-release] Staging RadioNavigation v$version -> $OutputDir"

if (Test-Path -LiteralPath $OutputDir) {
    Remove-Item -LiteralPath $OutputDir -Recurse -Force
}
New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

# 1. Root files
foreach ($rootFile in @("Manifest.json", "README.md")) {
    $src = Join-Path $repoRoot $rootFile
    if (Test-Path -LiteralPath $src) {
        Copy-Item -LiteralPath $src -Destination (Join-Path $OutputDir $rootFile) -Force
    }
}

# 2. Source/ (excluding dev-only data probes / temp artifacts)
$excludedSourceFiles = @(
    "LeuchtfeuerExcluded.json",
    "LeuchtfeuerLandProbe.csv"
)
$excludedExtensions = @(".pdb", ".bak", ".tmp", ".xcf", ".blend", ".psd")

$sourceRoot = Join-Path $repoRoot "Source"
$sourceFiles = Get-ChildItem -LiteralPath $sourceRoot -Recurse -File
foreach ($file in $sourceFiles) {
    if ($excludedSourceFiles -contains $file.Name) { continue }
    if ($excludedExtensions -contains $file.Extension.ToLowerInvariant()) { continue }
    $rel = $file.FullName.Substring($repoRoot.Length + 1)
    $dst = Join-Path $OutputDir $rel
    $dstDir = Split-Path -Parent $dst
    if (-not (Test-Path -LiteralPath $dstDir)) {
        New-Item -ItemType Directory -Path $dstDir -Force | Out-Null
    }
    Copy-Item -LiteralPath $file.FullName -Destination $dst -Force
}

# 3. Runtime asset directories
$assetCopies = @(
    @{ Rel = "Bundles\testui"; Required = $true },
    @{ Rel = "Bundles\testui.manifest"; Required = $false },
    @{ Rel = "CPlath\cplath_sextant"; Required = $true },
    @{ Rel = "CPlath\cplath_animated"; Required = $true },
    @{ Rel = "MHR1\mhr1"; Required = $true },
    @{ Rel = "UJagd\ujagd_stoppuhr"; Required = $true },
    @{ Rel = "KMWatch\km_geering_watch"; Required = $true },
    @{ Rel = "T3PLLa38\t3plla38"; Required = $true },
    @{ Rel = "T3PLLa38\t3plla38.manifest"; Required = $false }
)

foreach ($entry in $assetCopies) {
    $src = Join-Path $repoRoot $entry.Rel
    if (-not (Test-Path -LiteralPath $src)) {
        if ($entry.Required) {
            throw "Required runtime asset missing: $src"
        }
        continue
    }
    $dst = Join-Path $OutputDir $entry.Rel
    $dstDir = Split-Path -Parent $dst
    if (-not (Test-Path -LiteralPath $dstDir)) {
        New-Item -ItemType Directory -Path $dstDir -Force | Out-Null
    }
    Copy-Item -LiteralPath $src -Destination $dst -Force
}

$funkpeilSrc = Join-Path $repoRoot "T3PLLa38\Funkpeil"
if (Test-Path -LiteralPath $funkpeilSrc) {
    $funkpeilDst = Join-Path $OutputDir "T3PLLa38\Funkpeil"
    Copy-Item -LiteralPath $funkpeilSrc -Destination $funkpeilDst -Recurse -Force
}

$booksSrc = Join-Path $repoRoot "Books"
if (Test-Path -LiteralPath $booksSrc) {
    $compiledDirs = Get-ChildItem -LiteralPath $booksSrc -Directory | ForEach-Object {
        Join-Path $_.FullName "compiled"
    } | Where-Object { Test-Path -LiteralPath $_ }
    foreach ($cDir in $compiledDirs) {
        $rel = $cDir.Substring($repoRoot.Length + 1)
        $dst = Join-Path $OutputDir $rel
        $dstParent = Split-Path -Parent $dst
        if (-not (Test-Path -LiteralPath $dstParent)) {
            New-Item -ItemType Directory -Path $dstParent -Force | Out-Null
        }
        Copy-Item -LiteralPath $cDir -Destination $dst -Recurse -Force
    }
}

# 4. Self-verification of staged tree
$requiredStaged = @(
    "Manifest.json",
    "Source\Logic\Main.cs",
    "Source\Data\Leuchtfeuer.json",
    "Source\Data\sh5-sun.bin",
    "Source\Data\planets-1939-1945.bin",
    "Bundles\testui",
    "CPlath\cplath_sextant",
    "T3PLLa38\t3plla38",
    "Books\elektra-sonne\compiled\en\meta.json",
    "Books\elektra-sonne\compiled\ru\meta.json",
    "Books\elektra-sonne\compiled\de\meta.json",
    "MHR1\mhr1",
    "UJagd\ujagd_stoppuhr",
    "KMWatch\km_geering_watch",
    "Books\mhr1-rechenschieber\compiled\en\meta.json",
    "Books\mhr1-rechenschieber\compiled\ru\meta.json",
    "Books\mhr1-rechenschieber\compiled\de\meta.json"
)
foreach ($req in $requiredStaged) {
    $p = Join-Path $OutputDir $req
    if (-not (Test-Path -LiteralPath $p)) {
        throw "Staged release verification failed - missing: $req"
    }
}

$forbiddenStaged = @(
    "Dev",
    "docs",
    "Tools",
    "artifacts",
    "graphify-out",
    "radionavigation.dll",
    "Source\Data\LeuchtfeuerExcluded.json",
    "Source\Data\LeuchtfeuerLandProbe.csv",
    "Source\UI\CPlathExistingCharacterPrototype.cs"
)
foreach ($forb in $forbiddenStaged) {
    $p = Join-Path $OutputDir $forb
    if (Test-Path -LiteralPath $p) {
        throw "Staged release verification failed - forbidden entry present: $forb"
    }
}

# 5. Summary & size report
$allStaged = Get-ChildItem -LiteralPath $OutputDir -Recurse -File
$totalBytes = ($allStaged | Measure-Object -Property Length -Sum).Sum
$totalMb = [math]::Round($totalBytes / 1MB, 2)

Write-Host ""
Write-Host "===== [pack-release] Staged Summary ====="
$topGroups = $allStaged | Group-Object {
    $rel = $_.FullName.Substring($OutputDir.Length + 1)
    $parts = $rel.Split([System.IO.Path]::DirectorySeparatorChar)
    if ($parts.Length -gt 1) { $parts[0] } else { "(root)" }
} | Sort-Object Name

foreach ($g in $topGroups) {
    $mb = [math]::Round((($g.Group | Measure-Object -Property Length -Sum).Sum) / 1MB, 2)
    Write-Host ("  {0,-14} {1,4} files  {2,7:F2} MB" -f $g.Name, $g.Count, $mb)
}
Write-Host ("  {0,-14} {1,4} files  {2,7:F2} MB" -f "TOTAL", $allStaged.Count, $totalMb)

$testuiSizeMb = [math]::Round((Get-Item -LiteralPath (Join-Path $OutputDir "Bundles\testui")).Length / 1MB, 2)
if ($testuiSizeMb -gt 30) {
    Write-Warning "[pack-release] Bundles\testui is $testuiSizeMb MB (>30 MB). Rebuild bundle in Unity without main.mp4/.xcf/legacy 2D assets (R2.1)."
}

if ($Zip) {
    $zipPath = Join-Path (Split-Path -Parent $OutputDir) ("RadioNavigation-v{0}.zip" -f $version)
    if (Test-Path -LiteralPath $zipPath) {
        Remove-Item -LiteralPath $zipPath -Force
    }
    Compress-Archive -Path $OutputDir -DestinationPath $zipPath -CompressionLevel Optimal
    $zipMb = [math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 2)
    Write-Host "[pack-release] Archive created -> $zipPath ($zipMb MB)"
}

Write-Host "[pack-release] OK"
