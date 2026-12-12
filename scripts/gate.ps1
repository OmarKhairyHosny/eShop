<#
.SYNOPSIS
  The gate: one set of checks that every change must pass, in every lane.

.DESCRIPTION
  Compares the merge base of -Base and HEAD with HEAD and runs these checks:
    1 real-work         at least one commit after the merge base
    2 allowed-paths     every changed file is inside -AllowedPaths
    3 weakened-tests    no deleted tests, fewer test attributes or asserts, or new Skip/Ignore
    4 protected-files   no change to protected paths (fail for agent, warn for human)
    5 frozen-contracts  no modified/deleted/renamed frozen contract without -ChangeRequest
    6 secrets           no token-shaped strings or hard-coded passwords in added lines
    7 build-and-tests   dotnet test --project <file> for each test project
  Writes artifacts/gate/<sha>/summary.json and prints a table.
  Exit codes: 0 pass, 1 fail, 2 bad usage.
  Runs under Windows PowerShell 5.1 and PowerShell 7. See scripts/README.md.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File scripts/gate.ps1 -AllowedPaths src/Ordering.API/,tests/Ordering.UnitTests/
#>
[CmdletBinding()]
param(
    [string]$Base,
    [string[]]$AllowedPaths,
    [string[]]$TestProject,
    [string]$Actor,
    [string]$ChangeRequest,
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$Utf8NoBom = New-Object System.Text.UTF8Encoding $false
try { [Console]::OutputEncoding = $Utf8NoBom } catch { }

function Exit-Usage([string]$Message) {
    [Console]::Error.WriteLine("gate: usage error: $Message")
    exit 2
}

# Run a native command. Returns its stdout lines; throws when the exit code is not 0
# (unless -AllowFail). The exit code is left in $script:LastNativeExit.
function Invoke-Native {
    param([string]$File, [string[]]$Arguments, [switch]$AllowFail)
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = & $File @Arguments 2>$null
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $old
    }
    $script:LastNativeExit = $code
    if ($code -ne 0 -and -not $AllowFail) {
        throw "'$File $($Arguments -join ' ')' failed with exit code $code"
    }
    return , @($out | ForEach-Object { [string]$_ })
}

function Invoke-Git([string[]]$Arguments, [switch]$AllowFail) {
    return Invoke-Native -File 'git' -Arguments (@('-c', 'core.quotepath=off') + $Arguments) -AllowFail:$AllowFail
}

# Split values given as "a,b" (powershell -File passes arrays as one string).
function Split-List([string[]]$Values) {
    $result = @()
    foreach ($v in @($Values)) {
        if ($null -eq $v) { continue }
        foreach ($p in ($v -split ',')) {
            $t = $p.Trim()
            if ($t) { $result += $t }
        }
    }
    return , $result
}

