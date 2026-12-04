# Estado actual del repositorio

Foto del 2026-12-04, antes de arrancar la migración del `docs/PLAN-V1.md`.
El plan describe el destino; este archivo describe el punto de partida.

## Qué existe y funciona (v1.1.1)

| Pieza | Estado | Dónde |
|---|---|---|
| Servidor de escritorio | .NET 8, Kestrel + WebSockets, bandeja con WinForms, panel embebido en WebView2 | `server/src/VexaDeck.Server` |
| Protocolo v2 | Emparejamiento `pair2`, `hello2/challenge/auth`, sobres firmados con HMAC y contador anti-replay; vectores en `docs/protocol-v2-vectors.json` | `server/`, `web/`, `mobile/` |
| Cliente web (PWA) | React + Vite + Tailwind, grilla, perfiles, faders, telemetría; se usa en navegador y dentro del APK | `web/` |
| App Android | Shell Expo + módulo Kotlin `vexadeck-net` con el cliente web en WebView. Es la base actual; el plan la reemplaza por una app nativa en Compose | `mobile/` |
| Escritorio | WinForms + WebView2 (`--studio` todavía no existe: el panel abre desde la bandeja) | `server/` |
| Instalador y portable | Inno Setup 6 + `.zip` portable | `installer/` |
| Landing | Astro 5 + Tailwind 4, español e inglés, guías de iPhone y SmartScreen | `website/` |
| Documentación | Arquitectura, protocolo, pruebas, rendimiento, decisiones | `docs/` |

## Qué ya cumple el plan

- Detección de app activa y cambio automático de perfil.
- Telemetría con LibreHardwareMonitor (CPU, GPU, RAM, red) y alertas de temperatura.
- Acciones: atajos, audio por app, salidas de audio, toggles, portapapeles, scripts `.vbs` en lista blanca.
- Varias PCs guardadas, USB/ADB y emparejamiento por QR.
- Cero llamadas a internet salvo la integración opcional de Spotify (OAuth PKCE con credenciales del usuario).

## Qué falta respecto del plan

- .NET 10 y la separación Core / Studio en procesos distintos.
- App Android nativa (Kotlin + Compose): Modos, pantalla Principal con widgets, pager de dos páginas y botonera nueva.
- Modelo `config.json` v3, migración de perfiles a modos y protocolo v3 (`media.*`, `mode.*`, `board.*`).
- `design/tokens.json` como fuente única para Android y Studio (ya existe para el sitio).
- Renombrado de espacios de nombres, esquema `vexadeck://`, servicio mDNS `_vexadeck._tcp`, AppId nuevo del instalador.
- Medición de RAM del Core y la puerta de reevaluación de Rust.

## Identidad visual

El sistema "Obsidiana + Brasa" ya está aplicado en el sitio (`design/tokens.json`,
`website/src/styles/global.css`) y en los íconos y el wordmark (`design/brand/`,
`website/public/`). Falta llevarlo a Android y Studio.
