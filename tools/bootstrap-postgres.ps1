[CmdletBinding()]
param(
    [string]$Version = "17.12-1",
    [int]$Port = 54329
)

$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$toolsDirectory = Join-Path $repositoryRoot ".tools"
$runtimeDirectory = Join-Path $toolsDirectory "postgresql"
$dataDirectory = Join-Path $toolsDirectory "postgres-data"
$archivePath = Join-Path $toolsDirectory "postgresql-windows-x64.zip"
$passwordPath = Join-Path $toolsDirectory "postgres-password.txt"
$downloadUrl = "https://get.enterprisedb.com/postgresql/postgresql-$Version-windows-x64-binaries.zip"

New-Item -ItemType Directory -Force -Path $toolsDirectory | Out-Null

if (-not (Test-Path (Join-Path $runtimeDirectory "bin\postgres.exe"))) {
    Write-Host "Downloading PostgreSQL $Version portable binaries..."
    Invoke-WebRequest -Uri $downloadUrl -OutFile $archivePath
    $extractDirectory = Join-Path $toolsDirectory "postgres-extract"
    if (Test-Path $extractDirectory) {
        Remove-Item -LiteralPath $extractDirectory -Recurse -Force
    }
    Expand-Archive -LiteralPath $archivePath -DestinationPath $extractDirectory -Force
    Move-Item -LiteralPath (Join-Path $extractDirectory "pgsql") -Destination $runtimeDirectory
    Remove-Item -LiteralPath $extractDirectory -Recurse -Force
    Remove-Item -LiteralPath $archivePath -Force
}

if (-not (Test-Path (Join-Path $dataDirectory "PG_VERSION"))) {
    Set-Content -LiteralPath $passwordPath -Value "accessflow-local-only" -NoNewline
    & (Join-Path $runtimeDirectory "bin\initdb.exe") `
        --pgdata=$dataDirectory `
        --username=accessflow `
        --auth=scram-sha-256 `
        --pwfile=$passwordPath `
        --encoding=UTF8 | Out-Host
    Add-Content -LiteralPath (Join-Path $dataDirectory "postgresql.conf") -Value "`nport = $Port`nlisten_addresses = '127.0.0.1'`n"
}

$postgresControl = Join-Path $runtimeDirectory "bin\pg_ctl.exe"
$postgresLog = Join-Path $toolsDirectory "postgres.log"
& $postgresControl -D $dataDirectory status *> $null
if ($LASTEXITCODE -ne 0) {
    $startArguments = "-D `"$dataDirectory`" -l `"$postgresLog`" -w start"
    $startProcess = Start-Process `
        -FilePath $postgresControl `
        -ArgumentList $startArguments `
        -WindowStyle Hidden `
        -PassThru

    $ready = $false
    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(30)
    while ([DateTimeOffset]::UtcNow -lt $deadline) {
        & (Join-Path $runtimeDirectory "bin\pg_isready.exe") --host=127.0.0.1 --port=$Port *> $null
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
}

$env:PGPASSWORD = "accessflow-local-only"
$databaseExists = & (Join-Path $runtimeDirectory "bin\psql.exe") `
    --host=127.0.0.1 `
    --port=$Port `
    --username=accessflow `
    --dbname=postgres `
    --tuples-only `
    --no-align `
    --command="SELECT 1 FROM pg_database WHERE datname = 'accessflow';"
if (($databaseExists | Out-String).Trim() -ne "1") {
    & (Join-Path $runtimeDirectory "bin\createdb.exe") `
        --host=127.0.0.1 `
        --port=$Port `
        --username=accessflow `
        accessflow
}
Remove-Item Env:PGPASSWORD

Write-Host "PostgreSQL is ready on 127.0.0.1:$Port (database: accessflow, user: accessflow)."