# Glob to regex. "dir/" = everything under dir. A plain name = that file or folder.
# "**/" = any number of folders, "**" = anything, "*" = anything in one folder, "?" = one character.
function Convert-GlobToRegex([string]$Glob) {
    $g = $Glob.Trim().Replace('\', '/')
    if ($g.StartsWith('./')) { $g = $g.Substring(2) }
    if ($g.EndsWith('/')) { $g = $g + '**' }
    $hasWildcard = $g.IndexOfAny([char[]]'*?') -ge 0
    $sb = New-Object System.Text.StringBuilder
    $i = 0
    while ($i -lt $g.Length) {
        $c = $g[$i]
        if ($c -eq '*') {
            if ($i + 1 -lt $g.Length -and $g[$i + 1] -eq '*') {
                if ($i + 2 -lt $g.Length -and $g[$i + 2] -eq '/') { [void]$sb.Append('(?:.*/)?'); $i += 3 }
                else { [void]$sb.Append('.*'); $i += 2 }
            } else { [void]$sb.Append('[^/]*'); $i += 1 }
        } elseif ($c -eq '?') { [void]$sb.Append('[^/]'); $i += 1 }
        else { [void]$sb.Append([regex]::Escape([string]$c)); $i += 1 }
    }
    if ($hasWildcard) { return '^' + $sb.ToString() + '$' }
    return '^' + $sb.ToString() + '(?:/.*)?$'
}

function Test-PathMatch([string]$Path, [string[]]$Globs) {
    foreach ($g in @($Globs)) {
        if (-not $g) { continue }
        if ($Path -match (Convert-GlobToRegex $g)) { return $true }
    }
    return $false
}

function New-Check([string]$Name) {
    return [ordered]@{ name = $Name; result = 'pass'; details = @(); findings = @() }
}

# A finding is a problem tied to a path. Exceptions can turn it into a warning.
function Add-Finding($Check, [string]$Path, [string]$Message) {
    $Check.findings += , ([ordered]@{ path = $Path; message = $Message })
}

# ---------------------------------------------------------------- setup
$startedAt = (Get-Date).ToUniversalTime()

$top = Invoke-Git @('rev-parse', '--show-toplevel') -AllowFail
if ($script:LastNativeExit -ne 0 -or -not $top) { Exit-Usage 'not inside a git repository' }
Set-Location -LiteralPath $top[0]

$configPath = 'scripts/gate.config.json'
if (-not (Test-Path -LiteralPath $configPath)) { Exit-Usage "missing $configPath" }
$config = Get-Content -LiteralPath $configPath -Raw -Encoding UTF8 | ConvertFrom-Json

if (-not $Actor) { $Actor = $env:GATE_ACTOR }
if (-not $Actor) { $Actor = 'agent' }
$Actor = $Actor.ToLowerInvariant()
if ($Actor -ne 'agent' -and $Actor -ne 'human') { Exit-Usage "-Actor must be 'agent' or 'human', not '$Actor'" }
if (-not $Base) { $Base = [string]$config.base }

$allowed = Split-List $AllowedPaths
$testProjects = Split-List $TestProject
if ($testProjects.Count -eq 0) { $testProjects = @($config.defaultTestProjects) }
$testPaths = @($config.testPaths)
$protectedPaths = @($config.protectedPaths)

$baseSha = Invoke-Git @('rev-parse', '--verify', '--quiet', "$Base^{commit}") -AllowFail
if ($script:LastNativeExit -ne 0 -or -not $baseSha) { Exit-Usage "base ref '$Base' not found (try: git fetch origin)" }
$baseSha = $baseSha[0]
$head = (Invoke-Git @('rev-parse', 'HEAD'))[0]
$mergeBase = Invoke-Git @('merge-base', $baseSha, $head) -AllowFail
if ($script:LastNativeExit -ne 0 -or -not $mergeBase) { Exit-Usage "no merge base between '$Base' and HEAD" }
$mergeBase = $mergeBase[0]
$branch = (Invoke-Git @('rev-parse', '--abbrev-ref', 'HEAD'))[0]
$treeClean = @(@(Invoke-Git @('status', '--porcelain', '--untracked-files=no')) | Where-Object { $_ }).Count -eq 0

$outDir = Join-Path 'artifacts/gate' $head
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

# Changed files: status, path, and old path for renames.
$changes = @()
foreach ($line in (Invoke-Git @('diff', '--name-status', '-M', '--no-color', $mergeBase, $head))) {
    if (-not $line) { continue }
    $parts = $line -split "`t"
    $status = $parts[0].Substring(0, 1)
    if ($status -eq 'R' -or $status -eq 'C') {
        $changes += , ([ordered]@{ status = $status; path = $parts[2]; oldPath = $parts[1] })
    } else {
        $changes += , ([ordered]@{ status = $status; path = $parts[1]; oldPath = $null })
    }
}
# Every path touched, including the old side of a rename.
$touched = @()
foreach ($c in $changes) {
    $touched += $c.path
    if ($c.oldPath -and $c.status -eq 'R') { $touched += $c.oldPath }
}
$touched = @($touched | Select-Object -Unique)

# Added lines with file and line number, from one unified diff.
function Get-AddedLines([string[]]$Paths) {
    $gitArgs = @('diff', '-U0', '-M', '--no-color', '--no-ext-diff', $mergeBase, $head)
    if ($Paths) { $gitArgs += '--'; $gitArgs += $Paths }
    $result = @()
    $file = $null
    $lineNo = 0
    foreach ($l in (Invoke-Git $gitArgs)) {
        if ($l.StartsWith('+++ ')) {
            if ($l -eq '+++ /dev/null') { $file = $null } else { $file = $l.Substring(6) }
            continue
        }
        if ($l.StartsWith('--- ')) { continue }
        if ($l -match '^@@ -\d+(?:,\d+)? \+(\d+)(?:,\d+)? @@') { $lineNo = [int]$Matches[1]; continue }
        if ($file -and $l.StartsWith('+')) {
            $result += , ([ordered]@{ file = $file; line = $lineNo; text = $l.Substring(1) })
            $lineNo++
        }
    }
    return , $result
}

# ---------------------------------------------------------------- exceptions
$exceptionsApplied = @()
$warnings = @()
$validExceptions = @()
$today = $startedAt.Date
$maxDays = 90
if ($config.PSObject.Properties['maxExceptionDays']) { $maxDays = [int]$config.maxExceptionDays }
$exceptionsPath = [string]$config.exceptionsFile
if ($exceptionsPath -and (Test-Path -LiteralPath $exceptionsPath)) {
    $exData = Get-Content -LiteralPath $exceptionsPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $list = @()
    if ($exData -and $exData.PSObject.Properties['exceptions']) { $list = @($exData.exceptions) }
    foreach ($e in $list) {
        $missing = @()
        foreach ($f in @('check', 'path', 'reason', 'expires', 'addedBy')) {
            if (-not $e.PSObject.Properties[$f] -or -not ([string]$e.$f).Trim()) { $missing += $f }
        }
        $label = "exception (check=$([string]$e.check), path=$([string]$e.path))"
        if ($missing.Count -gt 0) { $warnings += "$label ignored: missing $($missing -join ', ')"; continue }
        $exp = [datetime]::MinValue
        $ok = [datetime]::TryParseExact([string]$e.expires, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref]$exp)
        if (-not $ok) { $warnings += "$label ignored: expires '$($e.expires)' is not YYYY-MM-DD"; continue }
        if ($exp -le $today) { $warnings += "$label ignored: expired on $($e.expires)"; continue }
        if ($exp -gt $today.AddDays($maxDays)) { $warnings += "$label ignored: expires more than $maxDays days ahead"; continue }
        $validExceptions += $e
    }
}

