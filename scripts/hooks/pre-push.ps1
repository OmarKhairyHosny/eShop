<#
.SYNOPSIS
  Logic for the git pre-push hook (see scripts/hooks/pre-push and scripts/README.md).

.DESCRIPTION
  Reads "<local ref> <local sha> <remote ref> <remote sha>" lines from stdin.
  - A push to refs/heads/main or refs/heads/master is always blocked.
  - Otherwise the push is allowed when artifacts/gate/<sha>/summary.json says
    verdict pass, testsRun true and treeClean true; if not, the gate runs now
    as -Actor human and the push is allowed only if it passes.
  - Bypass: set GATE_BYPASS_PREPUSH to a reason. It is logged to artifacts/gate/bypass.log.
  Exit 0 allows the push, any other exit code blocks it.
#>
param(
    [string]$RemoteName,
    [string]$RemoteUrl
)

$ErrorActionPreference = 'Stop'
$Utf8NoBom = New-Object System.Text.UTF8Encoding $false
$zero = '0000000000000000000000000000000000000000'

function Write-Block([string]$Message) {
    [Console]::Error.WriteLine("pre-push: BLOCKED: $Message")
}

$top = & git rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0) { Write-Block 'not inside a git repository'; exit 1 }
Set-Location -LiteralPath $top

$lines = @([Console]::In.ReadToEnd() -split "`r?`n" | Where-Object { $_.Trim() })
if ($lines.Count -eq 0) { exit 0 }

$bypass = $env:GATE_BYPASS_PREPUSH
$blocked = $false

foreach ($line in $lines) {
    $f = $line.Trim() -split '\s+'
    if ($f.Count -lt 4) { Write-Block "cannot read the push line '$line'"; $blocked = $true; continue }
    $localRef = $f[0]; $localSha = $f[1]; $remoteRef = $f[2]

    if ($remoteRef -eq 'refs/heads/main' -or $remoteRef -eq 'refs/heads/master') {
        Write-Block "pushing to $remoteRef is not allowed. Push a branch and open a pull request."
        $blocked = $true
        continue
    }
    if ($localSha -eq $zero) {
        Write-Host "pre-push: deleting remote $remoteRef (no commit to check)"
        continue
    }

    if ($bypass) {
        $stamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
        Write-Host ''
        Write-Host '!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!'
        Write-Host "!!! GATE BYPASSED for $localSha -> $remoteRef"
        Write-Host "!!! reason: $bypass"
        Write-Host '!!! this is logged in artifacts/gate/bypass.log'
        Write-Host '!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!'
        Write-Host ''
        New-Item -ItemType Directory -Force -Path 'artifacts/gate' | Out-Null
        $logPath = Join-Path (Get-Location) 'artifacts/gate/bypass.log'
        [IO.File]::AppendAllText($logPath, "$stamp`t$localSha`t$remoteRef`t$RemoteName`t$bypass`n", $Utf8NoBom)
        continue
    }

    $summaryPath = "artifacts/gate/$localSha/summary.json"
    if (Test-Path -LiteralPath $summaryPath) {
        try {
            $s = Get-Content -LiteralPath $summaryPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($s.verdict -eq 'pass' -and $s.testsRun -eq $true -and $s.treeClean -eq $true -and $s.commit -eq $localSha) {
                Write-Host "pre-push: gate passed earlier for $($localSha.Substring(0, 7)) ($($s.gateLine))"
                continue
            }
            Write-Host "pre-push: earlier gate result for $($localSha.Substring(0, 7)) is not a clean pass with tests"
        } catch {
            Write-Host "pre-push: cannot read $summaryPath; running the gate now"
        }
    }

    $head = & git rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $head -ne $localSha) {
        Write-Block "$localRef ($($localSha.Substring(0, 7))) is not the checked-out commit and has no passing gate result. Check it out and run scripts/gate.ps1 first."
        $blocked = $true
        continue
    }

    $gate = Join-Path $top 'scripts/gate.ps1'
    $ps = 'powershell'
    if (Get-Command pwsh -ErrorAction SilentlyContinue) { $ps = 'pwsh' }
    & $ps -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $gate -Actor human
    if ($LASTEXITCODE -ne 0) {
        Write-Block "the gate failed for $($localSha.Substring(0, 7)) (exit $LASTEXITCODE). Fix the problems above and push again."
        $blocked = $true
    }
}

if ($blocked) { exit 1 }
exit 0
