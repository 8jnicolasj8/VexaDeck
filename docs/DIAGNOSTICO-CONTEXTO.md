# Diagnóstico del contexto automático (app → botonera → modo)

Fecha: 2026-12-07 · Config de referencia: `%APPDATA%\VexaDeck\config.json` (v3, revisión 200).

## Qué se probó

1. **Lectura de la config real** (`boards[].modeId`, `modes[].deck.appBoards`, `boards[].match`).
2. **Replay del resolver viejo** con la secuencia `chrome.exe → code.exe → notepad.exe → chrome.exe`
   usando una copia de esa config. Resultado (test `DiagnoseRealConfigSequence`, ya retirado):
   ```
   chrome.exe: board global->chrome mode mode_normal->mode_normal events=[board.changed chrome]
   code.exe:   board chrome->vscode mode mode_normal->mode_creation events=[board.changed vscode | mode.changed mode_creation]
   notepad.exe: board vscode->creacion mode mode_creation->mode_creation events=[board.changed creacion]
   chrome.exe: board creacion->chrome mode mode_creation->mode_normal events=[board.changed chrome | mode.changed mode_normal]
   ```
   El servidor **sí** decidía bien en ese orden, pero lo hacía en **dos mensajes** y con estado **global**.
3. **Tests nuevos** de resolver + servicio de contexto (24 en verde en `VexaDeck.Tests`).
4. **Migración de la config real** en una copia temporal (`VEXADECK_REAL_CONFIG=...`): 18 reglas
   globales, 0 conflictos (detalle en `docs/MIGRACION-CONFLICTOS.md`).

## Hipótesis (sección 3 del documento)

| # | Resultado | Evidencia |
|---|---|---|
| H1 | **Parcial — no aplica desde el arreglo anterior, pero quedó un caso real** | `ProfileResolver.Resolve` ya recorría los `appBoards` de todos los modos. Sin embargo, la config real asigna `google chrome.exe` (no existe ese proceso), así que Chrome solo cambiaba por el `match` legado del tablero. El resolver nuevo usa un único `appMap` global. |
| H2 | **No** | `ForegroundWatcher` ya resolvía UWP (`ApplicationFrameHost`) y normalizaba a minúsculas con `.exe`. Faltaba descartar los ventanas transitorias del shell (taskbar, Alt-Tab, `StartMenuExperienceHost`). Se agregó con la clase de ventana (`GetClassName`). |
| H3 | **No** | `Board.modeId` viaja en `config.json`, en `welcome` y en los `config.updated`. |
| H4 | **Sí** | Cada cambio real emitía `board.changed` y, si el modo también cambiaba, `mode.changed` por separado (orden del replay). El celular podía dibujar dos transiciones y, si aplicaba el modo antes que la botonera, quedaba un instante con botonera vieja y modo nuevo. Ahora hay un solo `context.changed`. |
| H5 | **No** | La app nunca responde a `mode.changed` con `mode.set`. |
| H6 | **Sí, como riesgo** | `PinnedProfileId` no se liberaba al cambiar de config ni se ataba a la app; un candado olvidado bloqueaba todo cambio automático sin aviso. El pin ahora es por dispositivo y `board.pin(null)` lo suelta. |
| H7 | **Sí (causa estructural)** | El modo activo del `ProfileResolver` era **global**. `mode.set` de un celular reescribía el modo que veían todas las PCs y dispositivos, y `mode.preview` de Studio guardaba el modo en todos los dispositivos. Ahora cada dispositivo tiene su `activeModeId`, pin, candado y `seq`. |
| H8 | **Sí (causa estructural)** | Dos fuentes de verdad: el modo del resolver y el `activeModeId` guardado en el dispositivo, que quedaba viejo. `welcome` mezclaba ambos. Ahora `welcome.context` sale del mismo estado que decide los cambios. |
| H9 | **Sí, resuelto por la migración** | `mode.deck.appBoards` y `board.match` convivían como dos caminos de asignación. La migración v4 los vuelca a `appMap` y limpia ambos; además escribe `MIGRACION-CONFLICTOS.md` si una app quedó en dos botoneras. |
| H10 | **Sí** | `POST /api/admin/config` llamaba `ProfileResolver.Reevaluate()`, que solo re-sincronizaba el modo de la botonera actual; nunca re-resolvía la app en primer plano ni empujaba la botonera. Ahora `ContextService.Reevaluate()` recalcula todos los dispositivos y emite lo que cambió. |

