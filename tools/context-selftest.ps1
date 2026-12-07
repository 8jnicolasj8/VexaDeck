#requires -Version 5.1
<#
  Autotest en vivo del contexto (E1 detección → E2 decisión → E3 envío → E4 celular).
  Corrélo en la PC que tiene el Core andando y el celular conectado:

      powershell -NoProfile -ExecutionPolicy Bypass -File tools\context-selftest.ps1

  - Prueba simulada: inyecta dos apps asignadas a botoneras distintas (separa E3/E4 de E1).
  - Prueba real: abre notepad y calc, los trae al frente y espera E1 → E4.
  - Asigna notepad/calc a botoneras solo durante la prueba y restaura la config al final.
  - Guarda la tabla en logs/selftest-<fecha>.txt para pegarla completa.
#>
param(
    [string]$Core = "http://127.0.0.1:47802",
    [int]$TimeoutSeconds = 12,
    [switch]$SkipReal,
    [switch]$NoPrompt
)

$ErrorActionPreference = 'Stop'
$log = New-Object System.Collections.Generic.List[string]

function Say([string]$text) {
    Write-Host $text
    $log.Add($text)
}

function Get-Live { return Invoke-RestMethod -Uri "$Core/api/admin/context/live" -TimeoutSec 5 }

Add-Type @"
using System;
using System.Runtime.InteropServices;
public class VexaForeground {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
"@

function Focus-Process($process) {
    if ($null -eq $process) { return $false }
    for ($i = 0; $i -lt 60; $i++) {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) { break }
        Start-Sleep -Milliseconds 100
    }
    if ($process.MainWindowHandle -eq [IntPtr]::Zero) { return $false }
    [VexaForeground]::ShowWindow($process.MainWindowHandle, 9) | Out-Null
    [VexaForeground]::SetForegroundWindow($process.MainWindowHandle) | Out-Null
    return $true
}

function Wait-Corr([string[]]$exeNames, [datetime]$since, [int]$timeoutMs) {
    $deadline = (Get-Date).AddMilliseconds($timeoutMs)
    while ((Get-Date) -lt $deadline) {
        try { $live = Get-Live } catch { Start-Sleep -Milliseconds 200; continue }
        $pattern = ($exeNames | ForEach-Object { [regex]::Escape($_) }) -join '|'
        $event = $live.events | Where-Object {
            $_.stage -eq 'E1 hook.event' -and
            $_.text -match "exe=($pattern)(\s|$)" -and
            ([datetime]$_.at) -ge $since
        } | Select-Object -Last 1
        if ($event) { return $event }
        Start-Sleep -Milliseconds 100
    }
    return $null
}

function Wait-Stage([string]$corr, [string]$stage, [int]$timeoutMs) {
    $deadline = (Get-Date).AddMilliseconds($timeoutMs)
    while ((Get-Date) -lt $deadline) {
        try { $live = Get-Live } catch { Start-Sleep -Milliseconds 200; continue }
        $event = $live.events | Where-Object { $_.corr -eq $corr -and $_.stage -eq $stage } | Select-Object -Last 1
        if ($event) { return $event }
        Start-Sleep -Milliseconds 100
    }
    return $null
}

function Invoke-Simulate([string]$process) {
    $body = ConvertTo-Json @{ process = $process } -Compress
    return Invoke-RestMethod -Method Post -Uri "$Core/api/admin/context/simulate" -ContentType 'application/json' -Body $body -TimeoutSec 5
}

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
Say "VexaDeck · autotest de contexto · $stamp"
Say "Core: $Core"

$results = [ordered]@{}
$details = [ordered]@{}

# ---------------------------------------------------------------- 1. enlaces
try {
    $health = Invoke-RestMethod -Uri "$Core/api/health" -TimeoutSec 5
    Say "Core OK · versión $($health.version) · epoch $((Get-Live).epoch)"
} catch {
    Say "FAIL · el Core no responde en $Core. Abrí VexaDeck primero."
    exit 1
}

$live = Get-Live
$phones = @($live.devices | Where-Object { $_.caps -contains 'context' })
if ($phones.Count -eq 0) {
    if (@($live.devices).Count -eq 0) {
        $details['E4'] = 'FAIL · no hay ningún celular conectado'
    } else {
        $details['E4'] = 'FAIL · el celular conectado es una versión vieja (no manda caps: context). Instalá el APK nuevo.'
    }
    Say "AVISO · $($details['E4'])"
} else {
    $phoneNames = @($phones | ForEach-Object { "$($_.deviceId) [$($_.clientVersion)]" } | Select-Object -First 3) -join ', '
    Say "Celular(es) con contexto atómico: $($phones.Count) — $phoneNames"
}

