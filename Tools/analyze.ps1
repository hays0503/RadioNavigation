param(
    [ValidateSet("info", "warning", "error")]
    [string]$Severity = "warning",
    [ValidateSet("quick", "full")]
    [string]$Profile = "full",
    [switch]$Fix,
    [switch]$Json,
    [switch]$SkipSourceCheck,
    [switch]$IdeAudit,
    [switch]$RnAudit,
    [switch]$UpdateBaseline
)

# Roslynator CLI analysis wrapper for RadioNavigation.
#
# Uses the analysis-only RadioNavigation.Analysis.csproj (net48 + the REAL
# UnityEngine.* and game DLLs from UBOAT_Data\Managed). This is the correct
# semantic model - Roslyn resolves the actual Unity API surface UBOAT is built
# against. No stubs, no OpenMod.Redist.
#
# Why net48: netstandard2.0 conflicts with Unity's mscorlib-2.0-based assemblies
# (CS0012 flood -> analyzers never run). .NET Framework TFMs unify mscorlib so
# the real Unity DLLs resolve cleanly: net40=16 CS errs, net45=4, net48=0.
#
# IMPORTANT: multiple csproj files sharing one obj/ folder corrupt each other's
# NuGet restore state (project.assets.json). A stale assets file makes Roslynator
# fail to resolve Unity types -> CS0012 flood -> analyzers never run (0 RCS).
# We therefore always `dotnet restore` the analysis project first.
#
# Profiles:
#   full  - every Roslynator rule enabled in .editorconfig (default)
#   quick - only high-signal / bug-catching rules (dead code, NRE/null safety,
#           IDisposable, allocations, comparisons, boxing, large members,
#           Unity lifecycle mistakes, C# 7.0 compatibility)
#
# Usage:
#   powershell -File Tools/analyze.ps1                     # full profile, warnings
#   powershell -File Tools/analyze.ps1 -Profile quick      # dangerous rules only
#   powershell -File Tools/analyze.ps1 -Severity info      # include info-level rules
#   powershell -File Tools/analyze.ps1 -Fix                # apply auto-fixes
#   powershell -File Tools/analyze.ps1 -Json               # SARIF output to file
#   powershell -File Tools/analyze.ps1 -SkipSourceCheck    # skip neural-slop gate
#   powershell -File Tools/analyze.ps1 -IdeAudit           # IDE0051/IDE0052 dead-member audit
#   powershell -File Tools/analyze.ps1 -RnAudit            # custom RN analyzer audit
#   powershell -File Tools/analyze.ps1 -UpdateBaseline     # refresh Dev/Analysis baseline

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$csproj = Join-Path $root "Dev\Analysis\RadioNavigation.Analysis.csproj"

if (-not (Test-Path $csproj)) {
    Write-Error "[RadioNavigation] Analysis project not found: $csproj"
    exit 1
}

$roslynator = Get-Command roslynator -ErrorAction SilentlyContinue
if (-not $roslynator) {
    Write-Error "[RadioNavigation] roslynator not on PATH. Install: dotnet tool install -g roslynator.dotnet.cli"
    exit 1
}

# Phase timings: the quick path costs ~300 s with no visibility into the split
# (SourceCheck vs restore vs Roslynator). Each heavy step records its seconds
# via Stop-Phase; Write-PhaseTimings prints the table before every terminal
# exit so the cost is visible on green runs and on failures alike.
$phaseTimes = [ordered]@{}
$phaseWatch = $null
function Stop-Phase([string]$name) {
    $phaseTimes[$name] = $phaseWatch.Elapsed.TotalSeconds.ToString("0.0", [cultureinfo]::InvariantCulture)
}
function Write-PhaseTimings() {
    Write-Host "--- analyze phase timings (s) ---"
    foreach ($key in $phaseTimes.Keys) {
        Write-Host ("  {0,-16} {1}" -f $key, $phaseTimes[$key])
    }
}

