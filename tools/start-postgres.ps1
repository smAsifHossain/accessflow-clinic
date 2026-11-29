[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$runtimeDirectory = Join-Path $repositoryRoot ".tools\postgresql"
$dataDirectory = Join-Path $repositoryRoot ".tools\postgres-data"
$postgresControl = Join-Path $runtimeDirectory "bin\pg_ctl.exe"

if (-not (Test-Path $postgresControl)) {
    throw "PostgreSQL is not bootstrapped. Run .\tools\bootstrap-postgres.ps1 first."
}

& $postgresControl --pgdata=$dataDirectory status *> $null
if ($LASTEXITCODE -eq 0) {
    Write-Host "PostgreSQL is already running."
    exit 0
}

$postgresLog = Join-Path $repositoryRoot ".tools\postgres.log"
$startArguments = "-D `"$dataDirectory`" -l `"$postgresLog`" -w start"
$startProcess = Start-Process `
    -FilePath $postgresControl `
    -ArgumentList $startArguments `
    -WindowStyle Hidden `
    -PassThru

$ready = $false
$deadline = [DateTimeOffset]::UtcNow.AddSeconds(30)
while ([DateTimeOffset]::UtcNow -lt $deadline) {
    & (Join-Path $runtimeDirectory "bin\pg_isready.exe") --host=127.0.0.1 --port=54329 *> $null
    if ($LASTEXITCODE -eq 0) {
        $ready = $true
        break
    }
    if ($startProcess.HasExited -and $startProcess.ExitCode -ne 0) { break }
    Start-Sleep -Milliseconds 250
}
if (-not $ready) {
    throw "PostgreSQL failed to become ready. Check $postgresLog."
}
Write-Host "PostgreSQL started."
