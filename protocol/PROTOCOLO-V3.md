# Protocolo v3 — contrato de VexaDeck 1.0

La seguridad no cambia respecto de v2: `pair2` + `hello2`, HKDF-SHA256, sobres
firmados con HMAC-SHA256 y contador anti-replay. v3 agrega mensajes y hace que
`welcome` lleve la configuración completa (tableros, modos y widgets).

## Transporte

- `ws://<pc>:47801/ws` — PWA v1 congelada. Solo mensajes v1.
- `wss://<pc>:47800/ws2` — app Android. Handshake v2 y mensajes v3.
- `ws://127.0.0.1:47802/studio` — Studio (loopback). HTTP/WS de administración.

Todos los mensajes son JSON UTF-8:

```json
{ "v": 3, "t": "media.state", "id": null, "d": { } }
```

`id` es la correlación de una respuesta. En `/ws2` el mensaje va dentro del sobre
firmado de v2 (`{"c":1,"p":"<json>","m":"<hmac>"}`); el `v` interno es 3.

## Mensajes

| Dirección | `t` | `d` |
|---|---|---|
| S→C | `welcome` | `{ config, activeModeId, activeBoardId, pinned, states, clipboard, media, serverVersion, serverId, pcName, pcColor, pcIcon, configRevision, protocol:[1,2,3], caps:[…] }` |
| S→C | `config.updated` | `{ config, configRevision }` |
| C→S | `mode.set` | `{ modeId }` |
| S→C | `mode.changed` | `{ modeId, by: "device" \| "studio" \| "auto" }` |
| S→C | `board.changed` | `{ boardId, process, pinned }` |
| C→S | `board.pin` | `{ boardId \| null }` |
| S→C | `media.state` | `{ source, app, title, artist, album, status, positionMs, durationMs, capturedAt, canSeek, canNext, canPrev, shuffle, repeat, artHash }` |
| C→S | `media.cmd` | `{ cmd: "playpause" \| "next" \| "prev" \| "seek" \| "shuffle" \| "repeat", value? }` |
| S→C | `telemetry` | `{ ts, m: { "cpu.load": 12.3, … } }` |
| S→C | `alert` | `{ alertId, severity: "info" \| "warn" \| "critical", metric, text, value }` |
| C→S | `view` | `{ active: boolean }` — pausa telemetría y media de esta PC |
| C→S | `resync` | `{}` — pide un `welcome` nuevo |
| C→S | `action` | `{ buttonId, value? }` |
| C→S | `clipboard.send` | `{ text, paste? }` |
| C→S | `clipboard.getHistory` | `{}` |
| S→C | `clipboard.changed` | `{ text, ts }` |
| S→C | `clipboard.history` | `{ items: [{ text, ts }] }` |
| S→C | `state.update` | `{ key, value }` |
| C→S | `layout.reorder` | `{ profileId, pageId, buttons }` |
| S→C | `error` | `{ code, message }` |

`media.state` se emite al cambiar algo y cada 5 s mientras la PC esté activa.
La app interpola `positionMs` con `capturedAt`. La carátula se pide por HTTP:
`GET /media/art/{artHash}.jpg` (inmutable, cacheable).

`telemetry` solo incluye las métricas que usa el modo activo de ese dispositivo:
`mode.telemetryBar` + `config.metrics` de los widgets `telemetry` y `mixer`.

## Config v3

```jsonc
{
  "version": 3,
  "server": { "httpPort": 47801, "httpsPort": 47800, "telemetryIntervalMs": 1000 },
  "host": { "serverId": "…", "pcName": "PC", "pcColor": "#FF7A3D", "pcIcon": "monitor" },
  "revision": 42,
  "devices": [],
  "defaultBoardId": "global",
  "boards": [{
    "id": "global", "name": "Global", "accent": "#FF7A3D",
    "grid": { "cols": 4, "rows": 3 },
    "gridPortrait": { "cols": 3, "rows": 4 },
    "match": { "processes": [] },
    "pages": [{ "id": "p1", "name": "Principal", "buttons": [] }]
  }],
  "defaultModeId": "mode_normal",
  "modes": [{
    "id": "mode_normal", "name": "Normal", "icon": "monitor", "accent": "#FF7A3D",
    "home": { "cols": 12, "rows": 6, "widgets": [
      { "id": "w_nowplaying", "type": "nowplaying",
        "pos": { "col": 0, "row": 0, "w": 7, "h": 6 },
        "config": { "source": "auto", "showArt": true, "showProgress": true,
                    "showShuffleRepeat": true, "ambient": false } }
    ]},
    "deck": { "defaultBoardId": "global",
              "appBoards": [{ "processes": ["code.exe"], "boardId": "code" }] },
    "telemetryBar": ["cpu.load", "cpu.temp", "gpu.load", "gpu.temp", "ram.used", "ping.app"],
    "screen": { "oled": false, "dimAfterMin": 5 }
  }],
  "media": { "source": "auto" },
  "alerts": [{ "id": "a1", "metric": "cpu.temp", "op": ">", "value": 85,
               "forSeconds": 5, "severity": "critical", "cooldownSec": 30,
               "vibrate": true, "banner": true }],
  "scripts": [],
  "disabledBoards": []
}
```

### Widgets

| `type` | `config` |
|---|---|
| `nowplaying` | `source: "auto" \| "spotify" \| "<app>"`, `showArt`, `showProgress`, `showShuffleRepeat`, `ambient` |
| `mixer` | `channels: string[]` (procesos; vacío = general + apps activas) |
| `telemetry` | `metrics: string[]`, `style: "segmented" \| "smooth" \| "numbers"` |
| `clock` | `format: "12" \| "24"`, `seconds` |
| `activeapp` | `{}` |
| `quickkeys` | `buttons: Button[]` |
| `audiooutput` | `devices: string[]` |
| `clipboard` | `{}` |
| `timer` | `minutes`, `mode: "countdown" \| "pomodoro"` |

Métricas válidas: `cpu.load`, `cpu.temp`, `gpu.load`, `gpu.temp`, `gpu.vram`,
`ram.used`, `disk.usage`, `net.down`, `net.up`, `ping.app`, `ping.internet`.

## Errores

`error.code` ∈ `unauthorized`, `unverified`, `mode_not_found`, `action_failed`,
`unsupported_message`, `rate_limited`, `invalid_request`.

## Compatibilidad

- v1/v2 siguen recibiendo `config.profiles` (alias de `boards`) y
  `profile.changed`; no reciben `mode.*` ni `widgets`.
- v3 ignora `profiles` y usa `boards`.
- El servidor nunca envía `devices`, `tokenHash` ni `deviceKeyProtected`.