# Neural-slop gate: compile the mod against the clean (non-obfuscated) game source
# reference BEFORE static analysis. A hallucinated/wrong-signature game API call
# fails here instead of passing silently against the obfuscated DLL. The runner
# exits 0 only when all SourceCheck tests pass. Skip with -SkipSourceCheck.
if (-not $SkipSourceCheck) {
    $scproj = Join-Path $root "Dev\RadioNavigation.SourceCheck\RadioNavigation.SourceCheck.csproj"
    if (Test-Path $scproj) {
        Write-Host "[RadioNavigation] SourceCheck (neural-slop guard) ..."
        $phaseWatch = [System.Diagnostics.Stopwatch]::StartNew()
        $scdll = Join-Path $root "Dev\RadioNavigation.SourceCheck\bin\Release\net10.0\RadioNavigation.SourceCheck.dll"
        & dotnet build $scproj -c Release --nologo -v quiet
        if ($LASTEXITCODE -eq 0) {
            # Invoke via dotnet exec rather than dotnet run/apphost: native
            # apphost.exe fails with 0xC0000142 on restricted tokens.
            & dotnet exec $scdll
        }
        if ($LASTEXITCODE -ne 0) {
            Stop-Phase "SourceCheck"
            Write-Host "[RadioNavigation] SourceCheck FAILED - mod references a game API that does not exist / has wrong signature (neural slop). Fix before analyzing." -ForegroundColor Red
            Write-PhaseTimings
            exit $LASTEXITCODE
        }
        Stop-Phase "SourceCheck"
        Write-Host "[RadioNavigation] SourceCheck PASS"
    }
    else {
        Write-Warning "[RadioNavigation] SourceCheck project not found ($scproj) - gate skipped."
    }
}

# Restore this project's own Dev/Analysis/obj before analysis.
$phaseWatch = [System.Diagnostics.Stopwatch]::StartNew()
& dotnet restore $csproj | Out-Null
if ($LASTEXITCODE -ne 0) {
    Stop-Phase "Restore"
    Write-Host "[RadioNavigation] dotnet restore failed for $csproj" -ForegroundColor Red
    Write-PhaseTimings
    exit $LASTEXITCODE
}
Stop-Phase "Restore"

