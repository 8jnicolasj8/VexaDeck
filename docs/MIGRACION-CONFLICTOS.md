# Migración de asignaciones app → botonera (config v4)

La v4 mueve las asignaciones que vivían dentro de cada modo (`mode.deck.appBoards`) y las que
usaban los tableros (`board.match`) a un único mapa global `appMap`. Cada proceso queda asignado a
**una sola** botonera; si estaba en dos, se conserva la primera (orden de los modos) y el descarte se
escribe también en `<datos>/MIGRACION-CONFLICTOS.md` en la PC del usuario.

Al migrar se hace una copia `config.bak.json` antes de escribir, así que se puede volver atrás.

## Resultado con la config real revisada el 2026-12-07

18 reglas, **0 conflictos**:

| App | Botonera |
|---|---|
| explorer.exe | global |
| google chrome.exe | chrome |
| steam.exe, epic games launcher.exe | gamer |
| antigravity ide.exe, chatgpt.exe, claude.exe, freebuff.exe, gemini.exe, opencode.exe, android studio.exe | creacion |
| premiere pro.exe, resolve.exe, obs64.exe | creacion |
| code.exe | vscode |
| chrome.exe, msedge.exe, brave.exe | chrome |

### Asignaciones para revisar a mano

- **`google chrome.exe`** no es un proceso real (el proceso es `chrome.exe`): nunca coincidió.
  Chrome cambiaba solo por la asignación heredada del tablero, que la migración también convirtió.
  Se puede borrar desde Studio → Apps.
- **`explorer.exe → global`**: ahora el escritorio/barra/Alt-Tab se ignoran por clase de ventana
  (`Shell_TrayWnd`, `Progman`, `WorkerW`, `MultitaskingViewFrame`, etc.). La regla solo actúa al
  enfocar una ventana real del Explorador; si no se usa, conviene quitarla.
- Los tableros sin `modeId` siguen sin cambiar el modo (por diseño): la botonera cambia y el modo
  se mantiene, salvo que se configure `autoSwitch.fallback = baseMode`.
