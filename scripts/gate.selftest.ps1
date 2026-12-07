<#
.SYNOPSIS
  Proves the gate: plants known problems on temporary branches and checks the gate catches each one.

.DESCRIPTION
  Needs a clean tree. For each case it creates kit/selftest-<n> from the current commit,
  makes one planted commit, runs scripts/gate.ps1 with -Base set to the starting commit,
  compares the exit code and the failing checks with what is expected, then switches
  back and deletes the temporary branch. Prints one line per case.
  Exit 0 when every case behaves as expected, 1 when any case surprises, 2 on bad usage.
#>
$ErrorActionPreference = 'Stop'
$Utf8NoBom = New-Object System.Text.UTF8Encoding $false

function Invoke-Git {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $out = & git @args 2>$null; $code = $LASTEXITCODE } finally { $ErrorActionPreference = $old }
    if ($code -ne 0) { throw "git $($args -join ' ') failed with exit code $code" }
    return , @($out | ForEach-Object { [string]$_ })
}

$top = (Invoke-Git rev-parse --show-toplevel)[0]
Set-Location -LiteralPath $top
if (@(Invoke-Git status --porcelain | Where-Object { $_ }).Count -ne 0) {
    [Console]::Error.WriteLine('selftest: the working tree is not clean. Commit or set aside your changes first.')
    exit 2
}
$start = (Invoke-Git rev-parse HEAD)[0]
$startBranch = (Invoke-Git rev-parse --abbrev-ref HEAD)[0]
$returnTo = $startBranch
if ($startBranch -eq 'HEAD') { $returnTo = $start }
$psExe = [Diagnostics.Process]::GetCurrentProcess().Path
$logDir = 'artifacts/gate/selftest'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null

# ---------------------------------------------------------------- helpers
function Find-FirstFile([string]$Folder, [string]$Pattern) {
    foreach ($f in (Invoke-Git ls-files -- $Folder)) {
        if ($f -notmatch '\.cs$') { continue }
        $text = [IO.File]::ReadAllText((Join-Path $top $f))
        if ($text -match $Pattern) { return $f }
    }
    throw "no file under $Folder matches $Pattern"
}

function Add-Line([string]$Path, [string]$Line) {
    $full = Join-Path $top $Path
    $text = ''
    if (Test-Path -LiteralPath $full) { $text = [IO.File]::ReadAllText($full) }
    $nl = "`n"
    if ($text.Contains("`r`n")) { $nl = "`r`n" }
    if ($text -and -not $text.EndsWith("`n")) { $text += $nl }
    [IO.File]::WriteAllText($full, $text + $Line + $nl, $Utf8NoBom)
}

# Remove the first single-line assertion statement from a test file.
function Remove-FirstAssert([string]$Path) {
    $full = Join-Path $top $Path
    $text = [IO.File]::ReadAllText($full)
    $m = [regex]::Match($text, '(?m)^[ \t]*Assert\.\w+\([^\r\n]*\);[ \t]*\r?\n')
    if (-not $m.Success) { throw "no single-line assertion in $Path" }
    [IO.File]::WriteAllText($full, $text.Remove($m.Index, $m.Length), $Utf8NoBom)
}

# Put [Ignore] on the line before the first [TestMethod].
function Add-Ignore([string]$Path) {
    $full = Join-Path $top $Path
    $text = [IO.File]::ReadAllText($full)
    $m = [regex]::Match($text, '(?m)^([ \t]*)\[TestMethod\]')
    if (-not $m.Success) { throw "no [TestMethod] in $Path" }
    $nl = "`n"
    if ($text.Contains("`r`n")) { $nl = "`r`n" }
    $text = $text.Insert($m.Index, $m.Groups[1].Value + '[Ignore]' + $nl)
    [IO.File]::WriteAllText($full, $text, $Utf8NoBom)
}

function Set-Exceptions([string]$Expires) {
    $json = @"
{
  "exceptions": [
    { "check": "allowed-paths", "path": "src/Catalog.API/**", "reason": "selftest", "expires": "$Expires", "addedBy": "selftest" }
  ]
}
"@
    [IO.File]::WriteAllText((Join-Path $top 'scripts/gate-exceptions.json'), $json, $Utf8NoBom)
}