# IDE0051 (unused private member) + IDE0052 (unread private member) audit
# (risk register iter6). Roslynator CLI never surfaces IDE rules, so this
# phase builds the analysis project with -p:EnforceCodeStyleInBuild=true
# instead. Enforcement is CLI-only: the repo carries just the inert severity
# lines in .editorconfig, so quick/full runs, tests.ps1 and build.ps1 are
# unaffected. NoWarn drops CS0414 for one run to compare the compiler's own
# write-only-field detector against IDE0052 (decision logged in AGENTS.md).
# Triage: Unity engine-called methods (Awake/Update/...) are noise — the
# engine invokes them, Roslyn cannot see it. Everything else blocks (exit 1).
if ($IdeAudit) {
    $unityNoise = @('Awake','Start','Update','LateUpdate','FixedUpdate',
        'OnDestroy','OnEnable','OnDisable','OnTransformParentChanged','OnApplicationFocus','OnApplicationPause',
        'OnValidate','OnDrawGizmos',
        'OnPreRender','OnPostRender','OnAudioFilterRead','OnTriggerEnter',
        'OnTriggerExit','OnCollisionEnter','OnPointerClick','OnPointerEnter',
        'OnPointerExit','OnDrag','OnBeginDrag','OnEndDrag','OnScroll')
    # Only the reviewed StarsMesh message may use this extra exception. Source
    # guards bind the warning to its sole declared type; metadata verifies the
    # qualified type, real inheritance and exact signature without running code.
    # Unknown layouts or unavailable metadata remain genuine (fail closed).
    function Test-StarsRenderMessage([string]$diagnostic) {
        $loc = [regex]::Match($diagnostic, '^(.+)\((\d+),\d+\): warning IDE0051:.*"StarsMesh\.OnWillRenderObject"')
        $source = Join-Path $root 'Source\Logic\StarsMesh.cs'
        if (-not $loc.Success -or $loc.Groups[1].Value -ine $source) { return $false }
        $text = [IO.File]::ReadAllText($source)
        $types = [regex]::Matches($text, '(?m)^\s*(?:(?:public|internal|private|protected|static|sealed|abstract|partial)\s+)*(?:class|struct|interface|enum)\s+\w+')
        if ($types.Count -ne 1 -or [regex]::Matches($text, '(?m)^\s*namespace\s+').Count -ne 1 -or
            -not [regex]::IsMatch($text, '(?m)^\s*namespace\s+UBOAT\.Mods\.RadioNavigation\s*$')) { return $false }
        $lines = $text -split "`r?`n"
        $line = [int]$loc.Groups[2].Value - 1
        if ($line -lt 0 -or $line -ge $lines.Count -or
            -not [regex]::IsMatch($lines[$line], '^\s*private\s+void\s+OnWillRenderObject\s*\(\s*\)\s*\{?\s*$')) { return $false }
        $assemblies = @(Get-ChildItem -LiteralPath (Join-Path (Split-Path $csproj) 'bin') -Recurse -Filter 'RadioNavigation.Analysis.dll' |
            Where-Object { $_.DirectoryName -match '[\\/]Release[\\/]net48$' })
        if ($assemblies.Count -ne 1) { return $false }
        $directories = @($assemblies[0].DirectoryName,
            'C:\Program Files (x86)\Steam\steamapps\common\UBOAT\UBOAT_Data\Managed')
        $resolveBody = {
            param($sender, $request)
            $name = New-Object Reflection.AssemblyName($request.Name)
            foreach ($directory in $directories) {
                $path = Join-Path $directory ($name.Name + '.dll')
                if (Test-Path -LiteralPath $path) { return [Reflection.Assembly]::ReflectionOnlyLoadFrom($path) }
            }
            return [Reflection.Assembly]::ReflectionOnlyLoad($request.Name)
        }.GetNewClosure()
        $resolve = [ResolveEventHandler]$resolveBody
        [AppDomain]::CurrentDomain.add_ReflectionOnlyAssemblyResolve($resolve)
        try {
            $assembly = [Reflection.Assembly]::ReflectionOnlyLoadFrom($assemblies[0].FullName)
            $type = $assembly.GetType('UBOAT.Mods.RadioNavigation.StarsMesh', $false)
            if ($null -eq $type) { return $false }
            $base = $type.BaseType
            while ($null -ne $base -and $base.FullName -cne 'UnityEngine.MonoBehaviour') { $base = $base.BaseType }
            if ($null -eq $base) { return $false }
            $flags = [Reflection.BindingFlags]'DeclaredOnly,Public,NonPublic,Instance,Static'
            $methods = @($type.GetMethods($flags) | Where-Object { $_.Name -ceq 'OnWillRenderObject' })
            return $methods.Count -eq 1 -and $methods[0].IsPrivate -and -not $methods[0].IsStatic -and
                -not $methods[0].IsGenericMethod -and $methods[0].ReturnType.FullName -ceq 'System.Void' -and
                $methods[0].GetParameters().Length -eq 0
        }
        catch { Write-Host "[RadioNavigation] Unity-message metadata unavailable; warning remains blocking: $_"; return $false }
        finally { [AppDomain]::CurrentDomain.remove_ReflectionOnlyAssemblyResolve($resolve) }
    }
    # NOTE: semicolons in -p: values MUST be %3B-escaped — MSBuild splits a
    # bare -p:NoWarn="a;b" into junk properties (MSB1006) after PowerShell
    # strips the quotes, and the audit would report a vacuous clean.
    # Rebuild (not incremental): IDE warnings only surface when Roslyn
    # actually compiles; an up-to-date no-op build reports a vacuous clean
    # (same trap as RnAudit).
    $phaseWatch = [System.Diagnostics.Stopwatch]::StartNew()
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = "Continue"; $buildLines = & dotnet build $csproj -c Release -p:EnforceCodeStyleInBuild=true -p:NoWarn="CS8032%3BCS0162%3BCS0219%3BCS0649" -t:Rebuild 2>&1; $ErrorActionPreference = $prevEap
    if ($LASTEXITCODE -ne 0) {
        Stop-Phase "IdeAudit-build"
        Write-Host "[RadioNavigation] IdeAudit build failed (exit $LASTEXITCODE) - refusing to report a clean audit on a broken compile" -ForegroundColor Red
        $buildLines | ForEach-Object { Write-Host $_ }
        Write-PhaseTimings
        exit $LASTEXITCODE
    }
    Stop-Phase "IdeAudit-build"
    $buildOut = $buildLines | Out-String
    # Build warnings repeat (project + target passes) — dedupe so counts
    # are stable run over run.
    $hits = @($buildOut -split "`r?`n" | Select-String -Pattern 'warning (IDE0051|IDE0052|CS0414)' | ForEach-Object { $_.Line.Trim() -replace '^\d+>', '' } | Sort-Object -Unique)
    $genuine = @()
    $noise = @()
    foreach ($h in $hits) {
        # Roslyn quotes the symbol in DOUBLE quotes ("Type.Member").
        $m = [regex]::Match($h, '"([^"]+)"')
        $memberName = ""
        if ($m.Success) {
            $dotted = $m.Groups[1].Value
            $dot = $dotted.LastIndexOf('.')
            if ($dot -ge 0) { $memberName = $dotted.Substring($dot + 1) }
        }
        if (($memberName -ne "" -and $unityNoise -contains $memberName) -or (Test-StarsRenderMessage $h)) { $noise += $h }
        else { $genuine += $h }
    }
    Write-Host "[RadioNavigation] IdeAudit: $($hits.Count) hit(s) ($($genuine.Count) genuine, $($noise.Count) Unity-noise)"
    if ($noise.Count -gt 0) {
        Write-Host "--- Unity-noise (engine-called, ignored) ---"
        $noise | ForEach-Object { Write-Host $_ }
    }
    if ($genuine.Count -gt 0) {
        Write-Host "--- GENUINE (fix or justify) ---"
        $genuine | ForEach-Object { Write-Host $_ }
        Write-Host "[RadioNavigation] IdeAudit FAILED - genuine dead members found"
        Write-PhaseTimings
        exit 1
    }
    Write-Host "[RadioNavigation] IdeAudit clean"
    Write-PhaseTimings
    exit 0
}