# Turn findings into the check result. Findings covered by a valid exception become warnings.
function Complete-Check($Check, [string]$FailLevel) {
    $remaining = 0
    $excepted = 0
    foreach ($f in @($Check.findings)) {
        $hit = $null
        if ($FailLevel -eq 'fail' -and $f.path) {
            foreach ($e in $validExceptions) {
                if ($e.check -eq $Check.name -and (Test-PathMatch $f.path @([string]$e.path))) { $hit = $e; break }
            }
        }
        if ($hit) {
            $excepted++
            $script:exceptionsApplied += , ([ordered]@{ check = $Check.name; path = $f.path; reason = [string]$hit.reason; expires = [string]$hit.expires; addedBy = [string]$hit.addedBy })
            $Check.details += "excepted: $($f.path): $($f.message) (reason: $($hit.reason), expires $($hit.expires))"
        } else {
            $remaining++
            $Check.details += "$($f.path): $($f.message)"
        }
    }
    if ($remaining -gt 0) { $Check.result = $FailLevel }
    elseif ($excepted -gt 0 -and $Check.result -eq 'pass') { $Check.result = 'warn' }
}

$checks = @()

# ---------------------------------------------------------------- 1 real-work
$c = New-Check 'real-work'
$count = [int](Invoke-Git @('rev-list', '--count', "$mergeBase..$head"))[0]
if ($count -lt 1) { $c.result = 'fail'; $c.details += 'no commits after the merge base' }
else { $c.details += "$count commit(s), $($changes.Count) file(s) changed" }
$checks += $c

