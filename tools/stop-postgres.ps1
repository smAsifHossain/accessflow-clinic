[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$runtimeDirectory = Join-Path $repositoryRoot ".tools\postgresql"
$dataDirectory = Join-Path $repositoryRoot ".tools\postgres-data"
$postgresControl = Join-Path $runtimeDirectory "bin\pg_ctl.exe"

if (-not (Test-Path $postgresControl)) {
    Write-Host "PostgreSQL is not bootstrapped."
    exit 0
}

& $postgresControl --pgdata=$dataDirectory status *> $null
if ($LASTEXITCODE -ne 0) {
    Write-Host "PostgreSQL is already stopped."
    exit 0
}

& $postgresControl -D $dataDirectory -m fast -w stop | Out-Host