# RN audit: custom RadioNavigation analyzers (RN0001-RN0011, Harmony/Unity
# rules) run as part of the Analysis.csproj compilation. Nothing else gates
# on them, so a new RN hit can sit unnoticed between analyzer-test runs.
# This phase rebuilds the analyzers + the analysis project and fails on any
# `warning RNxxxx` line. Dedupe keeps counts stable run over run.
if ($RnAudit) {
    $analyzersProj = Join-Path $root "Dev\RadioNavigation.Analyzers\RadioNavigation.Analyzers.csproj"
    $phaseWatch = [System.Diagnostics.Stopwatch]::StartNew()
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = "Continue"; & dotnet build $analyzersProj -c Release --nologo -v q 2>&1 | Out-Null; $ErrorActionPreference = $prevEap
    if ($LASTEXITCODE -ne 0) {
        Stop-Phase "RnAudit-analyzers"
        Write-Host "[RadioNavigation] analyzers build failed (exit $LASTEXITCODE)" -ForegroundColor Red
        Write-PhaseTimings
        exit $LASTEXITCODE
    }
    Stop-Phase "RnAudit-analyzers"
    # Rebuild (not incremental): analyzer warnings only surface when Roslyn
    # actually compiles; an up-to-date no-op build reports a vacuous clean.
    $phaseWatch = [System.Diagnostics.Stopwatch]::StartNew()
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = "Continue"; $rnLines = & dotnet build $csproj -c Release --no-restore --nologo -v n -t:Rebuild 2>&1; $ErrorActionPreference = $prevEap
    if ($LASTEXITCODE -ne 0) {
        Stop-Phase "RnAudit-build"
        Write-Host "[RadioNavigation] RnAudit build failed (exit $LASTEXITCODE) - refusing to report a clean audit on a broken compile" -ForegroundColor Red
        $rnLines | ForEach-Object { Write-Host $_ }
        Write-PhaseTimings
        exit $LASTEXITCODE
    }
    Stop-Phase "RnAudit-build"
    $hits = @($rnLines | Select-String -Pattern 'warning RN\d+' | ForEach-Object { $_.Line.Trim() -replace '^\d+>', '' } | Sort-Object -Unique)
    # RN noise allowlist (exact file(line,col) + reason). Reviewed hits only:
    # - StationMapOverlay.cs(36,38) RN0006: throttled (0.5 s) one-shot retry until
    #   MapChartingUI exists, then legacyCleanupPending=false stops the loop forever.
    #   Awake-caching is impossible (scene timing); not a per-frame lookup.
    $rnNoise = @(
        'Source/UI/StationMapOverlay.cs(36,38)'
    )
    $genuine = @()
    foreach ($h in $hits) {
        $m = [regex]::Match($h, 'Source[\\/][^\(]+\(\d+,\d+\)')
        $loc = if ($m.Success) { $m.Value.Replace('\', '/') } else { "" }
        if ($loc -ne "" -and $rnNoise -contains $loc) { continue }
        $genuine += $h
    }
    Write-Host "[RadioNavigation] RnAudit: $($hits.Count) hit(s) ($($genuine.Count) genuine)"
    if ($genuine.Count -gt 0) {
        $genuine | ForEach-Object { Write-Host $_ }
        Write-Host "[RadioNavigation] RnAudit FAILED - custom analyzer hits found"
        Write-PhaseTimings
        exit 1
    }
    Write-Host "[RadioNavigation] RnAudit clean"
    Write-PhaseTimings
    exit 0
}

# High-signal rules for the 'quick' profile - only rules that catch real bugs,
# dead code, null/NRE hazards, perf/allocations, or serialization instability.
# Curated against the actual 3084-diagnostic breakdown of THIS codebase
# (2026-08-31). Cosmetic/style rules (var, braces, parens, doc comments, naming)
# are deliberately excluded - they belong to 'full' periodic audits only.
#
#   dead code:          RCS1213 (unused member), RCS1163 (unused param, e.g. __instance)
#   null/NRE safety:    none from Roslynator. RCS1146 (conditional access),
#                       RCS1128 / RCS1173 (coalesce) and RCS1221 (pattern vs
#                       as+nullcheck) rewrite explicit checks into operators that
#                       test the raw reference and miss Unity's destroyed
#                       objects; RN0011 (custom analyzer) guards the opposite.
#   correctness:        RCS1169 (make readonly), RCS1129 (redundant init),
#                       RCS1238 (nested ?:), RCS1097 (redundant ToString),
#                       RCS1258 (redundant enum flag)
#   perf/allocation:    RCS1198 (boxing), RCS1188 (redundant async/await)
#   serialization:      RCS1161 (enum explicit values - save-data stability)
$quickRules = @(
    "RCS1213","RCS1163",
    "RCS1169","RCS1129","RCS1238","RCS1097","RCS1258",
    "RCS1198","RCS1188","RCS1161"
)

# Roslynator's --supported-diagnostics takes a SPACE-separated list (one arg per
# rule). Comma-joining in a single arg silently matches nothing ("No analyzers found").
function Add-SupportedDiagnostics {
    param([string[]]$RuleList, [System.Collections.ArrayList]$Target)
    if ($Profile -eq "quick") {
        [void]$Target.Add("--supported-diagnostics")
        foreach ($r in $RuleList) { [void]$Target.Add($r) }
    }
}

if ($Fix) {
    $fixArgs = New-Object System.Collections.ArrayList
    Add-SupportedDiagnostics $quickRules $fixArgs
    $phaseWatch = [System.Diagnostics.Stopwatch]::StartNew()
    & roslynator fix $csproj --severity-level $Severity @fixArgs
    Stop-Phase "Roslynator"
    Write-PhaseTimings
    exit $LASTEXITCODE
}

$args = New-Object System.Collections.ArrayList
Add-SupportedDiagnostics $quickRules $args

if ($Json) {
    $out = Join-Path $root "artifacts\reports\roslynator\roslynator-report.sarif"
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $out) | Out-Null
    $args += "--output", $out, "--output-format", "sarif"
    $phaseWatch = [System.Diagnostics.Stopwatch]::StartNew()
    & roslynator analyze $csproj --severity-level $Severity @args
    Stop-Phase "Roslynator"
    Write-Host "[RadioNavigation] SARIF report -> $out"
    Write-PhaseTimings
    exit $LASTEXITCODE
}

# Roslynator baseline gate (quick profile, warning severity only): the triaged
# diagnostic set is committed in roslynator-baseline.txt (rule+file+message,
# line numbers stripped). A run fails only on NEW diagnostics; fixed ones are
# reported and the baseline refreshes via -UpdateBaseline (separate commit
# with a reason). Full-profile and info runs stay advisory.
function Get-NormalizedDiagnostics {
    param([string[]]$Lines, [string]$Root)
    $out = @()
    $rootPrefix = $Root.Replace('/', '\').TrimEnd('\') + '\'
    foreach ($line in $Lines) {
        $m = [regex]::Match($line, '^(.*)\(\d+,\d+\):\s*(warning (?:RCS|IDE|CS)\d+):\s*(.*)$')
        if (-not $m.Success) { continue }
        # Roslynator emits relative paths when the project sits at the root,
        # absolute paths for linked sources in Dev/Analysis. Strip its display
        # indent first and match a directory boundary, not a sibling prefix.
        $path = $m.Groups[1].Value.Trim().Replace('/', '\')
        if ($path.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            $path = $path.Substring($rootPrefix.Length)
        }
        $out += "$path : $($m.Groups[2].Value): $($m.Groups[3].Value)".TrimEnd()
    }
    return @($out | Sort-Object -Unique)
}

$baselineFile = Join-Path $root "Dev\Analysis\roslynator-baseline.txt"
if ($UpdateBaseline) {
    if ($Profile -ne "quick" -or $Severity -ne "warning") {
        Write-Error "[RadioNavigation] -UpdateBaseline requires -Profile quick -Severity warning (found Profile=$Profile Severity=$Severity)"
        exit 1
    }
    $phaseWatch = [System.Diagnostics.Stopwatch]::StartNew()
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = "Continue"; $fresh = & roslynator analyze $csproj --severity-level $Severity @args 2>&1; $ErrorActionPreference = $prevEap; $rosExit = $LASTEXITCODE
    Stop-Phase "Roslynator"
    $fresh | ForEach-Object { Write-Host $_ }
    $normalizedFresh = Get-NormalizedDiagnostics $fresh $root
    if ($rosExit -ne 0 -and $normalizedFresh.Count -eq 0) {
        Write-Host "[RadioNavigation] roslynator failed without diagnostics (exit $rosExit) - baseline not updated" -ForegroundColor Red
        Write-PhaseTimings
        exit $rosExit
    }
    $normalizedFresh | Set-Content -LiteralPath $baselineFile
    Write-Host "[RadioNavigation] baseline refreshed - commit it with a reason"
    Write-PhaseTimings
    exit 0
}

if ($Profile -eq "quick" -and $Severity -eq "warning") {
    $phaseWatch = [System.Diagnostics.Stopwatch]::StartNew()
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = "Continue"; $rosOut = & roslynator analyze $csproj --severity-level $Severity @args 2>&1; $ErrorActionPreference = $prevEap
    Stop-Phase "Roslynator"
    $rosExit = $LASTEXITCODE
    $rosOut | ForEach-Object { Write-Host $_ }
    $current = Get-NormalizedDiagnostics $rosOut $root
    if ($rosExit -ne 0 -and $current.Count -eq 0) {
        Write-Host "[RadioNavigation] roslynator failed without diagnostics (exit $rosExit)" -ForegroundColor Red
        Write-PhaseTimings
        exit $rosExit
    }
    if (-not (Test-Path $baselineFile)) {
        $current | Set-Content -LiteralPath $baselineFile
        Write-Host "[RadioNavigation] no baseline found - written ($($current.Count) entries), commit it as reference"
        Write-PhaseTimings
        exit $rosExit
    }
    # Keep the committed baseline byte-for-byte; older entries carry the CLI's
    # display indent, which is not part of a diagnostic's identity.
    $baseline = @(Get-Content -LiteralPath $baselineFile | ForEach-Object { $_.TrimStart() })
    $diff = Compare-Object -ReferenceObject $baseline -DifferenceObject $current
    $new = @($diff | Where-Object { $_.SideIndicator -eq "=>" } | ForEach-Object { $_.InputObject })
    $fixed = @($diff | Where-Object { $_.SideIndicator -eq "<=" } | ForEach-Object { $_.InputObject })
    if ($new.Count -gt 0) {
        Write-Host "--- NEW diagnostics (blocking) ---"
        $new | ForEach-Object { Write-Host $_ }
        Write-Host "[RadioNavigation] baseline gate FAILED - $($new.Count) new diagnostic(s)"
        Write-PhaseTimings
        exit 1
    }
    if ($fixed.Count -gt 0) {
        Write-Host "[RadioNavigation] improved: $($fixed.Count) baseline diagnostic(s) fixed (run -UpdateBaseline to refresh)"
    }
    Write-Host "[RadioNavigation] baseline gate clean"
    # Roslynator exits non-zero whenever it reports diagnostics - including the
    # triaged baseline ones - so the gate verdict is the diff above, not $rosExit.
    # But error-level lines mean a real failure (broken build, analyzer crash):
    # preserve the raw code in that case instead of masking it.
    $hasErrors = @($rosOut | Where-Object { $_ -match '\(\d+,\d+\):\s*error\s' }).Count -gt 0
    if ($hasErrors) {
        Write-PhaseTimings
        exit $rosExit
    }
    Write-PhaseTimings
    exit 0
}

$phaseWatch = [System.Diagnostics.Stopwatch]::StartNew()
& roslynator analyze $csproj --severity-level $Severity @args
Stop-Phase "Roslynator"
Write-PhaseTimings
exit $LASTEXITCODE
