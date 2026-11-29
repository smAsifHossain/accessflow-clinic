[CmdletBinding()]
param(
    [switch]$KeepPostgres
)

$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$pidDirectory = Join-Path $repositoryRoot ".tools\local-pids"

foreach ($name in @("web", "worker", "api", "inference")) {
    $pidPath = Join-Path $pidDirectory "$name.pid"
    if (-not (Test-Path $pidPath)) { continue }

    $processId = [int](Get-Content -LiteralPath $pidPath -Raw)
    $process = Get-Process -Id $processId -ErrorAction SilentlyContinue
    if ($process) {
        Stop-Process -Id $processId
        $process.WaitForExit(10000) | Out-Null
        Write-Host "Stopped $name (PID $processId)."
    }
    Remove-Item -LiteralPath $pidPath -Force
}

if (-not $KeepPostgres) {
    & (Join-Path $PSScriptRoot "stop-postgres.ps1")
}