# ------------------------------------------------- 2. prueba simulada (E2–E4)
$config = Invoke-RestMethod -Uri "$Core/api/admin/config" -TimeoutSec 5
$originalConfig = $config | ConvertTo-Json -Depth 30

$assigned = @()
foreach ($rule in @($config.appMap)) {
    foreach ($process in @($rule.processes)) {
        if ($process -and $process -notmatch 'notepad|calc') {
            $assigned += [pscustomobject]@{ Process = $process; Board = $rule.boardId }
        }
    }
}
$simPairs = $assigned | Group-Object Board | ForEach-Object { $_.Group[0] } | Select-Object -First 2

$simOk = $true
$simDetail = @()
if ($simPairs.Count -lt 2) {
    $simOk = $false
    $simDetail += 'faltan dos apps asignadas a botoneras distintas'
} elseif ($phones.Count -eq 0) {
    $simOk = $false
    $simDetail += 'sin celular con caps context'
} else {
    foreach ($pair in $simPairs) {
        $started = Get-Date
        Invoke-Simulate $pair.Process | Out-Null
        $e1 = Wait-Corr @($pair.Process) $started ($TimeoutSeconds * 1000)
        if (-not $e1) { $simOk = $false; $simDetail += "$($pair.Process): sin evento E1"; continue }
        $e4 = Wait-Stage $e1.corr 'E4 ack' ($TimeoutSeconds * 1000)
        if (-not $e4) {
            $simOk = $false
            $simDetail += "$($pair.Process): sin ack (E4)"
        } else {
            $simDetail += "$($pair.Process) → $($pair.Board) · ack en $(( New-TimeSpan -Start $started -End (Get-Date) ).TotalMilliseconds.ToString('0')) ms"
        }
    }
}
$results['E2/E3/E4 simulada'] = if ($simOk) { 'PASS' } else { 'FAIL' }
Say "Simulada: $($results['E2/E3/E4 simulada']) · $($simDetail -join ' | ')"