## Causa raíz (resumen)

El contexto se decidía con **estado global + dos mensajes separados**. La botonera y el modo podían
llegar desfasados, el modo manual de un celular pisaba al resto, y una app asignada en un modo dejaba
de existir para los otros. La config real aportaba además una asignación muerta (`google chrome.exe`).

## Qué se cambió

- **Config v4**: `appMap` global (`{ processes, boardId }` por app) y `autoSwitch { enabled, fallback }`.
  Migración con backup (`config.bak.json`), reporte de conflictos y `Board.modeId` deducido cuando es único.
- **`ContextResolver`** puro: pin → candado manual → `appMap` → fallback (`keepMode` / `baseMode`),
  con normalización y lista de procesos/windows transitorios.
- **`ContextService`**: estado por dispositivo, `seq` monótono, candado manual atado a la app activa,
  debounce de 150 ms en `ForegroundWatcher` (último valor gana) y reevaluación al guardar la config.
- **Protocolo**: `context.changed { seq, boardId, modeId, process, reason, pinned }` y `welcome.context`;
  el cliente declara `caps: ["context"]`. Los clientes viejos siguen recibiendo `board.changed`/`mode.changed`,
  derivados del mismo resolver.
- **Android**: un solo `ContextState`; `seq` viejo se descarta; no hay `mode.set` en respuesta.
- **Studio**: tabla global App → botonera → modo, indicador «Contexto actual», interruptor de
  `autoSwitch`, selector de fallback y botón «Registrar contexto» (`logs/context.trace.log`).
- **Traza**: `VexaDeck.exe --trace-context` o Studio → Sistema → Registrar contexto.

## Tests

- `ContextResolverTests` (12): app en otro modo, modo de la botonera, botonera sin modo, `keepMode`,
  `baseMode`, pin, candado manual vigente/liberado, normalización, transitorios, duplicados.
- `ContextMigrationTests` (2): appBoards → appMap con conflicto; `Board.modeId` único.
- `ContextServiceTests` (6): una emisión por cambio real y `seq` +1; candado manual; dos celulares
  aislados; pin/soltar; transitorio ignorado; 50 cambios en ráfaga terminan en la última app.
- `RealConfigMigrationTests`: migra una copia de la config real cuando `VEXADECK_REAL_CONFIG` está definido.
- Android `ContextReducerTest` (4): board+modo en una sola actualización y descarte de `seq` viejo/repetido.

## Prueba manual pendiente (sección 6)

Requiere el APK nuevo instalado en el celular y el Core compilado. Con `--trace-context`:

1. Alt-Tab entre Chrome, VS Code y un juego: modo y botonera cambian juntos, una transición, < 500 ms.
2. App sin asignación: se mantiene el modo y aparece la botonera por defecto de ese modo.
3. Tocar «Normal» estando en `code.exe`: se queda en Normal; al cambiar de app retoma el automático.
4. Cambiar el modo de una botonera en Studio con la app ya en primer plano: el celular lo refleja sin reconectar.
5. Apagar y prender el WiFi con `code.exe` activo: al reconectar muestra Creación + Código.

> Nota: el servidor no se puede probar con un teléfono real desde este entorno. Los tests cubren la
> decisión y la secuencia de mensajes; los 5 pasos anteriores quedan para la prueba en hardware.

## Ronda 2

El fallo en el dispositivo se continuó en `DIAGNOSTICO-CONTEXTO-R2.md`: traza por etapas con
`corrId`, `context.ack`, `epoch`, panel “Contexto en vivo” y `tools/context-selftest.ps1`.
Los 5 pasos de esta sección se retoman recién cuando el autotest dé PASS en las cuatro etapas.