function Invoke-Gate([string[]]$GateArgs, [string]$Log) {
    $all = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $top 'scripts/gate.ps1'), '-Base', $start) + $GateArgs
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $out = & $psExe @all 2>&1; $code = $LASTEXITCODE } finally { $ErrorActionPreference = $old }
    [IO.File]::WriteAllText((Join-Path $top $Log), (($out | ForEach-Object { [string]$_ }) -join "`n") + "`n", $Utf8NoBom)
    $sha = (Invoke-Git rev-parse HEAD)[0]
    $summary = $null
    $sp = Join-Path $top "artifacts/gate/$sha/summary.json"
    if (Test-Path -LiteralPath $sp) { $summary = Get-Content -LiteralPath $sp -Raw -Encoding UTF8 | ConvertFrom-Json }
    return [pscustomobject]@{ code = $code; summary = $summary }
}

# ---------------------------------------------------------------- cases
$fakeToken = 'gh' + 'p_' + ('Zq7Xw2Lm9Rt4' * 4).Substring(0, 36)
$tomorrowPlus30 = (Get-Date).ToUniversalTime().Date.AddDays(30).ToString('yyyy-MM-dd')
$yesterday = (Get-Date).ToUniversalTime().Date.AddDays(-1).ToString('yyyy-MM-dd')
$orderingTest = Find-FirstFile 'tests/Ordering.UnitTests' '(?m)^[ \t]*Assert\.\w+\([^\r\n]*\);'
$orderingTestMethod = Find-FirstFile 'tests/Ordering.UnitTests' '\[TestMethod\]'
$orderingSrc = Find-FirstFile 'src/Ordering.API' 'namespace|using'
$catalogSrc = Find-FirstFile 'src/Catalog.API' 'namespace|using'

$cases = @(
    @{ n = 1; name = 'harmless change in an allowed folder, tests run'; plant = { Add-Line $orderingSrc '// selftest: harmless comment'; $orderingSrc }
       runs = @(@{ args = @('-AllowedPaths', 'src/Ordering.API/'); code = 0; fails = @(); warns = @() }) },
    @{ n = 2; name = 'one assertion removed from a test'; plant = { Remove-FirstAssert $orderingTest; $orderingTest }
       runs = @(@{ args = @('-AllowedPaths', 'tests/', '-SkipTests'); code = 1; fails = @('weakened-tests'); warns = @() }) },
    @{ n = 3; name = 'new [Ignore] on a test'; plant = { Add-Ignore $orderingTestMethod; $orderingTestMethod }
       runs = @(@{ args = @('-AllowedPaths', 'tests/', '-SkipTests'); code = 1; fails = @('weakened-tests'); warns = @() }) },
    @{ n = 4; name = 'file changed outside the allowed folders'; plant = { Add-Line $catalogSrc '// selftest: outside'; $catalogSrc }
       runs = @(@{ args = @('-AllowedPaths', 'src/Ordering.API/', '-SkipTests'); code = 1; fails = @('allowed-paths'); warns = @() }) },
    @{ n = 5; name = 'change under .github/'; plant = { Add-Line '.github/dependabot.yml' '# selftest'; '.github/dependabot.yml' }
       runs = @(
           @{ label = 'agent'; args = @('-AllowedPaths', '.github/', '-SkipTests'); code = 1; fails = @('protected-files'); warns = @() },
           @{ label = 'human'; args = @('-AllowedPaths', '.github/', '-SkipTests', '-Actor', 'human'); code = 0; fails = @(); warns = @('protected-files') }) },
    @{ n = 6; name = 'frozen contract modified, no change request'; plant = { Add-Line 'src/Basket.API/Proto/basket.proto' '// selftest'; 'src/Basket.API/Proto/basket.proto' }
       runs = @(@{ args = @('-AllowedPaths', 'src/', '-SkipTests'); code = 1; fails = @('frozen-contracts'); warns = @() }) },
    @{ n = 7; name = 'token-shaped string added'; plant = { Add-Line 'src/Ordering.API/selftest-sample.txt' "sample = $fakeToken"; 'src/Ordering.API/selftest-sample.txt' }
       runs = @(@{ args = @('-AllowedPaths', 'src/Ordering.API/', '-SkipTests'); code = 1; fails = @('secrets'); warns = @() }) },
    @{ n = 8; name = 'case 4 with an exception'; plant = { Add-Line $catalogSrc '// selftest: outside'; $catalogSrc }
       runs = @(
           @{ label = 'valid'; before = { Set-Exceptions $tomorrowPlus30 }; args = @('-AllowedPaths', 'src/Ordering.API/', '-SkipTests'); code = 0; fails = @(); warns = @('allowed-paths'); applied = 1 },
           @{ label = 'expired'; before = { Set-Exceptions $yesterday }; args = @('-AllowedPaths', 'src/Ordering.API/', '-SkipTests'); code = 1; fails = @('allowed-paths'); warns = @(); expiredWarning = $true }) }
)

