<#
  VexaDeck - RAM measurement tool (Milestone M1).

  The Core (VexaDeck.exe --background) and Studio (VexaDeck.exe --studio) are
  separate processes. Scenarios:

    A  Studio open (Core + Studio + msedgewebview2)
    B  Studio closed (Core only)
    C  Studio closed + one paired phone connected (Core only)

  Reports Private Working Set using Win32_PerfRawData_PerfProc_Process, whose
  property names are culture independent.

  Examples:
    .\tools\measure-ram.ps1 -Scenario All
    .\tools\measure-ram.ps1 -Scenario B -Samples 5 -IntervalMs 2000
#>
[CmdletBinding()]
param(
    [ValidateSet('A', 'B', 'C', 'All')]
    [string]$Scenario = 'All',
    [string]$ExePath,
    [string]$DataDir,
    [int]$Samples = 5,
    [int]$IntervalMs = 2000,
    [string]$Label = ''
)

$ErrorActionPreference = 'Stop'

$repoRoot = (Get-Item (Join-Path $PSScriptRoot '..')).FullName
if (-not $ExePath) {
    $candidates = @(
        (Join-Path $repoRoot 'server\src\VexaDeck.Server\bin\Release\net10.0-windows10.0.19041.0\win-x64\publish\VexaDeck.exe'),
        (Join-Path $repoRoot 'server\src\VexaDeck.Server\bin\Debug\net10.0-windows10.0.19041.0\VexaDeck.exe')
    )
    $ExePath = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $ExePath -or -not (Test-Path $ExePath)) { throw "VexaDeck.exe not found. Build it or pass -ExePath." }
$ExePath = (Resolve-Path $ExePath).Path
if (-not $DataDir) { $DataDir = Join-Path $repoRoot '.measure-data' }
$DataDir = [System.IO.Path]::GetFullPath($DataDir)

if (-not ('VexaDeck.Measure.Native' -as [type])) {
    Add-Type -Namespace VexaDeck.Measure -Name Native -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool PostMessage(System.IntPtr hWnd, uint Msg, System.IntPtr wParam, System.IntPtr lParam);
'@
}

function Get-ProcessTree {
    $all = Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, Name -ErrorAction SilentlyContinue
    $map = @{}
    foreach ($p in $all) { $map[[int]$p.ProcessId] = $p }
    return $map
}

function Get-OwnedPids([int]$RootPid, $Map) {
    $owned = [System.Collections.Generic.HashSet[int]]::new()
    if (-not $Map.ContainsKey($RootPid)) { return $owned }
    [void]$owned.Add($RootPid)
    $queue = [System.Collections.Generic.Queue[int]]::new()
    $queue.Enqueue($RootPid)
    while ($queue.Count -gt 0) {
        $parent = $queue.Dequeue()
        foreach ($p in $Map.Values) {
            if ([int]$p.ParentProcessId -eq $parent) {
                if ($owned.Add([int]$p.ProcessId)) { $queue.Enqueue([int]$p.ProcessId) }
            }
        }
    }
    return $owned
}

function Get-WorkingSetPrivate([int[]]$Pids) {
    $perf = Get-CimInstance Win32_PerfRawData_PerfProc_Process -ErrorAction SilentlyContinue |
        Where-Object { $Pids -contains [int]$_.IDProcess }
    $perf | ForEach-Object {
        [pscustomobject]@{
            PID   = [int]$_.IDProcess
            Name  = ($_.Name -replace '#.*$', '')
            Bytes = [double]$_.WorkingSetPrivate
        }
    }
}

function Get-Snapshot([int]$CorePid, [int]$StudioPid) {
    $map = Get-ProcessTree
    $corePids = @(Get-OwnedPids -RootPid $CorePid -Map $map)
    $studioPids = if ($StudioPid -gt 0) { @(Get-OwnedPids -RootPid $StudioPid -Map $map) } else { @() }
    $allPids = @($corePids + $studioPids | Select-Object -Unique)
    $rows = @(Get-WorkingSetPrivate -Pids $allPids)
    $core = $rows | Where-Object { $corePids -contains $_.PID }
    $studio = $rows | Where-Object { $studioPids -contains $_.PID }
    $edge = $rows | Where-Object { $_.Name -eq 'msedgewebview2' }
    [pscustomobject]@{
        CoreMb    = [math]::Round((($core | Measure-Object Bytes -Sum).Sum) / 1MB, 1)
        StudioMb  = [math]::Round((($studio | Measure-Object Bytes -Sum).Sum) / 1MB, 1)
        EdgeCount = @($edge).Count
        EdgeMb    = [math]::Round((($edge | Measure-Object Bytes -Sum).Sum) / 1MB, 1)
        TotalMb   = [math]::Round(((($rows | Measure-Object Bytes -Sum).Sum) / 1MB), 1)
    }
}

