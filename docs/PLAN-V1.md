# VexaDeck — Blueprint v1.0
## Gran actualización: rediseño total, app Android nativa, Modos y Widgets

> **Documento para el agente de código (Codex / Antigravity).** Leelo completo antes de escribir una línea.
> Describe el **destino** de VexaDeck (antes OpenDeck / NexoDeck). El proyecto **ya existe**: tu primer trabajo es **explorar el repo** y decidir qué se reutiliza y qué se reescribe (sección 0).
> Las secciones marcadas **[CERRADO]** son decisiones tomadas y fundamentadas: no las rediscutas. Lo no especificado: elegí el default más simple y anotalo en `docs/DECISIONES.md`.

---

## 0. Reglas para el agente

1. **Antes de planificar**: recorré el repo y creá `docs/ESTADO-ACTUAL.md` (qué hay: servidor, panel, PWA, `mobile/` en Expo si existe, multi-PC, USB, protocolo v2, instalador, landing/marketing). Este documento es el destino; el estado actual decide la ruta de migración.
2. Trabajá **por milestones, en orden** (sección 13). Cada uno debe compilar, pasar sus tests y cumplir su criterio de aceptación antes de pasar al siguiente.
3. **Nombre [CERRADO]**: **VexaDeck**. Una única fuente: `brand.json` (nombre, tagline, repo, colores). Nada de nombres viejos hardcodeados.
4. **Cero llamadas a internet** desde la app y **cero telemetría** (promesa de producto). Excepciones, ambas **opt-in y con clic explícito del usuario**: descarga de ADB (USB) y, más adelante, el login de Spotify Web API (sección 2.5).
5. **No perder datos del usuario**: toda migración hace backup (`config.bak.json`) y conserva botones, perfiles, alertas y scripts.
6. UI en español (Argentina), código y comentarios en inglés, todo texto por i18n.
7. **Open source limpio**: sin servicios propietarios en Android (sin Google Play Services, sin Firebase) para que sea publicable en F-Droid; licencias de fuentes, íconos y librerías registradas en `THIRD-PARTY-NOTICES.md`.
8. **Medí antes de afirmar**: ninguna cifra de RAM, latencia o rendimiento en README/landing sin una medición documentada en `docs/RENDIMIENTO.md`.
9. No agregues funciones fuera de este documento. Las ideas nuevas van a `docs/IDEAS.md`. El apéndice B es una lista de **ideas candidatas que NO se implementan** sin confirmación del usuario.

---

## 1. Qué cambia (resumen)

| Antes | Ahora |
|---|---|
| Cliente móvil: PWA / shell Expo con WebView | **App nativa Android (Kotlin + Jetpack Compose), solo horizontal.** iPhone: la PWA queda **congelada** (solo arreglos de seguridad, sin Modos ni Widgets) |
| Un tablero por app, telemetría en 4 medidores laterales | **Dos pantallas**: **Principal** (widgets + Modos) y **Botonera** (grilla + telemetría minimalista abajo), con deslizamiento horizontal |
| "Perfiles" | **Modos** (Normal, Gaming, Creación…) que agrupan pantalla principal, botoneras por app, telemetría y color |
| Música: botones multimedia | **Widget "Reproduciendo"** completo: carátula, título, artista, álbum, progreso, controles |
| Panel de administración en navegador embebido | **VexaDeck Studio**: ventana de escritorio dedicada, rediseñada, con editor visual de Modos / Widgets / Botoneras / Apps |
| Estética neón verde, industrial | **Nuevo sistema visual "Obsidiana + Brasa"** (sección 10) |
| .NET 8 | **.NET 10 LTS** |

Se **mantienen** (ya existentes, sin reescribir salvo adaptación): detección de app activa, acciones y sus selectores, portapapeles, scripts `.vbs` en lista blanca, protocolo v2 firmado, emparejamiento por QR, varias PCs, USB (ADB), instalador + portable, carpeta de datos elegible, ajustes de RAM de la v0.2.

---

## 2. Decisiones de arquitectura **[CERRADO]**

### 2.1 Runtime: .NET 10 LTS
.NET 8 y .NET 9 terminan su soporte el **10 de noviembre de 2026**; **.NET 10 es LTS hasta noviembre de 2028** ([Microsoft](https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/)). Subí el proyecto a `net10.0-windows10.0.19041.0` (habilita WinRT para la sesión multimedia) en el milestone M0.

### 2.2 Evaluación objetiva: C# vs Rust

| Criterio | C# (.NET 10) | Rust | Gana |
|---|---|---|---|
| **Sensores** (temperatura/carga de CPU y GPU) | LibreHardwareMonitor es una biblioteca .NET con su propio acceso a hardware | No existe equivalente maduro: habría que **alojar .NET igual** (sidecar) o reescribir el acceso a sensores y drivers | **C#** (decisivo) |
| Sesión multimedia de Windows (SMTC / WinRT) | Proyección WinRT nativa | Posible con el crate `windows` | C# (más simple) |
| Audio por app, dispositivos, `IPolicyConfig` | NAudio + interop COM | Posible, bastante más código | C# |
| Alojar WebView2 / ventana | WinForms + WebView2, maduro | `webview2-com` / Tauri, bien | Empate |
| **Consumo de RAM del Core** | Mayor base (runtime + GC); se reduce con ajustes y sin cargar WinForms | Notablemente menor en reposo | Rust |
| **Cuello de botella real de RAM** | Los procesos **WebView2 de la ventana**, no el servidor | Idéntico: Rust no lo resuelve | — |
| Velocidad de desarrollo con agentes de IA y una sola persona | Alta, mucho código de referencia | Más lenta (borrow checker, FFI Windows) | C# |
| Mantenimiento / aportes open source | Ecosistema Windows amplio | Comunidad activa, curva mayor | C# (para este proyecto) |
| Seguridad de memoria | Gestionada (GC) | Garantizada por el compilador | Rust (no crítico acá) |

