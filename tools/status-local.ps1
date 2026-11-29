[CmdletBinding()]
param()

$services = [ordered]@{
    PostgreSQL = 54329
    API = 5100
    "ML inference" = 5200
    Web = 5173
}

foreach ($service in $services.GetEnumerator()) {
    $client = [System.Net.Sockets.TcpClient]::new()
    $ready = $false
    try {
        $ready = $client.ConnectAsync("127.0.0.1", $service.Value).Wait(750) -and $client.Connected
    } catch {
        $ready = $false
    } finally {
        $client.Dispose()
    }
    [pscustomobject]@{
        Service = $service.Key
        Port = $service.Value
        Status = if ($ready) { "Running" } else { "Stopped" }
    }
}

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$workerPidPath = Join-Path $repositoryRoot ".tools\local-pids\worker.pid"
$workerRunning = $false
if (Test-Path $workerPidPath) {
    $workerPid = [int](Get-Content -LiteralPath $workerPidPath -Raw)
    $workerRunning = $null -ne (Get-Process -Id $workerPid -ErrorAction SilentlyContinue)
}
[pscustomobject]@{
    Service = "Worker"
    Port = "—"
    Status = if ($workerRunning) { "Running" } else { "Stopped" }
}