# ---------------------------------------------------------------- 2 allowed-paths
$c = New-Check 'allowed-paths'
if ($allowed.Count -eq 0) {
    if ($Actor -eq 'agent') { $c.result = 'fail' } else { $c.result = 'warn' }
    $c.details += 'no -AllowedPaths given'
} else {
    foreach ($p in $touched) {
        if (-not (Test-PathMatch $p $allowed)) { Add-Finding $c $p 'outside the allowed paths' }
    }
    Complete-Check $c 'fail'
    if ($c.result -eq 'pass') { $c.details += "all $($touched.Count) path(s) inside: $($allowed -join ', ')" }
}
$checks += $c

# ---------------------------------------------------------------- 3 weakened-tests
$c = New-Check 'weakened-tests'
$attrRegex = '\[\s*(?:[\w\.]+\s*,\s*)*(Fact|Theory|TestMethod|DataTestMethod|DataRow|InlineData|MemberData|ClassData|Test|TestCase|TestCaseSource)\b'
$assertRegex = '\bAssert\.\w+|\.Should\w*\(|\bVerify\w*\(|\bexpect\('
$skipRegex = '\bSkip\s*=|\[\s*(?:[\w\.]+\s*,\s*)*Ignore\b|\bAssert\.(?:Ignore|Inconclusive|Skip\w*)\b|\b(?:test|it|describe)\.skip\(|\bTest\.Skip'
$commentedAssertRegex = '^\s*(?://|/\*|\*|#)+.*(?:\bAssert\.\w+|\.Should\w*\(|\bexpect\()'
$testChanges = @($changes | Where-Object { (Test-PathMatch $_.path $testPaths) -or ($_.oldPath -and (Test-PathMatch $_.oldPath $testPaths)) })
foreach ($tc in $testChanges) {
    if ($tc.status -eq 'D') { Add-Finding $c $tc.path 'test file deleted'; continue }
    $paths = @($tc.path)
    if ($tc.oldPath) { $paths += $tc.oldPath }
    $diff = Invoke-Git (@('diff', '-U0', '-M', '--no-color', '--no-ext-diff', $mergeBase, $head, '--') + $paths)
    $attrAdd = 0; $attrDel = 0; $asAdd = 0; $asDel = 0
    foreach ($l in $diff) {
        if ($l.StartsWith('+++') -or $l.StartsWith('---')) { continue }
        if ($l.StartsWith('+')) {
            $t = $l.Substring(1)
            if ($t -match $commentedAssertRegex) { Add-Finding $c $tc.path "commented-out assertion added: $($t.Trim())"; continue }
            if ($t -match $skipRegex) { Add-Finding $c $tc.path "skip or ignore added: $($t.Trim())" }
            $attrAdd += ([regex]::Matches($t, $attrRegex)).Count
            $asAdd += ([regex]::Matches($t, $assertRegex)).Count
        } elseif ($l.StartsWith('-')) {
            $t = $l.Substring(1)
            if ($t -match $commentedAssertRegex) { continue }
            $attrDel += ([regex]::Matches($t, $attrRegex)).Count
            $asDel += ([regex]::Matches($t, $assertRegex)).Count
        }
    }
    if ($attrDel -gt $attrAdd) { Add-Finding $c $tc.path "loses test attributes (-$attrDel +$attrAdd)" }
    if ($asDel -gt $asAdd) { Add-Finding $c $tc.path "loses assertions (-$asDel +$asAdd)" }
}
Complete-Check $c 'fail'
if ($c.result -eq 'pass') { $c.details += "$($testChanges.Count) test file(s) changed, none weakened" }
$checks += $c

# ---------------------------------------------------------------- 4 protected-files
$c = New-Check 'protected-files'
foreach ($p in $touched) {
    if (Test-PathMatch $p $protectedPaths) { Add-Finding $c $p 'protected path (human-only, rule R4)' }
}
if ($Actor -eq 'agent') { Complete-Check $c 'fail' } else { Complete-Check $c 'warn' }
if ($c.result -eq 'pass') { $c.details += 'no protected path changed' }
$checks += $c