# ----------------------------------------------------- 3. prueba real (E1–E4)
if ($SkipReal) {
    $results['E1 real'] = 'OMITIDA'
    $results['E4 real'] = 'OMITIDA'
} elseif ($phones.Count -eq 0) {
    $results['E1 real'] = 'FAIL'
    $results['E4 real'] = 'FAIL'
    $details['E1'] = 'sin celular conectado'
} else {
    $notepadExe = $null
    $notepadPath = (Get-Command notepad.exe -ErrorAction SilentlyContinue).Source
    if ($notepadPath) { $notepadExe = $notepadPath }

    $boards = @($config.boards)
    $boardA = if ($boards.Count -gt 0) { $boards[0].id } else { $config.defaultBoardId }
    $boardB = if ($boards.Count -gt 1) { $boards[1].id } else { $boardA }

    $appMap = @($config.appMap | Where-Object {
        ($_.processes -notcontains 'notepad.exe') -and ($_.processes -notcontains 'calc.exe') -and ($_.processes -notcontains 'calculatorapp.exe')
    })
    $appMap += @{ processes = @('notepad.exe'); boardId = $boardA }
    $appMap += @{ processes = @('calc.exe', 'calculatorapp.exe'); boardId = $boardB }
    $config.appMap = $appMap
    try {
        Invoke-RestMethod -Method Post -Uri "$Core/api/admin/config" -ContentType 'application/json' -Body ($config | ConvertTo-Json -Depth 30) -TimeoutSec 10 | Out-Null
    } catch {
        Say "AVISO · no pude asignar notepad/calc para la prueba real: $($_.Exception.Message)"
    }

    $notepad = $null
    $calc = $null
    $e1Times = @()
    $realAcks = @()
    try {
        if ($notepadExe) {
            $notepad = Start-Process -FilePath $notepadExe -PassThru
            if (Focus-Process $notepad) {
                $started = Get-Date
                $e1 = Wait-Corr @('notepad.exe') $started ($TimeoutSeconds * 1000)
                if ($e1) {
                    $e4 = Wait-Stage $e1.corr 'E4 ack' ($TimeoutSeconds * 1000)
                    $e1Times += "notepad $(( ([datetime]$e1.at) - $started ).TotalMilliseconds.ToString('0')) ms"
                    if ($e4 -and "$($e4.text)" -match 'applied=true') {
                        $realAcks += 'notepad'
                    } else {
                        $regularAck = @((Get-Live).devices | Where-Object { $_.lastAck -and $_.lastAck.applied }) 
                        $details['E4'] = 'notepad cambió en E1/E3 pero el celular no confirmó applied=true'
                    }
                } else {
                    $details['E1'] = 'notepad: 0 eventos en la ventana de espera (J1: hook sin bucle de mensajes o sondeo inactivo)'
                }
            } else {
                $details['E1'] = 'notepad no aceptó el primer plano (probá de nuevo sin otra ventana encima)'
            }
        } else {
            $details['E1'] = 'no encontré notepad.exe'
        }

        $calcPath = (Get-Command calc.exe -ErrorAction SilentlyContinue).Source
        if ($calcPath) {
            $calc = Start-Process -FilePath $calcPath -PassThru
            if (Focus-Process $calc) {
                $started = Get-Date
                $e1 = Wait-Corr @('calc.exe', 'calculatorapp.exe', 'calculator.exe') $started ($TimeoutSeconds * 1000)
                if ($e1) {
                    $e4 = Wait-Stage $e1.corr 'E4 ack' ($TimeoutSeconds * 1000)
                    $e1Times += "calc $(( ([datetime]$e1.at) - $started ).TotalMilliseconds.ToString('0')) ms"
                    if ($e4 -and "$($e4.text)" -match 'applied=true') { $realAcks += 'calc' }
                } else {
                    $details['E1'] = 'calc: 0 eventos en la ventana de espera'
                }
            }
        }
    } finally {
        foreach ($process in @($notepad, $calc)) {
            try { if ($process -and -not $process.HasExited) { $process.Kill() } } catch { }
        }
        try {
            Invoke-RestMethod -Method Post -Uri "$Core/api/admin/config" -ContentType 'application/json' -Body $originalConfig -TimeoutSec 10 | Out-Null
            Say 'Config restaurada.'
        } catch {
            Say "AVISO · no pude restaurar la config: $($_.Exception.Message)"
        }
    }

    $results['E1 real'] = if ($e1Times.Count -gt 0) { 'PASS' } else { 'FAIL' }
    $results['E4 real'] = if ($realAcks.Count -gt 0) { 'PASS' } else { 'FAIL' }
    Say "Real: E1 $($results['E1 real']) · E4 $($results['E4 real']) · $($e1Times -join ', ')"
    if ($details['E1']) { Say "  detalle E1: $($details['E1'])" }
}

# ------------------------------------------------------------- 4. confirmación
if (-not $NoPrompt -and $phones.Count -gt 0) {
    $answer = Read-Host '¿El celular cambió de botonera y modo en la prueba real? (s/n)'
    $results['Visto en el celular'] = if ($answer -match '^s') { 'PASS' } else { 'FAIL (mirar el panel del celular: Ajustes → Diagnóstico)' }
}

# ------------------------------------------------------------------ 5. tabla
Say ''
Say '================ RESULTADO ================'
foreach ($key in $results.Keys) {
    Say ("{0,-22} : {1}" -f $key, $results[$key])
}

$live = Get-Live
Say ''
Say "epoch $($live.epoch) · hook=$($live.watcher.hookInstalled) eventos=$($live.watcher.events) sondeo=$($live.watcher.pollFallback)"
foreach ($device in @($live.devices)) {
    Say "device $($device.deviceId) conn=$($device.connection) versión=$($device.clientVersion) caps=$($device.caps -join ',') cola=$($device.queue) descartes=$($device.droppedTelemetry)"
    if ($device.lastAck) {
        Say "  último ack: seq $($device.lastAck.seq) applied=$($device.lastAck.applied) epoch=$($device.lastAck.epoch) motivo=$($device.lastAck.reason)"
    }
}
Say "traza: $($live.tracePath)"

$logDir = Join-Path $PSScriptRoot '..\logs'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$logPath = Join-Path $logDir "selftest-$stamp.txt"
$log | Set-Content -Path $logPath -Encoding UTF8
Write-Host "Guardado en $logPath"