function Wait-Health([int]$TimeoutSec = 45) {
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        try {
            $r = Invoke-RestMethod -Uri 'http://127.0.0.1:47802/api/health' -TimeoutSec 2
            if ($r.status -eq 'ok') { return $r }
        } catch { Start-Sleep -Milliseconds 400 }
    }
    throw 'VexaDeck Core did not become healthy on port 47802.'
}

function Wait-StudioWindow([int]$TimeoutSec = 20) {
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        $studio = Get-CimInstance Win32_Process -Filter "Name = 'VexaDeck.exe'" -ErrorAction SilentlyContinue |
            Where-Object { $_.CommandLine -match '--studio' } |
            Select-Object -First 1
        if ($studio) {
            $process = Get-Process -Id $studio.ProcessId -ErrorAction SilentlyContinue
            if ($process) {
                $process.Refresh()
                if ($process.MainWindowHandle -ne [IntPtr]::Zero) { return $process }
            }
        }
        Start-Sleep -Milliseconds 400
    }
    throw 'Studio window did not open.'
}

function Close-Studio($Process) {
    $Process.Refresh()
    $hwnd = $Process.MainWindowHandle
    if ($hwnd -eq [IntPtr]::Zero) { throw 'Studio window handle not found.' }
    [void][VexaDeck.Measure.Native]::PostMessage($hwnd, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) # WM_CLOSE
    $Process.WaitForExit(10000) | Out-Null
}

function Connect-Phone {
    $pairing = Invoke-RestMethod -Uri 'http://127.0.0.1:47802/api/admin/pairing' -TimeoutSec 5
    [System.Net.ServicePointManager]::ServerCertificateValidationCallback = { $true }
    $body = @{ code = $pairing.code; deviceName = 'measure-ram' } | ConvertTo-Json
    $pair = Invoke-RestMethod -Uri 'https://127.0.0.1:47800/api/pair' -Method Post -Body $body -ContentType 'application/json' -TimeoutSec 10

    $ws = [System.Net.WebSockets.ClientWebSocket]::new()
    $cts = [System.Threading.CancellationTokenSource]::new(20000)
    $ws.ConnectAsync([Uri]'ws://127.0.0.1:47801/ws', $cts.Token).Wait()
    $hello = @{ v = 1; t = 'hello'; d = @{ token = $pair.token; deviceName = 'measure-ram'; clientVersion = '1.0.0' } } | ConvertTo-Json -Compress
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($hello)
    $ws.SendAsync([System.ArraySegment[byte]]::new($bytes), [System.Net.WebSockets.WebSocketMessageType]::Text, $true, $cts.Token).Wait()

    $buf = New-Object byte[] 16384
    $ms = [System.IO.MemoryStream]::new()
    do {
        $seg = [System.ArraySegment[byte]]::new($buf)
        $res = $ws.ReceiveAsync($seg, $cts.Token).Result
        $ms.Write($buf, 0, $res.Count)
    } while (-not $res.EndOfMessage)
    $welcome = [System.Text.Encoding]::UTF8.GetString($ms.ToArray()) | ConvertFrom-Json
    if ($welcome.t -ne 'welcome') { throw "Unexpected first frame: $($welcome.t)" }
    return $ws
}

