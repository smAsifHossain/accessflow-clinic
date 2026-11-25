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
& $postgresControl -D $dataDirectory -l $postgresLog -w start | Out-Host