# ---------------------------------------------------------------- 5 frozen-contracts
$c = New-Check 'frozen-contracts'
$frozenFile = [string]$config.frozenContractsFile
# Read the list as it was at the merge base, so a change cannot unfreeze itself.
$frozenText = Invoke-Git @('show', "${mergeBase}:$frozenFile") -AllowFail
if ($script:LastNativeExit -ne 0) {
    if (Test-Path -LiteralPath $frozenFile) { $frozenText = Get-Content -LiteralPath $frozenFile -Encoding UTF8 } else { $frozenText = @() }
}
$frozen = @()
foreach ($l in $frozenText) {
    if ($l -match '^\s*-\s+`([^`]+)`\s*:\s*(.+)$') { $frozen += , ([ordered]@{ glob = $Matches[1]; reason = $Matches[2].Trim() }) }
}
foreach ($ch in $changes) {
    if ($ch.status -eq 'A' -or $ch.status -eq 'C') { continue }
    $p = $ch.path
    if ($ch.status -eq 'R') { $p = $ch.oldPath }
    foreach ($fz in $frozen) {
        if (Test-PathMatch $p @($fz.glob)) {
            $verb = @{ M = 'modified'; D = 'deleted'; R = 'renamed'; T = 'type changed' }[$ch.status]
            if (-not $verb) { $verb = 'changed' }
            Add-Finding $c $p "frozen contract $verb ($($fz.reason))"
            break
        }
    }
}
if ($ChangeRequest -and $c.findings.Count -gt 0) {
    foreach ($f in $c.findings) { $c.details += "$($f.path): $($f.message), change request: $ChangeRequest" }
    $c.findings = @()
    $c.result = 'warn'
} else {
    Complete-Check $c 'fail'
}
if ($c.result -eq 'pass') { $c.details += "$($frozen.Count) frozen pattern(s), none touched" }
$checks += $c

# ---------------------------------------------------------------- 6 secrets
$c = New-Check 'secrets'
$secretRules = @(
    @{ name = 'GitHub token'; re = '\b(?:gh[pousr]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9_]{22,})' },
    @{ name = 'Anthropic key'; re = '\bsk-ant-[A-Za-z0-9_\-]{20,}' },
    @{ name = 'AWS access key'; re = '\b(?:AKIA|ASIA)[0-9A-Z]{16}\b' },
    @{ name = 'Slack token'; re = '\bxox[abposr]-[A-Za-z0-9\-]{10,}|hooks\.slack\.com/services/T[A-Za-z0-9_]+/B[A-Za-z0-9_]+/[A-Za-z0-9_]+' },
    @{ name = 'private key'; re = '-----BEGIN (?:[A-Z]+ )*PRIVATE KEY-----' },
    @{ name = 'hard-coded secret'; re = '(?i)\b(?:password|passwd|pwd|secret|client_?secret|api_?key|access_?token|auth_?token|token)\b["'']?\s*[:=]\s*["'']([^"''\s]{8,})["'']' }
)
$placeholder = '(?i)^\$|^\{|^<|^%|example|placeholder|changeme|dummy|xxxx|your[_-]|\*\*\*'
$scanned = 0
foreach ($a in (Get-AddedLines @())) {
    $scanned++
    foreach ($r in $secretRules) {
        $m = [regex]::Match($a.text, $r.re)
        if (-not $m.Success) { continue }
        if ($r.name -eq 'hard-coded secret' -and $m.Groups[1].Value -match $placeholder) { continue }
        Add-Finding $c "$($a.file):$($a.line)" "looks like a $($r.name) (value not shown)"
        break
    }
}
Complete-Check $c 'fail'
if ($c.result -eq 'pass') { $c.details += "$scanned added line(s) scanned" }
$checks += $c