function Measure-Scenario([string]$Name, [int]$CorePid, [int]$StudioPid) {
    $snapshots = @()
    for ($i = 0; $i -lt $Samples; $i++) {
        $snapshots += Get-Snapshot -CorePid $CorePid -StudioPid $StudioPid
        if ($i -lt $Samples - 1) { Start-Sleep -Milliseconds $IntervalMs }
    }
    $avg = [pscustomobject]@{
        Scenario  = $Name
        CoreMb    = [math]::Round((($snapshots.CoreMb | Measure-Object -Average).Average), 1)
        StudioMb  = [math]::Round((($snapshots.StudioMb | Measure-Object -Average).Average), 1)
        EdgeCount = [math]::Round((($snapshots.EdgeCount | Measure-Object -Average).Average), 0)
        EdgeMb    = [math]::Round((($snapshots.EdgeMb | Measure-Object -Average).Average), 1)
        TotalMb   = [math]::Round((($snapshots.TotalMb | Measure-Object -Average).Average), 1)
        Samples   = $Samples
    }
    Write-Host ("  {0}: core {1} MB | studio {2} MB | webview2 {3} proc / {4} MB | total {5} MB" -f $Name, $avg.CoreMb, $avg.StudioMb, $avg.EdgeCount, $avg.EdgeMb, $avg.TotalMb)
    return $avg
}

# --- Main --------------------------------------------------------------------
$running = Get-CimInstance Win32_Process -Filter "Name = 'VexaDeck.exe'" -ErrorAction SilentlyContinue
if ($running) { throw "VexaDeck is already running (PID $($running[0].ProcessId)). Close it before measuring." }

Write-Host 'VexaDeck RAM measurement' -ForegroundColor Cyan
Write-Host "  exe      : $ExePath"
Write-Host "  data dir : $DataDir"
Write-Host "  samples  : $Samples x $IntervalMs ms"
Write-Host ''

New-Item -ItemType Directory -Force -Path $DataDir | Out-Null
$core = Start-Process -FilePath $ExePath -ArgumentList @('--background', '--data-dir', "`"$DataDir`"") -PassThru
$studio = $null
$ws = $null
$results = @()

try {
    $health = Wait-Health
    Write-Host "Core healthy (version $($health.version)), waiting for steady state..." -ForegroundColor DarkGray
    Start-Sleep -Seconds 4

    $wantA = $Scenario -in @('A', 'All')
    $wantB = $Scenario -in @('B', 'All')
    $wantC = $Scenario -in @('C', 'All')

    if ($wantA) {
        Write-Host 'Scenario A: Studio open'
        $studio = Start-Process -FilePath $ExePath -ArgumentList @('--studio', '--data-dir', "`"$DataDir`"") -PassThru
        $studio = Wait-StudioWindow
        Start-Sleep -Seconds 6
        $results += Measure-Scenario 'A (Studio abierto)' $core.Id $studio.Id
    }

    if ($wantB -or $wantC) {
        if ($studio) {
            Write-Host 'Closing Studio...'
            Close-Studio $studio
            Start-Sleep -Seconds 3
            $studio = $null
        }
        if ($wantB) { $results += Measure-Scenario 'B (Studio cerrado)' $core.Id 0 }
    }

    if ($wantC) {
        Write-Host 'Scenario C: Studio closed + paired phone connected'
        $ws = Connect-Phone
        Start-Sleep -Seconds 4
        $results += Measure-Scenario 'C (cerrada + celular)' $core.Id 0
    }

    $title = if ($Label) { $Label } else { 'Medición' }
    Write-Host ''
    Write-Host "### $title" -ForegroundColor Green
    Write-Host ''
    Write-Host '| Escenario | Core (MB) | Studio (MB) | msedgewebview2 (procesos) | msedgewebview2 (MB) | Total (MB) |'
    Write-Host '|---|---:|---:|---:|---:|---:|'
    foreach ($r in $results) {
        Write-Host ("| {0} | {1} | {2} | {3} | {4} | {5} |" -f $r.Scenario, $r.CoreMb, $r.StudioMb, $r.EdgeCount, $r.EdgeMb, $r.TotalMb)
    }
}
finally {
    if ($ws) { try { $ws.Dispose() } catch { } }
    if ($studio -and -not $studio.HasExited) {
        try { Close-Studio $studio } catch { try { $studio.Kill() } catch { } }
    }
    if ($core -and -not $core.HasExited) {
        Write-Host "`nStopping Core (PID $($core.Id))..." -ForegroundColor DarkGray
        try { $core.Kill(); $core.WaitForExit() } catch { }
    }
}