**Veredicto:** **C# sobre .NET 10 para el Core y el host de Studio.** **No migrar a Rust en esta versión.** El problema de RAM que sí duele (WebView2) se resuelve con la **separación de procesos** (2.3), no cambiando de lenguaje.
**Puerta de reevaluación (dato, no opinión):** al terminar M1, medir el **Private Working Set del Core en reposo** (sin Studio ni celular) y registrarlo en `docs/RENDIMIENTO.md`. Si tras aplicar los ajustes de 11.2 supera **80 MB**, abrir `docs/RUST-EVALUACION.md` con un análisis de reescribir **solo el Core** en Rust con los sensores como *sidecar* .NET, y decidir con números. Experimento opcional (no obligatorio): probar **NativeAOT** del Core; si algo falla (reflexión, COM), descartarlo y anotarlo.

### 2.3 Procesos: un solo `VexaDeck.exe`, dos modos
- **Core** (`VexaDeck.exe`, por defecto / `--background`): bandeja, servidor WebSocket/HTTP, sensores, sesión multimedia, audio, detección de app activa, alertas. **Siempre vivo; liviano.**
- **Studio** (`VexaDeck.exe --studio`): **proceso aparte** con la ventana (WinForms + WebView2). Lo lanza el Core desde la bandeja; **al cerrar la ventana el proceso termina** y libera todo WebView2. Studio es una UI sobre la API local `127.0.0.1:47802` (instancia única).
- **El Core no debe cargar WinForms ni WebView2.** Bandeja con `Shell_NotifyIcon` + menú nativo vía **CsWin32** (hilo propio con *message loop*). **Respaldo:** si resulta demasiado frágil, usar `NotifyIcon` de WinForms, **medir** y anotar la diferencia.
- Una instalación, un ejecutable: portable e instalador contienen el mismo `.exe`.

### 2.4 App Android: Kotlin + Jetpack Compose (nativa)

| Criterio | **Kotlin + Compose** | Expo / React Native + WebView | Flutter |
|---|---|---|---|
| Fluidez a 120 Hz, gestos de pager, animaciones | **Nativa, sin puente** | Puente + WebView | Buena |
| APIs críticas (NsdManager/mDNS, `VibrationEffect`, brillo, inmersivo, `systemGestureExclusion`, USB) | **Directas** | Módulos nativos extra | Plugins |
| Memoria y tamaño del APK | **Menor** | WebView + JS runtime | Motor propio |
| Open source / F-Droid | **Sin dependencias propietarias** | Más superficie de dependencias | Aceptable |
| Reutilizar el cliente web | No | **Sí** | No |
| Solo Android (requisito) | **Ideal** | Sobredimensionado | Sobredimensionado |

**Veredicto: Kotlin + Compose.** El costo es mantener la UI del celular y la **vista previa** de Studio por separado: se mitiga con **tokens de diseño compartidos** (generados desde un único `tokens.json`, sección 10) y reglas de layout documentadas (`design/LAYOUT.md`). Si existe `mobile/` en Expo, **reemplazalo**: reutilizá solo su lógica de protocolo (v2, firmas, descubrimiento, USB) portándola a Kotlin y verificándola con los **mismos vectores de prueba**.
**`applicationId`: `app.vexadeck.android`** (leído de un único lugar de configuración). `minSdk 26`, `targetSdk` la última estable.

