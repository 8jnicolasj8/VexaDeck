# Diagnóstico del contexto — Ronda 2 (pipeline en vivo)

> Continúa `DIAGNOSTICO-CONTEXTO.md` (ronda 1). La ronda 1 demostró que **E2 (resolver) decide bien**. Esta ronda instrumenta y corrige **E1 (detección)**, **E3 (transporte)** y **E4 (cliente)**.
>
> **Estado de validación:** las pruebas automatizadas y la prueba de detección real en Windows se ejecutaron en esta máquina el 2026-12-07. **El autotest completo con el celular conectado NO se ejecutó** (no hay teléfono en este entorno): E3/E4 en el dispositivo siguen **sin validar** hasta que el usuario corra `tools/context-selftest.ps1`. Ver "Qué falta validar".

---

## 1. Qué se agregó (herramientas permanentes)

| Herramienta | Dónde | Qué muestra |
|---|---|---|
| `corrId` por cambio de ventana | `ContextTrace` | Una línea por etapa: `E1 hook.event`, `E1 normalized`, `E2 resolved`, `E3 enqueued`, `E3 sent`, `E4 ack`. Si falta una, ahí se cortó. |
| Anillo en memoria | `ContextTrace.Recent(30)` | Alimenta el panel sin leer el archivo. |
| `epoch` | `ContextService.Epoch`, `welcome`, `context.changed` | Identifica la sesión del Core; al cambiar, el celular reinicia `lastSeq` (J10). |
| `context.ack` | APK → Core | `{ seq, epoch, applied, boardId, modeId, reason? }` después de dibujar, o el motivo del descarte. |
| Simulador | `POST /api/admin/context/simulate` | Inyecta un proceso como si E1 lo hubiera visto. Separa detección de entrega. |
| Panel “Contexto en vivo” | Studio → Sistema | Timeline E1→E4, hook/sondeo, epoch, versión y `caps`, cola y descartes, botón **Simular app**. |
| Diagnóstico en el celular | Ajustes → Diagnóstico (5 toques en el chip de la PC) | Versión del APK y del Core, `caps`, `epoch`, `lastSeq`, último `context.changed`, último `ack`, anillo de 20 mensajes y el contexto que se está dibujando. |
| Autotest | `tools/context-selftest.ps1` | PASS/FAIL por etapa y `logs/selftest-<fecha>.txt`. |

Traza: `--trace-context` (o el interruptor de Studio) escribe `logs/context.trace.log`.

---

## 2. Hipótesis J1–J14: veredicto y evidencia

| # | Veredicto | Evidencia / línea |
|---|---|---|
| **J1** hook sin bucle de mensajes | **No en el Core, sí en el diseño** | El Core instala el hook en el hilo principal y `NativeTray.Run` bombea con `GetMessageW` (`NativeTray.cs:319`), así que los eventos sí llegaban. Igual el hook ahora tiene **su propio hilo con bucle** (`ForegroundWatcher.PumpMessages`), independiente de la bandeja y de Studio. Prueba real: `E1 hook.event ... exe=notepad.exe` llegó en <1 s. |
| **J2** delegado recolectado por GC | **No reproducible** | `_hookProc` era un campo de instancia de un objeto vivo. Se agregó además una raíz estática (`_rootedHookProc`). Prueba real: tras `GC.Collect()` + `WaitForPendingFinalizers`, el cambio a Paint siguió llegando. |
| **J3** sin respaldo por sondeo | **Sí, defecto real** | No existía sondeo. Ahora `ForegroundWatcher` sondea `GetForegroundWindow` cada 500 ms y marca `pollFallback` si el hook falta o lleva >5 s callado. Prueba real: con el hook desconectado (`DisableHook`), el cambio de ventana llegó por sondeo. |
| **J4** nombre de proceso no coincide | **Abierto en el dispositivo** | El panel muestra `exe=` de cada evento y el simulador permite probar el nombre exacto. Falta confirmar en la PC del usuario con la app real. |
| **J5** acceso denegado a procesos elevados | **Mitigado** | `E1 access.denied pid=… OpenProcess(…)=…` se escribe en la traza y en `watcher.lastError`; el estado no se pierde. |
| **J6** contador anti-replay fuera de orden | **No reproducible, ahora garantizado** | Antes el `n` ya se asignaba dentro del `SemaphoreSlim`, pero varios emisores async podían entrar al gate en orden arbitrario. Ahora hay **un único escritor por conexión** (`OutboundChannel` + `RunWriterAsync`) y el `n` se asigna en `SignedChannel.Wrap` justo antes del `SendAsync`. Test: 400 telemetrías + 100 `context.changed`, verificación HMAC estricta, 100/100 aceptados en orden. |
| **J7** la cola descarta mensajes de control | **No aplica al código anterior; garantizado ahora** | No existía cola por cliente (solo el flag `Sending` de telemetría). Con `OutboundChannel`, los control **nunca** se descartan; la telemetría se salta si ya hay una pendiente. Test: 2.ª telemetría descartada, 20/20 control encolados. |
| **J8** envío al dispositivo o socket equivocado | **Instrumentado; abierto** | Cada línea lleva `device=` y `conn=`; al autenticar se aborta la conexión anterior y se reemplaza la sesión. Falta verlo con el celular. |
| **J9** APK o Core viejos | **Sospecha principal del fallo reportado; abierto** | Un APK sin `caps:["context"]` recibe `board.changed`/`mode.changed` legacy. El panel ahora muestra la versión del APK, sus `caps` y un aviso rojo *“Hay N celular(es) con una versión vieja”*. El `hello2` manda `clientVersion` y `build`. |
| **J10** `seq` reiniciado y cliente descartando todo | **Sí, defecto real** | No existía `epoch`. Ahora el `welcome` trae `epoch`, el cliente lo adopta y reinicia `lastSeq`; un `context.changed` con otro `epoch` se acepta aunque el `seq` sea menor. Tests: C# (`RestartChangesTheEpochAndResetsTheSequence`) y Kotlin (`newEpochAcceptsALowerSequence`). |
| **J11** el deserializador ignora `context.changed` | **Contrato fijado; abierto en el dispositivo** | `protocol/vectors/context.changed.json`, `welcome.json` y `context.ack.json`; C# los serializa/compara y Kotlin los parsea con `ProtocolJson`. El celular registra en su anillo “tipo desconocido” o “error de parseo”. |
| **J12** el estado se actualiza pero la UI no lo lee | **Abierto** | El diagnóstico muestra el `ContextState` real (`Dibujando: board · mode`) junto al último `context.changed` recibido; si la UI no lo refleja, el panel lo delata. |
| **J13** `mode.set` sin respuesta | **Instrumentado** | Se traza `E2 mode.set device=… mode=…` y la respuesta `E2 resolved`/`E3 sent` con su `corr`. |
| **J14** configuración desactualizada en el celular | **Sí, corregido** | El reducer descarta `id desconocido`, manda `context.ack applied=false` con motivo y pide `resync`; los tests cubren botonera y modo inexistentes. |