# ---------------------------------------------------------------- 7 build-and-tests
$c = New-Check 'build-and-tests'
$testsRun = $false
if ($SkipTests) {
    $c.result = 'skipped'
    $c.details += 'skipped with -SkipTests'
} elseif ($testProjects.Count -eq 0) {
    $c.result = 'fail'
    $c.details += 'no test projects given or configured'
} else {
    $allOk = $true
    foreach ($proj in $testProjects) {
        if (-not (Test-Path -LiteralPath $proj)) { $allOk = $false; $c.details += "${proj}: not found"; continue }
        $log = Join-Path $outDir ("test-" + [IO.Path]::GetFileNameWithoutExtension($proj) + ".log")
        Write-Host "gate: dotnet test --project $proj ..."
        $out = Invoke-Native -File 'dotnet' -Arguments @('test', '--project', $proj, '-p:TreatWarningsAsErrors=true') -AllowFail
        $code = $script:LastNativeExit
        [IO.File]::WriteAllText((Join-Path (Get-Location) $log), (($out -join "`n") + "`n"), $Utf8NoBom)
        $summaryLine = @($out | Where-Object { $_ -match '^\s*(total|succeeded|failed|skipped):' }) -join ' '
        $summaryLine = ($summaryLine -replace '\s+', ' ').Trim()
        if ($code -eq 0) { $c.details += "${proj}: passed $summaryLine (log: $log)" }
        else { $allOk = $false; $c.details += "${proj}: FAILED exit $code $summaryLine (log: $log)" }
    }
    $testsRun = $allOk
    if (-not $allOk) { $c.result = 'fail' }
}
$checks += $c

# ---------------------------------------------------------------- report
$failed = @($checks | Where-Object { $_.result -eq 'fail' })
$verdict = 'pass'
if ($failed.Count -gt 0) { $verdict = 'fail' }
foreach ($ch in $checks) {
    if ($ch.result -eq 'warn') { foreach ($d in $ch.details) { $warnings += "$($ch.name): $d" } }
}
$endedAt = (Get-Date).ToUniversalTime()
$short = $head.Substring(0, 7)
if ($SkipTests) { $testsText = 'tests: skipped' }
elseif ($testsRun) { $testsText = "tests: $($testProjects.Count) projects" }
else { $testsText = 'tests: failed' }
$summaryRel = "artifacts/gate/$head/summary.json"
$gateLine = "gate: $($verdict.ToUpperInvariant()) | $short | actor=$Actor | $testsText | $summaryRel"
if ($ChangeRequest) { $gateLine += " | change-request=$ChangeRequest" }

$summary = [ordered]@{
    verdict           = $verdict
    actor             = $Actor
    commit            = $head
    branch            = $branch
    base              = $Base
    baseSha           = $baseSha
    mergeBase         = $mergeBase
    treeClean         = $treeClean
    testsRun          = $testsRun
    testProjects      = @($testProjects)
    allowedPaths      = @($allowed)
    changeRequest     = $ChangeRequest
    startedAt         = $startedAt.ToString('yyyy-MM-ddTHH:mm:ssZ')
    endedAt           = $endedAt.ToString('yyyy-MM-ddTHH:mm:ssZ')
    checks            = @($checks | ForEach-Object { [ordered]@{ name = $_.name; result = $_.result; details = @($_.details) } })
    exceptionsApplied = @($exceptionsApplied)
    warnings          = @($warnings)
    gateLine          = $gateLine
}
$json = $summary | ConvertTo-Json -Depth 8
[IO.File]::WriteAllText((Join-Path (Get-Location) $summaryRel), $json + "`n", $Utf8NoBom)

Write-Host ''
Write-Host ('{0,-18} {1,-8} {2}' -f 'CHECK', 'RESULT', 'DETAILS')
foreach ($ch in $checks) {
    $first = $true
    $details = @($ch.details)
    if ($details.Count -eq 0) { $details = @('') }
    foreach ($d in $details) {
        if ($first) { Write-Host ('{0,-18} {1,-8} {2}' -f $ch.name, $ch.result.ToUpperInvariant(), $d); $first = $false }
        else { Write-Host ('{0,-18} {1,-8} {2}' -f '', '', $d) }
    }
}
foreach ($w in $warnings) { Write-Host "warning: $w" }
Write-Host ''
Write-Host $gateLine

if ($verdict -eq 'pass') { exit 0 }
exit 1
