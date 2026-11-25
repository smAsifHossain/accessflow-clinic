[CmdletBinding()]
param(
    [switch]$NoBuild
)

$ErrorActionPreference = "Stop"
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$toolsDirectory = Join-Path $repositoryRoot ".tools"
$dotnet = Join-Path $toolsDirectory "dotnet\dotnet.exe"
$pidDirectory = Join-Path $toolsDirectory "local-pids"
$logDirectory = Join-Path $toolsDirectory "local-logs"

if (-not (Test-Path $dotnet)) {
    throw "The local .NET runtime is missing. Restore the repository runtime before starting AccessFlow."
}
if (-not (Test-Path (Join-Path $repositoryRoot "src\accessflow-web\node_modules\vite\bin\vite.js"))) {
    throw "Frontend dependencies are missing. Run pnpm --dir src/accessflow-web install first."
}

New-Item -ItemType Directory -Force -Path $pidDirectory, $logDirectory | Out-Null
& (Join-Path $PSScriptRoot "bootstrap-postgres.ps1")

$env:DOTNET_CLI_HOME = Join-Path $toolsDirectory "dotnet-home"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
$env:NUGET_PACKAGES = Join-Path $toolsDirectory "nuget-packages"
$env:ASPNETCORE_ENVIRONMENT = "Development"
$env:DOTNET_ENVIRONMENT = "Development"

$runningServices = @("inference", "api", "worker", "web") | Where-Object {
    $pidPath = Join-Path $pidDirectory "$_.pid"
    if (-not (Test-Path $pidPath)) { return $false }
    $trackedPid = [int](Get-Content -LiteralPath $pidPath -Raw)
    return $null -ne (Get-Process -Id $trackedPid -ErrorAction SilentlyContinue)
}

if (-not $NoBuild -and $runningServices.Count -gt 0) {
    Write-Host "Existing AccessFlow services detected; skipping the build to avoid locked output files. Run stop-local.ps1 before rebuilding."
} elseif (-not $NoBuild) {
    & $dotnet build (Join-Path $repositoryRoot "AccessFlow.slnx") -m:1 --no-restore
    if ($LASTEXITCODE -ne 0) { throw "The .NET build failed." }
    & (Get-Command pnpm.cmd -ErrorAction Stop).Source --dir (Join-Path $repositoryRoot "src\accessflow-web") run build
    if ($LASTEXITCODE -ne 0) { throw "The frontend build failed." }
}

function ConvertTo-ArgumentString {
    param([string[]]$Values)
    return ($Values | ForEach-Object {
        if ($_ -match '[\s"]') { '"' + $_.Replace('"', '\"') + '"' } else { $_ }
    }) -join ' '
}

function Start-AccessFlowProcess {
    param(
        [string]$Name,
        [string]$FilePath,
        [string[]]$Arguments,
        [string]$ProcessWorkingDirectory = $repositoryRoot
    )

    $pidPath = Join-Path $pidDirectory "$Name.pid"
    if (Test-Path $pidPath) {
        $existingPid = [int](Get-Content -LiteralPath $pidPath -Raw)
        if (Get-Process -Id $existingPid -ErrorAction SilentlyContinue) {
            Write-Host "$Name is already running (PID $existingPid)."
            return
        }
        Remove-Item -LiteralPath $pidPath -Force
    }

    $process = Start-Process `
        -FilePath $FilePath `
        -ArgumentList (ConvertTo-ArgumentString $Arguments) `
        -WorkingDirectory $ProcessWorkingDirectory `
        -RedirectStandardOutput (Join-Path $logDirectory "$Name.out.log") `
        -RedirectStandardError (Join-Path $logDirectory "$Name.err.log") `
        -WindowStyle Hidden `
        -PassThru
    Set-Content -LiteralPath $pidPath -Value $process.Id -NoNewline
    Write-Host "Started $Name (PID $($process.Id))."
}

$node = (Get-Command node.exe -ErrorAction Stop).Source
$vite = (Resolve-Path (Join-Path $repositoryRoot "src\accessflow-web\node_modules\vite\bin\vite.js")).Path

Start-AccessFlowProcess "inference" $dotnet @("run", "--project", "src/AccessFlow.ML.Inference", "--no-build", "--urls", "http://127.0.0.1:5200")
Start-AccessFlowProcess "api" $dotnet @("run", "--project", "src/AccessFlow.Api", "--no-build", "--urls", "http://127.0.0.1:5100")
Start-AccessFlowProcess "worker" $dotnet @("run", "--project", "src/AccessFlow.Worker", "--no-build")
Start-AccessFlowProcess `
    -Name "web" `
    -FilePath $node `
    -Arguments @($vite, "--host", "127.0.0.1", "--port", "5173", "--strictPort") `
    -ProcessWorkingDirectory (Join-Path $repositoryRoot "src\accessflow-web")

function Wait-ForPort {
    param([int]$Port, [string]$Name)
    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(45)
    while ([DateTimeOffset]::UtcNow -lt $deadline) {
        $client = [System.Net.Sockets.TcpClient]::new()
        try {
            if ($client.ConnectAsync("127.0.0.1", $Port).Wait(500) -and $client.Connected) {
                Write-Host "$Name is ready on port $Port."
                return
            }
        } catch {
            # The process may still be starting.
        } finally {
            $client.Dispose()
        }
        Start-Sleep -Milliseconds 300
    }
    throw "$Name did not become ready on port $Port. Check .tools\local-logs."
}

Wait-ForPort 54329 "PostgreSQL"
Wait-ForPort 5200 "ML inference"
Wait-ForPort 5100 "API"
Wait-ForPort 5173 "Web"
Write-Host "AccessFlow is ready at http://127.0.0.1:5173/"