---

## 3. Causa raíz

Lo único que se puede afirmar con evidencia de esta ronda:

1. **E2 estaba bien** (ronda 1) y **E1 funciona en el código nuevo** en esta máquina (hook + GC + sondeo, prueba real con Notepad/Paint).
2. **Defectos reales corregidos aunque no expliquen por sí solos el fallo visible:** `seq` sin `epoch` (J10) y ausencia de sondeo (J3).
3. **La hipótesis más probable del fallo en el dispositivo es J9**: el APK instalado no declaraba `caps:["context"]` y recibía los mensajes legacy, o era un Core anterior. No se puede confirmar sin la traza del celular; el panel de Studio ahora lo muestra explícitamente.

No se declara el fallo “arreglado”: la aceptación depende del autotest con el teléfono.

---

## 4. Cambios de código

- `ForegroundWatcher`: hilo propio con `GetMessage`/`DispatchMessage`, delegado con raíz estática, sondeo de 500 ms, contadores y errores de acceso, `DisableHook` para probar el respaldo.
- `OutboundChannel` (nuevo): un escritor por conexión, control nunca descartado, telemetría limitada a una pendiente, contadores de cola y descartes.
- `LocalServer`: sesiones con `ConnId`, versión, `caps`, `lastAck` y `lastContextCorr`; `welcome` y `context.changed` con `epoch`; `context.ack`; endpoints `/api/admin/context/live` y `/simulate`; traza E2/E3/E4.
- `ContextService`: `Epoch`, `Corr` en el snapshot, `Ack`.
- `ContextProtocol` (nuevo): contrato compartido de payload y ack.
- Android: `ContextReducer` con `epoch`, `id desconocido`, `error de parseo` y motivos de descarte; `VexaClient` manda `clientVersion`/`build`/`caps`, reinicia `lastSeq` en cada `welcome`, manda `context.ack` y pide `resync`; anillo de diagnóstico y panel en Ajustes (5 toques en el chip).
- Studio: tipos, API y tarjeta “Contexto en vivo”.
- `tools/context-selftest.ps1`.

---

## 5. Pruebas ejecutadas (2026-12-07, esta PC)

| Prueba | Resultado |
|---|---|
| `dotnet test` (32 tests) | 32/32 OK |
| `ForegroundDetectionTests` con `VEXADECK_LIVE_DETECTION=1` | OK: Notepad detectado por hook, Paint tras `GC.Collect()`, y cambio por sondeo con el hook desactivado |
| `./gradlew test` (Android) | OK, incluye reducer con `epoch`/id desconocido y vectores compartidos |
| `dotnet build -c Release` | 0 errores |
| `npm run build` (Studio) | OK |

**Lo que estas pruebas NO prueban:** que el celular reciba y dibuje el contexto. Eso requiere el autotest con el teléfono.

---

## 6. Qué falta validar (lo hace el usuario)

Con el Core nuevo y el **APK nuevo instalados**, el celular conectado y traza activada:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\context-selftest.ps1
```

Interpretación:

- **Simulada falla y real falla** → E3/E4: leer `E4 ack` (motivo) y la versión/`caps` del celular en el panel. Si el panel avisa “versión vieja”, reinstalar el APK del release.
- **Simulada pasa y real falla** → E1: revisar `E1 hook.event`, `source=`, `hookInstalled`, `pollFallback` y `access=` en la traza.
- **Las cuatro etapas en PASS** → correr los 5 pasos manuales de la sección 6 de `VEXADECK_FIX_CONTEXTO_Y_FUNCIONES.md`.

Pegar la tabla y `logs/selftest-*.txt` si algo falla.