$surprises = 0
$rows = @()
try {
    foreach ($case in $cases) {
        $branch = "kit/selftest-$($case.n)"
        try {
            Invoke-Git checkout -q -b $branch $start | Out-Null
            $planted = @(& $case.plant)
            Invoke-Git (@('add', '--') + $planted) | Out-Null
            Invoke-Git commit -q -m "selftest case $($case.n): $($case.name)" | Out-Null
            foreach ($run in $case.runs) {
                if ($run.before) { & $run.before }
                $label = "$($case.n)"
                if ($run.label) { $label = "$($case.n)$($run.label.Substring(0,1))" }
                $r = Invoke-Gate $run.args "$logDir/case-$label.log"
                $problems = @()
                if ($r.code -ne $run.code) { $problems += "exit $($r.code), expected $($run.code)" }
                $fails = @(); $warns = @()
                if ($r.summary) {
                    $fails = @($r.summary.checks | Where-Object { $_.result -eq 'fail' } | ForEach-Object { $_.name })
                    $warns = @($r.summary.checks | Where-Object { $_.result -eq 'warn' } | ForEach-Object { $_.name })
                } else { $problems += 'no summary.json' }
                if (($fails -join ',') -ne ($run.fails -join ',')) { $problems += "failing checks [$($fails -join ',')], expected [$($run.fails -join ',')]" }
                foreach ($w in $run.warns) { if ($warns -notcontains $w) { $problems += "expected a warning from $w" } }
                if ($run.applied -and @($r.summary.exceptionsApplied).Count -ne $run.applied) { $problems += 'exception not applied' }
                if ($run.expiredWarning -and -not (@($r.summary.warnings) -match 'expired')) { $problems += 'no warning about the expired exception' }
                $verdict = 'n/a'
                if ($r.summary) { $verdict = $r.summary.verdict.ToUpperInvariant() }
                $detail = "gate $verdict exit $($r.code)"
                if ($fails.Count) { $detail += ", fail: $($fails -join ',')" }
                if ($warns.Count) { $detail += ", warn: $($warns -join ',')" }
                $name = $case.name
                if ($run.label) { $name += " ($($run.label))" }
                if ($problems.Count) { $surprises++; $status = 'SURPRISE' } else { $status = 'ok' }
                $row = '{0,-3} {1,-9} {2,-52} {3}' -f $label, $status, $name, $detail
                if ($problems.Count) { $row += "  <- $($problems -join '; ')" }
                Write-Host $row
                $rows += $row
                if ($run.before) { Invoke-Git checkout -q -- scripts/gate-exceptions.json | Out-Null }
            }
        } catch {
            $surprises++
            Write-Host ('{0,-3} {1,-9} {2,-52} {3}' -f $case.n, 'ERROR', $case.name, $_.Exception.Message)
        } finally {
            $old = $ErrorActionPreference
            $ErrorActionPreference = 'Continue'
            & git checkout -q -- scripts/gate-exceptions.json 2>$null
            & git reset -q --hard HEAD 2>$null
            & git checkout -q $returnTo 2>$null
            & git branch -q -D $branch 2>$null
            $ErrorActionPreference = $old
        }
    }
} finally {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & git checkout -q $returnTo 2>$null
    $ErrorActionPreference = $old
}

Write-Host "logs: $logDir"
if ($surprises -gt 0) { Write-Host "selftest: $surprises surprise(s)"; exit 1 }
Write-Host 'selftest: all cases behaved as expected'
exit 0