### 2.5 Spotify: estrategia **[CERRADO]**
**Hallazgo que condiciona el diseño.** Desde febrero de 2026, la Web API de Spotify en *Developer Mode* **exige Premium al desarrollador y limita cada app a 5 usuarios de prueba**; para más usuarios hay que pedir *extended quota* (los requisitos que cita la prensa, tomados de marzo de 2025, son una empresa registrada y 250.000 usuarios activos) ([TechCrunch, 06/02/2026](https://techcrunch.com/2026/02/06/spotify-changes-developer-mode-api-to-require-premium-accounts-limits-test-users/)). Además, los endpoints de control de reproducción de esa API requieren que el usuario tenga Premium (verificalo en la documentación vigente antes de implementar). **Conclusión: un "iniciar sesión con Spotify" distribuido a todos los usuarios de un proyecto open source no es viable ni gratuito en la práctica.**

**Decisión: el widget "Reproduciendo" se alimenta de la sesión multimedia de Windows (SMTC), que es gratuita, no pide cuenta ni Premium ni OAuth, y funciona con Spotify de escritorio y con cualquier reproductor.**
- Interfaz `MediaProvider` con `WindowsSmtcProvider` (**v1.0**) y `SpotifyWebApiProvider` (**opcional, posterior, opt-in**: ver M10).
- `WindowsSmtcProvider` usa `GlobalSystemMediaTransportControlsSessionManager`: título, artista, álbum, carátula (`Thumbnail`), línea de tiempo (`GetTimelineProperties`), y comandos `TryTogglePlayPause`, `TrySkipNext/Previous`, `TryChangePlaybackPosition`, `TryChangeShuffleActive`, `TryChangeAutoRepeatMode` (los dos últimos solo si la sesión los expone). Eventos: `CurrentSessionChanged`, `MediaPropertiesChanged`, `PlaybackInfoChanged`, `TimelinePropertiesChanged`.
- **Fuente configurable** en el widget: *Automática* (sesión actual, priorizando Spotify si hay varias), *Solo Spotify*, o una app concreta.
- **Volumen y salida de audio**: no dependen de Spotify. Volumen por proceso y cambio de dispositivo de salida con CoreAudio (ya existente).
- La carátula de SMTC tiene resolución moderada: mostrala en el tamaño del widget sin escalarla por encima de 2× y con bordes redondeados. **No uses el logo de Spotify** ni su marca salvo cumplir sus *Design Guidelines*; el widget solo escribe "Spotify" como texto de origen cuando corresponde.
- Se lo explicás al usuario en README y en Studio ("Spotify vía Windows: sin cuentas ni Premium").

### 2.6 Stack

| Capa | Elección |
|---|---|
| Core + Studio host | C# / **.NET 10**, ASP.NET Core (Kestrel) + WebSockets, WinForms + `Microsoft.Web.WebView2` (solo Studio), CsWin32 |
| Sensores / audio / teclas | LibreHardwareMonitorLib · NAudio + interop COM · `SendInput` · `SetWinEventHook` |
| Multimedia | WinRT `Windows.Media.Control` |
| Persistencia | `config.json` atómico + backup en `<DataDir>` (migraciones versionadas) |
| Studio (UI de escritorio) | React 18 + Vite + TypeScript + Tailwind, Zustand, `@dnd-kit`, Framer Motion, i18next |
| Android | Kotlin, Jetpack Compose (BOM última estable), Coroutines/Flow, OkHttp (WebSocket), kotlinx.serialization, DataStore, Coil, `androidx.palette`, CameraX + **ZXing** (QR, Apache-2.0; sin ML Kit), `NsdManager` (mDNS) |
| Protocolo | JSON Schema como **fuente única** (`protocol/`) con generación de tipos para C#, TypeScript y Kotlin |
| Diseño | `design/tokens.json` como fuente única → CSS variables (Studio) y `Theme` de Compose (Android) por script |
| Tests | xUnit · Vitest · JUnit + Turbine · pruebas de Compose · **tests de capturas** (Paparazzi o Roborazzi) · vectores del protocolo |
| Instalador | Inno Setup 6 (sin cambios de concepto) |

### 2.7 Estructura del repositorio
```
vexadeck/
├─ brand.json · LICENSE · README.md · README.en.md · SECURITY.md · CONTRIBUTING.md · CHANGELOG.md
├─ protocol/      (schema JSON, vectores de prueba, CHANGELOG del protocolo, scripts de generación)
├─ design/        (tokens.json, fonts/, icons/, LAYOUT.md, galería de componentes)
├─ windows/       (VexaDeck.sln, src/VexaDeck.App, tests/)
├─ studio-web/    (panel de Studio)
├─ android/       (app nativa Kotlin + Compose)
├─ legacy-pwa/    (cliente web v1 congelado, si existe)
├─ installer/ · docs/ · website/ · marketing/ · .github/
```

---

## 3. Modelo de datos (`config.json`, versión nueva)

```jsonc
{
  "version": 3,
  "server": { /* puertos, intervalo de telemetría, identidad de la PC (serverId, pcName, pcColor, pcIcon) */ },
  "devices": [ { "id": "…", "name": "Pixel 8", "activeModeId": "mode_normal", /* clave protegida con DPAPI */ } ],
  "defaultModeId": "mode_normal",
  "modes": [ Mode ],
  "boards": [ Board ],
  "alerts": [ AlertRule ],
  "scripts": [ /* lista blanca .vbs, sin cambios */ ],
  "media": { "source": "auto" }           // auto | spotify | <process.exe>
}
```

**Mode**
```jsonc
{ "id": "mode_gaming", "name": "Gaming", "icon": "game-controller", "accent": "#9B87FF",
  "home": { "cols": 12, "rows": 6, "widgets": [ WidgetInstance ] },
  "deck": { "defaultBoardId": "board_games",
            "appBoards": [ { "processes": ["code.exe"], "boardId": "board_code" } ] },
  "telemetryBar": ["cpu.load", "cpu.temp", "gpu.load", "gpu.temp", "ram.used", "ping.app"],
  "screen": { "oled": false, "dimAfterMin": 5 },
  "autoRules": [ /* OPCIONAL y posponible (M10): { "whenForeground": ["game.exe"], "priority": 10 } */ ] }
```
**Board** (reemplaza a los "perfiles"): `{ id, name, grid:{cols,rows}, pages:[{ id, name, buttons:[Button] }] }`. **`Button` no cambia** (tipos `action | toggle | slider | folder`, catálogo de acciones y selectores de la v0.2). Las **carpetas** abren otra página de la misma botonera.
**WidgetInstance**: `{ id, type, pos:{col,row,w,h}, config:{…} }` (catálogo en la sección 6).

**Migración v2→v3 (obligatoria)**: cada perfil existente pasa a `board`; se crea el modo **Normal** con `defaultBoardId = defaultProfileId` y un `appBoards` armado desde los `match.processes` de los perfiles; los slots laterales de telemetría pasan a `telemetryBar` (los 4 existentes + ping); las alertas se conservan; se genera una pantalla principal por defecto (plantilla Normal, sección 7). Se crean además los modos semilla **Gaming** y **Creación** (editables y borrables).

---

## 4. Protocolo

La **seguridad de v2 no cambia** (emparejamiento `pair2`, `hello2`, sobres firmados con HMAC, contador anti-replay, autenticación mutua). Los vectores de prueba se **regeneran** tras el renombrado y los tests de C# y Kotlin deben pasar con el mismo archivo. Se agrega la **versión de protocolo 3** (mensajes nuevos); las PWA v1 siguen conectando por el endpoint v1 y **no reciben** Modos ni Widgets.

| Dir. | `t` | `d` | Nota |
|---|---|---|---|
| S→C | `welcome` | + `configRevision`, `config` (modos, tableros, widgets, alertas; sin secretos), `activeModeId`, `caps` | `caps` ⊃ `["modes","widgets","media","signed-v2"]` |
| C→S | `mode.set` | `{ modeId }` | Guarda `activeModeId` del dispositivo; el servidor responde con `mode.changed` |
| S→C | `mode.changed` | `{ modeId, by: "device"\|"studio"\|"auto" }` | |
| S→C | `profile.changed` → **`board.changed`** | `{ boardId, process, pinned }` | Auto-switch de botonera por app activa |
| C→S | `board.pin` | `{ boardId \| null }` | Fijar / volver a automático |
| S→C | `media.state` | `{ source, app, title, artist, album, status, positionMs, durationMs, capturedAt, canSeek, canNext, canPrev, shuffle?, repeat?, artHash? }` | Al cambiar algo **y** cada 5 s para corregir deriva; el celular **interpola** el progreso |
| C→S | `media.cmd` | `{ cmd: "playpause"\|"next"\|"prev"\|"seek"\|"shuffle"\|"repeat", value? }` | Sobre la sesión elegida en `media.source` |
| S→C | `telemetry` | `{ ts, m:{…} }` | Solo las métricas usadas por la barra y los widgets del modo activo |
| S→C | `alert` | `{ alertId, severity, metric?, text, value? }` | Con `severity: info\|warn\|critical` |
| C↔S | `clipboard.*` | como en v0.2 | |
| C→S | `view` / `resync` | como en v0.3 | Varias PCs |

- La carátula se sirve por HTTP **direccionada por contenido**: `/media/art/{artHash}.jpg` (caché inmutable). Nada binario por el WebSocket.
- Telemetría y `media.state` solo fluyen mientras el celular marca la PC como activa (`view:true`); las alertas llegan siempre.
- Documentá todo en `protocol/` y `docs/PROTOCOLO.md`; el esquema JSON es la fuente de los tipos de C#, TypeScript y Kotlin.

---

## 5. App Android — experiencia (solo horizontal) **[CERRADO]**

### 5.1 Pantalla y sistema
- **Orientación: `sensorLandscape` fijo** en el manifiesto (las dos orientaciones apaisadas; **sin retrato**).
- **Inmersivo** (sin barras de sistema), recorte de pantalla (`shortEdges`) con márgenes seguros, **pantalla siempre encendida** (configurable), brillo de la ventana propio para el modo OLED.
- **Botón/gesto Atrás**: en *Botonera* vuelve a *Principal*; en *Principal* pide "Tocá otra vez para salir".
- **Gestos del sistema**: el deslizamiento horizontal **no puede depender del borde**. El pager acepta swipe desde cualquier punto del contenido y se reservan zonas de exclusión de gestos del sistema (`systemGestureExclusion`) a ambos lados.
- Zonas táctiles ≥ **48 dp**; teclas de la botonera ≥ **56 dp**.

### 5.2 Estructura (2 páginas + paneles)
`HorizontalPager` de **2 páginas**: **① Principal** (widgets) y **② Botonera**. **Deslizar de derecha a izquierda en ① lleva a ②**; el gesto inverso vuelve.

**Barra superior fija (32 dp)**, en ambas páginas, de izquierda a derecha:
`[● PC]` chip de PC (punto de color + nombre; abre "Mis PCs" si hay varias) · **Selector de Modos** (en ①: píldoras segmentadas con el nombre de cada modo y "+" si hay más de 3 en carrusel; en ②: chip compacto del modo que abre el selector) · indicador de página `● ○` · latencia en `ms` + ícono de transporte (WiFi/USB) · botón de **Utilidades** (⌄) · **Ajustes** (⚙).

**Utilidades (panel superior desplegable)**: se abre con el ⌄ o deslizando hacia abajo desde la barra superior. Izquierda: **Portapapeles**. Derecha: **Alertas** (activas, historial, "Silenciar 30 min"). Teclado: usar `IME_FLAG_NO_EXTRACT_UI` + `adjustResize` y poner el campo de texto **arriba** del panel para que el teclado apaisado no lo tape.
**Ajustes**: *side sheet* desde la derecha (≈45 % del ancho).

### 5.3 Página ① Principal
- Lienzo de **12 columnas × 6 filas** dentro del área segura, con las posiciones definidas en el modo activo. Fondo con **retícula de puntos** muy sutil (estática, ver sección 10).
- Los widgets se dibujan como tarjetas (sección 6). Cambiar de modo reconfigura el lienzo con la transición de la sección 10.5.
- Sin modo/PC activo o sin conexión: tarjetas atenuadas y franja "Sin conexión — reintentando…". Nunca se ejecuta una acción sin conexión.

### 5.4 Página ② Botonera
- Grilla por defecto **8 × 3** (editable de 3×2 hasta 12×5), teclas cuadradas centradas (`size = min(ancho/cols, alto/filas) − gap`; si < 56 dp se oculta la etiqueta y queda el ícono).
- **Auto-switch**: al cambiar la app activa en Windows llega `board.changed` y la grilla cambia con la transición de app (10.5). Chip "AUTO" o candado si está fijada (tocar el chip fija / suelta).
- **Páginas de la botonera**: deslizamiento **vertical** con indicador de puntos a la derecha. **Carpetas**: tecla carpeta que abre otra página con tecla "Volver".
- **Faders (sliders): solo verticales** y ocupan 1×2 o 1×3 celdas; mientras se arrastra uno el pager se desactiva.
- **Reordenar**: mantener presionada una tecla activa el modo reordenar (como v0.2); crear/editar teclas se hace en Studio.
- **Barra de telemetría inferior (28–32 dp)**: hasta 6 métricas del modo, en Geist Mono, formato `CPU 34% 61°` con **microbarra de 3 dp** debajo del texto. El color cambia solo al cruzar umbrales (acento → ámbar → rojo, 200 ms). Si hay alerta, **solo ese ítem** pulsa (1,2 s). Nada de gráficos ni sparklines.
- Teclas pulsadas: ver 10.4. El **háptico** usa los niveles Apagado / Bajo / Medio / Alto.

### 5.5 Conexión (heredada, ver apéndice A)
`ConnectionManager` con hasta 5 PCs simultáneas y 1 activa, candidatos USB > LAN, mDNS, caché de configuración por PC, y la **configuración que se muestra es siempre la de la PC activa**. Al cambiar de PC: `resync`, cartel "Controlando: NOMBRE", bloqueo de toques de 250 ms y diálogos peligrosos con el nombre de la PC.

---

## 6. Widgets (catálogo v1.0)

Todos usan datos que ya existen en el Core; **ninguno necesita internet**. Tamaños en celdas del lienzo 12×6.

| `type` | Tamaño mín–máx | Qué muestra / hace | Configuración |
|---|---|---|---|
| **`nowplaying`** ★ | 4×3 – 12×6 | Carátula, **título, artista, álbum**, barra de progreso con tiempos (Geist Mono), **anterior / play-pausa / siguiente**, aleatorio y repetir si la sesión los expone. Título con *marquee* si no entra. Progreso **interpolado** localmente. Arrastrar la barra hace *seek* (con umbral para evitar toques accidentales) | `source` (auto/Spotify/app), `showArt`, `showProgress`, `showShuffleRepeat`, `ambient` (color de la carátula) |
| `mixer` | 3×3 – 6×6 | Faders verticales: general + hasta 4 apps; tocar la etiqueta silencia | canales (proceso) |
| `telemetry` | 3×2 – 6×4 | 1–4 métricas grandes, en barras segmentadas, barras lisas o solo números | métricas, estilo |
| `clock` | 3×2 – 6×3 | Hora y fecha (reloj del celular), 12/24 h | formato, segundos |
| `activeapp` | 3×1 – 4×2 | Ícono y nombre de la app en primer plano y la botonera en uso; tocar = fijar / soltar | — |
| `quickkeys` | 3×2 – 6×3 | Mini-teclas (hasta 8) con el mismo esquema de `Button` | lista de botones |
| `audiooutput` | 3×2 – 5×3 | Dispositivos de salida; tocar uno lo activa en la PC | dispositivos visibles |
| `clipboard` | 3×2 – 6×4 | Último texto de la PC + **Copiar** + **Enviar a PC**; tocar abre el panel de Utilidades | — |
| `timer` | 2×2 – 4×3 | Cuenta regresiva / pomodoro **local** del celular; vibra al terminar | duración, modo |

★ **Prioritario.** Estado vacío del `nowplaying`: "Nada en reproducción — abrí Spotify en tu PC".

---

## 7. Modos **[CERRADO]**

Un **Modo** agrupa: **pantalla principal** (widgets y posiciones), **botoneras** (por defecto y por app), **barra de telemetría**, **color de acento** y **ajustes de pantalla** (OLED / atenuación). Se cambia desde el selector de la barra superior o desde Studio; **el modo activo es por dispositivo** y se restaura al reconectar.

**Plantillas semilla (editables):**
- **Normal** — Principal: `nowplaying` 7×6 a la izquierda; a la derecha `clock` 5×2, `mixer` 5×2, `activeapp` 5×2. Botonera por defecto "Global"; programación → "Programación". Acento Brasa.
- **Gaming** — Principal: `telemetry` 6×3 (GPU/CPU), `mixer` 3×3 (juego, Discord, general), `audiooutput` 3×3, `nowplaying` 6×3 compacto. Botonera "Juegos". Acento Violeta Ion.
- **Creación** — Principal: `nowplaying` 5×3, `quickkeys` 7×3, `timer` 2×3, `clock`. Botonera "Edición" (Premiere, DaVinci, OBS por app). Acento Turquesa.

**Reglas automáticas por app** (`autoRules`): **opcional, desactivado por defecto y posponible a M10**. Si se implementa: cambia de modo cuando la app indicada pasa a primer plano, con prioridad y candado manual ("desactivar automático").

---

## 8. Telemetría y alertas

- **Métricas**: `cpu.load`, `cpu.temp`, `gpu.load`, `gpu.temp`, `gpu.vram`, `ram.used`, `disk.usage`, `net.down`, `net.up` (contadores pasivos del adaptador activo), `ping.app` (RTT del WebSocket), `ping.internet` (opcional).
- El Core solo lee y emite las métricas usadas por la barra y los widgets **del modo activo de cada celular conectado**. Sin celular conectado ni Studio abierto, no sondea.
- **Reglas de alerta** (`AlertRule`): `{ id, metric | event, op, value, forSeconds, severity, cooldownSec, vibrate, banner }`. `forSeconds` evita falsos disparos por picos.
- **Eventos admitidos**: proceso inició / cerró, apagado programado, temporizador terminado, PC sin internet (si `ping.internet` está activo).
- **En el celular**: banner superior (info/aviso 3 s; **crítico fijo** hasta "Entendido", con "Silenciar 30 min"), el ítem afectado de la barra de telemetría pulsa y se vibra con patrón por severidad: `info [30]`, `warn [80,60,80]`, `critical [200,100,200,100,400]` (amplitud si el dispositivo la soporta). Alertas de una PC no activa muestran "⚠ GPU 88 °C en PC-OFICINA · Ver" y cambian de PC al tocarlas.
- Alertas por defecto: `cpu.temp > 85` y `gpu.temp > 85` durante 5 s, severidad crítica.

---

## 9. VexaDeck Studio (Windows) **[CERRADO]**

**Ventana dedicada** (proceso `--studio`, 2.3): 1180×760 inicial, mínimo 1000×660, recuerda tamaño y posición, barra de título oscura, ícono propio, **sin barra del navegador**, navegación externa bloqueada, DevTools solo con `--dev`. Si falta el runtime de WebView2, el instalador lo instala; si aun así falta, se abre en el navegador predeterminado con aviso.

**Distribución**: instalador (Inno Setup, carpeta de datos elegible, tarea programada con privilegios, reglas de firewall, WebView2, desinstalador que **pregunta** antes de borrar datos) **y** portable (`.zip` + `portable.flag`, datos en `.\data`). **AppId nuevo** del instalador; detectar instalaciones previas (OpenDeck / NexoDeck) y ofrecer desinstalarlas.

### 9.1 Estructura de la ventana
- **Barra lateral** (colapsable): Inicio · Dispositivos · **Modos** · **Pantalla principal** · **Botoneras** · **Apps** · Telemetría y alertas · Sistema. Abajo: tarjeta de estado del servidor (interruptor) y dispositivos conectados con su transporte (LAN/USB).
- **Barra superior**: migas de pan, **pestañas de Modos** (Normal · Gaming · Creación · + Nuevo modo) que definen **qué modo se está editando**, y el interruptor de vista previa (celular apaisado).
- **Inspector derecho** contextual (propiedades del elemento seleccionado).

### 9.2 Secciones
1. **Inicio**: estado, dispositivos, salud (sensores sin permisos, WebView2, ADB), accesos rápidos.
2. **Dispositivos**: emparejar por QR (Android), lista con revocación, asistente de **USB** (ADB / tethering), identidad de **esta PC** (nombre, color, ícono).
3. **Modos**: tarjetas por modo (nombre, ícono, acento, cantidad de widgets y botoneras); crear, duplicar, borrar, reordenar, **modo de inicio**.
4. **Pantalla principal (diseñador de Home)**: lienzo con el marco del celular apaisado (20:9, alternable 16:9 / 19.5:9) y la **retícula 12×6**; **paleta de widgets** a la izquierda (arrastrar y soltar al lienzo); selección con 8 asas de redimensionado y etiqueta de tamaño (`7×6`); *snap* a la grilla; colisión = contorno rojo y no se aplica; **deshacer / rehacer** (50 pasos); inspector con la configuración del widget; guardado atómico y **envío automático al celular** (debounce 300 ms).
5. **Botoneras**: editor de grilla con arrastrar y soltar, selectores por tipo de acción, íconos de apps (todo lo de la v0.2), páginas y carpetas, **duplicar botonera**, vista previa del celular.
6. **Apps**: para el modo en edición, tabla **app → botonera**: apps en ejecución (en vivo), detectadas antes y agregar `.exe`; asignar por selector o arrastrando una botonera sobre la app; indicador "En primer plano ahora"; **botonera por defecto** arriba.
7. **Telemetría y alertas**: métricas de la barra del modo (arrastrar para ordenar, máx. 6), umbrales de color, reglas de alerta (CRUD) y botón **"Probar alerta en el celular"**.
8. **Sistema**: puertos, inicio con Windows, **carpeta de datos**, fuente de medios (`auto / Spotify / app`), exportar / importar configuración, registros, versión y licencias.

### 9.3 Vista previa fiel
La vista previa del celular usa los **mismos tokens** y las **mismas reglas de layout** que Android (`design/LAYOUT.md`). Habrá **tests de capturas** de las dos implementaciones con los mismos datos de ejemplo; una diferencia visible rompe el test. Las animaciones no tienen que ser idénticas.

---

## 10. Sistema visual **[CERRADO]** — "Obsidiana + Brasa"

**Concepto:** instrumento de estudio sobrio. Superficies mate casi negras, **una sola señal cálida** (brasa) y un turquesa para estados "ok". Sin neón, sin brillos ciberpunk, sin degradados decorativos. Teclas que parecen **teclas físicas** (relieve sutil) con una luz que se enciende **por debajo**.

### 10.1 Color (`design/tokens.json`)
```
bg            #0B0C0F   obsidiana
surface-1     #14161B   tarjetas y paneles
surface-2     #1C1F26   teclas en reposo
surface-3     #252932   elevado / hover
hairline      #2C313B   bordes de 1 px
text          #EEF0F4
text-2        #A3ABBA
muted         #6C7482
accent        #FF7A3D   Brasa (señal principal)
ok            #3DDBC4   Turquesa Ion (conectado, correcto)
warn          #FFC247   Ámbar
danger        #FF4D5E   Coral
info          #5AA9FF   Cielo
```
**Acento por modo:** Normal `#FF7A3D` · Gaming `#9B87FF` (Violeta Ion) · Creación `#3DDBC4` · (reservados) Trabajo `#5AA9FF`, Noche `#E3C39A`. Texto sobre relleno de acento: `#0B0C0F`. Contraste mínimo AA en todo texto. El **modo OLED** usa fondo `#000` y acento al 70 % de brillo.

### 10.2 Tipografía
**Geist** (interfaz) y **Geist Mono** (cifras, etiquetas técnicas, métricas), ambas **SIL OFL**, empaquetadas (sin CDN). Android: etiquetas 11 sp en mayúsculas con espaciado +0,08 em; cuerpo 14 sp; títulos 18 sp; métricas 12–13 sp mono con **cifras tabulares**; cifras de widgets 28–36 sp.

### 10.3 Forma y superficies
Escala de espaciado 4 · 8 · 12 · 16 · 24 dp. Radios: **tecla 20**, tarjeta 24, panel lateral 28, chips píldora. Superficie **mate** con borde de 1 px (`hairline`) y un **reflejo interior superior** del 6 % de blanco (efecto aluminio anodizado). Sin sombras exteriores en reposo. Fondo de la página Principal: **retícula de puntos** de 1 px cada 24 dp al 4 % de opacidad (dibujada una vez y cacheada).
Íconos: **Phosphor** (MIT), peso *Regular* en reposo y *Fill* para estados activos; se exportan a SVG (Studio) y *VectorDrawable* (Android) con un script.
Logotipo: **monograma "V" hecho con una cuadrícula 3×3 de teclas redondeadas**; las 5 teclas de la V en Brasa y las otras 4 apagadas.

### 10.4 Componentes clave
- **Tecla (keycap)**: reposo `surface-2` + borde + reflejo superior. **Pulsada**: baja 1,5 dp, escala 0,97 con resorte y se enciende la **luz inferior** (*underglow*): un halo suave del color de acento bajo la tecla (solo se anima `alpha`). **Toggle activo**: borde de acento, ícono *Fill* en acento y luz inferior fija al 30 %.
- **Selector de modos**: píldoras segmentadas; la activa con relleno de acento.
- **Fader vertical**: riel `surface-3`, relleno de acento, pulgar con borde; valor numérico mono al mover.
- **Medidor segmentado** (widget `telemetry`): 12 segmentos; **microbarra continua de 3 dp** en la barra inferior.
- **Banner de alerta**, **panel lateral**, **interruptores** y **botones** (primario = relleno de acento con texto oscuro; secundario = borde).

### 10.5 Movimiento
Resortes (`dampingRatio` 0,8, rigidez media), objetivo 120 Hz, respeta la escala de animaciones del sistema (si es 0, sin animar).
- **Cambio de página**: parallax suave (la Principal se desplaza 30 % más lento).
- **Cambio de Modo**: **revelado circular** del nuevo acento desde el selector (350 ms) + fundido de widgets.
- **Cambio de botonera por app (auto-switch)**: la saliente `1 → 0,96` con fundido; la entrante `1,04 → 1` con fundido y 12 dp de desplazamiento (240 ms). Si la botonera es la misma, no hay animación.
- **Arranque**: logotipo y línea `LINK ESTABLISHED` ≈ 1 s, saltable, desactivable.
- **Estado de widgets**: números con transición de dígitos corta; el progreso de música avanza sin saltos.

### 10.6 Accesibilidad
Descripciones de contenido (TalkBack) en teclas y widgets, objetivos táctiles ≥ 48 dp, no depender solo del color, soporte de escala de fuente hasta 1,3 sin romper el layout, y reducción de movimiento.

---

## 11. Rendimiento y robustez

1. **Medición base (antes de tocar nada)**: `tools/measure-ram.ps1` reporta Private Working Set del Core y de todo hijo `msedgewebview2.exe` en tres escenarios: Studio abierto, Studio cerrado, Studio cerrado + celular conectado. Guardar en `docs/RENDIMIENTO.md` (antes / después).
2. **Ajustes del Core (medir cada uno y conservar solo los que ayudan)**: GC de estación de trabajo sin concurrencia, `TieredPGO` desactivado, `System.GC.ConserveMemory`, `InvariantGlobalization` si no rompe formatos, sin WinForms/WebView2 cargados, una única compactación al cerrar Studio. Prohibido recortar el *working set* de forma periódica.
3. **No trabajar si nadie mira**: sin celular ni Studio no se sondean sensores ni sesión multimedia; el seguimiento de ventana activa es por eventos (el sondeo es solo respaldo).
4. **Memoria acotada**: portapapeles 10 × 10 KB; carátulas e íconos en disco, direccionados por contenido; **cola de envío acotada por cliente** (si un celular va lento, se descarta telemetría atrasada); buffers reutilizados.
5. **Objetivos orientativos (reportar números reales)**: sin Studio ni celular, el Core ≤ 80 MB de Private Working Set; latencia toque→acción < 50 ms en LAN. Con Studio abierto es esperable que WebView2 sume bastante; no es el uso normal.
6. **Android**: telemetría con `StateFlow` muestreado a 1 Hz; sin recomposiciones globales; memoria de imágenes acotada; R8 + *Baseline Profiles*; APK objetivo orientativo < 25 MB. Medir fotogramas en un equipo de gama media.
7. Tolerar suspensión/reanudación de la PC, apps no abiertas (sin sesión multimedia) y dispositivos de audio que cambian.

---

## 12. Seguridad

Se mantienen todas las reglas del blueprint original y de v2: Studio solo en `127.0.0.1:47802`, rangos privados, el cliente nunca envía comandos crudos, scripts `.vbs` en lista blanca con anti path-traversal, acciones peligrosas con confirmación y nombre de PC, límite de acciones por segundo.
Novedades:
- **Portapapeles PC→celular desactivado por defecto**; al activarlo, **no se reenvía** contenido marcado con los formatos `ExcludeClipboardContentFromMonitorProcessing` ni `CanIncludeInClipboardHistory = 0` (los usan los gestores de contraseñas). Nunca se persiste el historial.
- Si se implementa la Web API de Spotify (M10): *client ID* **propio del usuario**, flujo PKCE, tokens protegidos con DPAPI, alcances mínimos, y **nunca** se envían al celular.
- `ws://` sin cifrar en LAN/USB está justificado por la autenticación y firma de v2; documentar la limitación (el contenido no va cifrado; usar VPN tipo Tailscale para máxima privacidad).

---

## 13. Milestones y criterios de aceptación

| # | Contenido | Aceptación |
|---|---|---|
| **M0** | Explorar repo → `ESTADO-ACTUAL.md`. **Renombrar a VexaDeck** (nombres visibles, espacios de nombres, `VexaDeck.exe`, carpeta de datos `%AppData%\VexaDeck` con **copia** desde la anterior, tarea programada, reglas de firewall, esquema `vexadeck://`, servicio mDNS `_vexadeck._tcp`, `applicationId`, **AppId nuevo** del instalador) y actualizar `brand.json`. **Subir a .NET 10.** Regenerar vectores del protocolo | Compila y los tests pasan; la config del usuario migró sin pérdidas; re-emparejar dispositivos es aceptable |
| **M1** | Medición base de RAM; **separar Core y Studio** (2.3); bandeja sin WinForms en el Core | Cerrar Studio deja **cero** `msedgewebview2.exe` hijos; tabla antes/después; valor de la puerta Rust registrado |
| **M2** | Esquema JSON del protocolo + generación de tipos; **modelo v3 + migración**; `MediaService` (SMTC) con `media.state` / `media.cmd`; mensajes de Modos y `board.*` | Tests de migración y de protocolo; con Spotify de escritorio sonando llegan título, artista, álbum, carátula y progreso, y play/siguiente/anterior/seek funcionan |
| **M3** | **Sistema de diseño**: `tokens.json`, generación a CSS y Compose, fuentes e íconos empaquetados, galería de componentes en Studio y en Android | Galería con todos los componentes; test de capturas pasando en ambos lados |
| **M4** | **App Android base**: proyecto Kotlin, tema, conexión v2 (QR con ZXing, firmas, reconexión), pager de 2 páginas, **Botonera** completa (auto-switch, faders, carpetas, reordenar, háptico) y **barra de telemetría** | En un celular real: pairing por QR, botonera funcional con auto-switch, barra de telemetría minimalista, solo horizontal, sin barras del sistema |
| **M5** | **Principal**: motor de widgets, `nowplaying` ★, `clock`, `mixer`, `telemetry`, `activeapp`, `quickkeys`, `audiooutput`; **selector y cambio de Modos** con transición | El widget de Spotify se ve y funciona como en 6; cambiar de modo reconfigura la pantalla; la configuración llega desde la PC |
| **M6** | **Utilidades**: portapapeles bidireccional + historial, widgets `clipboard` y `timer`, **alertas** (reglas, banners, vibración por severidad, silenciar) | Alerta crítica simulada vibra y muestra banner; el texto va y viene entre PC y celular con el teclado apaisado sin taparse |
| **M7** | **Studio rediseñado**: shell, Modos, **diseñador de Home**, Botoneras, Apps, Telemetría y alertas, Dispositivos, Sistema, vista previa fiel | Crear un modo nuevo, diseñar su pantalla principal arrastrando widgets, asignar botoneras a apps y verlo en el celular al instante |
| **M8** | **Varias PCs y USB** en la app nativa (apéndice A) | Dos PCs conectadas a la vez con cambio instantáneo; conexión por cable con WiFi apagado |
| **M9** | Pulido y calidad: objetivos de RAM y fotogramas, accesibilidad, tests de capturas, instalador + portable + APK firmado con nombres estables, CHANGELOG 1.0.0, `docs/` y README | Checklist de la sección 14 |
| **M10** | *(Opcional, posponible)* `SpotifyWebApiProvider` opt-in (Me gusta, cola, dispositivos) y reglas automáticas de modo | No bloquea el 1.0 |

**Pruebas manuales obligatorias** (`docs/PRUEBAS.md`): rotar 180° el celular; recorte de pantalla; gesto Atrás desde el borde; deslizar mientras se mueve un fader; teclado en horizontal; reconexión tras apagar el WiFi; cambiar de modo y de app a la vez; Spotify sin abrir; cerrar y abrir Studio 10 veces y comprobar que no queda ningún proceso colgado.

---

## 14. Checklist final
- [ ] Todo el producto se llama VexaDeck y los nombres salen de `brand.json`.
- [ ] .NET 10 LTS; Core sin WinForms/WebView2; Studio en proceso separado que termina al cerrar la ventana.
- [ ] App Android nativa, **solo horizontal**, inmersiva, con 2 páginas por deslizamiento y Atrás coherente.
- [ ] Principal con widgets configurables desde Studio; **widget de Spotify (vía SMTC)** completo.
- [ ] Modos funcionando (selector, plantillas, migración de perfiles antiguos).
- [ ] Botonera con auto-switch por app y barra de telemetría minimalista inferior.
- [ ] Portapapeles instantáneo y alertas con vibración por severidad.
- [ ] Studio con diseñador de Home, editor de Botoneras, asignación por app y vista previa fiel.
- [ ] Varias PCs y USB funcionando; la config mostrada es la de la PC activa.
- [ ] Sistema visual "Obsidiana + Brasa" aplicado por igual en Android y Studio (tokens únicos, tests de capturas).
- [ ] Sin servicios propietarios en Android; fuentes e íconos con licencias registradas.
- [ ] Instalador y portable; APK firmado; `docs/RENDIMIENTO.md` con mediciones reales.
- [ ] Sin llamadas a internet salvo las dos opt-in descritas.

---

## 15. Fuera de alcance de esta versión
App iOS nativa (la PWA queda congelada) · retrato en Android · widgets de clima o cualquiera que requiera internet · login con Spotify para todos los usuarios · visualizador de audio · macros multi-acción · acceso por internet o servidor relay · auto-actualización · soporte Linux / macOS.

---

## Apéndice A — Conexión heredada (resumen de lo que debe existir; el repo puede ya tenerlo)
- **Identidad de la PC**: `serverId` (UUID), `pcName`, `pcColor`, `pcIcon`; `GET /api/ident` sin datos sensibles.
- **Emparejamiento**: QR `vexadeck://pair?v=2&sid=…&addr=…&port=47801&s=<secreto de un solo uso, 5 min>`; `pair2` con HMAC, clave de dispositivo derivada por HKDF **sin transmitirla**, guardada con DPAPI (PC) y Keystore (Android).
- **Sesión**: `hello2` → `challenge` → `auth`; sobres firmados `{n, p, m}` con contador estricto; `welcome` válido = PC verificada.
- **Descubrimiento**: último destino conocido → mDNS (`NsdManager`) → barrido `/api/ident` de la subred (solo por acción del usuario).
- **Hasta 5 PCs conectadas, 1 activa**, `view`/`resync`, caché por PC, cartel "Controlando: NOMBRE", bloqueo de toques de 250 ms, diálogos peligrosos con el nombre de la PC.
- **USB (Modo A, ADB)**: `adb reverse tcp:47801 tcp:47801`, `adb track-devices`, solo dispositivos aprobados, ADB **descargado solo con clic explícito** (no se redistribuye), instalar el APK y emparejar por cable. **Modo B (tethering)**: posterior, con regla de firewall acotada a la subred del adaptador USB.
- Candidatos de conexión en carrera con prioridad **USB > LAN** y conmutación sin cortes.

## Apéndice B — Ideas candidatas (**NO implementar sin confirmación del usuario**)
1. **Color ambiente de la carátula** (halo suave en el widget de música y, opcional, en el acento global) con `androidx.palette`.
2. **Modo reloj nocturno / Dock**: casi negro, reloj grande y música mínima; desplazamiento de píxeles anti *burn-in*.
3. **Visualizador de audio** en el widget de música (captura *loopback* en la PC y 16 bandas por el protocolo; cuesta CPU y ancho de banda).
4. **Íconos animados** (Lottie) en teclas con estado: el micrófono "respira" al estar activo.
5. **Medidores analógicos** (aguja) mate como estilo alternativo del widget de telemetría.
6. **Fondos por modo**: retícula, líneas topográficas o imagen propia.
7. **Pila de widgets** (deslizar vertical entre varios en el mismo espacio).
8. **Selector de modos tipo dial** (rueda 3D) como alternativa al revelado circular.
9. **Importar / exportar botoneras y modos** como archivo para compartir en la comunidad.
10. **Tarjeta "Mi setup"**: imagen compartible de la botonera con tu logotipo.
11. **Animación de arranque** más elaborada con el monograma de teclas ensamblándose.
12. **Widget "Atajos de la app activa"** que cambia solo con el auto-switch.
