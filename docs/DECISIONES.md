# Decisiones de implementación

## 2026-12-07 — Contexto automático (app → botonera → modo)

### Una sola fuente de verdad y un mensaje atómico
El contexto se decide en un `ContextResolver` puro y se guarda **por dispositivo** en
`ContextService`. El celular nunca deduce el contexto ni responde a un cambio con `mode.set`:
recibe `context.changed { seq, boardId, modeId, ... }` y aplica botonera y modo en una única
actualización. `seq` es monótono por dispositivo y los frames viejos se descartan. Los clientes
viejos siguen recibiendo `board.changed`/`mode.changed`, pero derivados del mismo resolver.

### `appMap` global en lugar de `appBoards` por modo
Una app asignada en un modo no existía para los demás y `board.match` era un segundo camino de
asignación. La config v4 vuelca ambos a `appMap` y los limpia (con backup y reporte de conflictos).
Las apps sin asignación usan `autoSwitch.fallback` (`keepMode` por defecto, `baseMode` para volver
al modo por defecto). El modo de cada tablero sigue mandando: `Board.modeId`.

### El candado manual se libera al cambiar de app
Un toque de modo en el celular ya no reescribe el modo global: arma un candado por dispositivo con
la app activa en ese momento. Mientras esa app siga en primer plano se respeta; al cambiar de app
vuelve a decidir el resolver. El pin de botonera sigue siendo un candado explícito y por dispositivo.

### Transitorios de Windows
La barra, el escritorio, Alt-Tab, el menú Inicio, la búsqueda y el propio VexaDeck no cambian el
contexto. Se detectan por proceso y por clase de ventana (`GetClassName`), porque `explorer.exe`
también es el Explorador de archivos real. El watcher ya resolvía ventanas UWP vía
`ApplicationFrameHost`.

### Traza opt-in
`--trace-context` o Studio → Sistema → «Registrar contexto» escriben `logs/context.trace.log`
(rotación a 2 MB). Es apagada por defecto para no generar I/O permanente.

### Verificación
24 tests de servidor (resolver, migración, servicio con dos celulares y ráfagas) y 4 de Android
(reducer). La migración se probó sobre una copia de la config real. La prueba con el APK en un
teléfono queda pendiente de hardware y está listada en `docs/DIAGNOSTICO-CONTEXTO.md`.

## 2026-12-07 — Modo en el celular, catálogo de apps y barra de telemetría

### El APK publicado era anterior al arreglo del modo
El log del Core mostraba el cambio correcto (`Botonera activa: chrome` seguido de
`Modo activo (auto): mode_normal`), pero el celular seguía en el modo anterior. El
motivo no estaba en el servidor: el APK del release se compiló el 6/12 a las 14:11
y el manejo de `modeId` en `board.changed` se agregó a la app en el commit de las
14:18, que nunca se empaquetó. Por eso el mixer (servidor) funcionaba y el modo
(que se aplica en el cliente) no. Se recompila el APK y, para que el modo no
dependa de un solo campo, la app también lo deduce de `board.modeId` en la
configuración y, si falta, del modo por defecto. La telemetría del Core se filtra
ahora por el modo del resolver y no por el `activeModeId` guardado en el
dispositivo, que quedaba viejo después de un cambio automático.

### El catálogo de apps no tiene tope
La lista de apps instaladas se ordena alfabéticamente y el panel de Studio
mostraba sólo las primeras 120 entradas, por eso terminaba en la «S» y XAMPP
(«X») nunca aparecía. El catálogo ya enumeraba el Menú Inicio completo y
`shell:AppsFolder`; el recorte era puramente de la vista y se quitó (el contenedor
ya tiene scroll propio).

## 2026-12-06 — Mezclador y modo por botonera

### Un solo hilo (MTA) para Core Audio
El mezclador devolvía cero apps y el log repetía `Interfaz no compatible
(0x80004002 E_NOINTERFACE)` al leer las sesiones. La causa no era la enumeración
de dispositivos: el Core arranca con `[STAThread]` y crea `MMDeviceEnumerator` y
los `MMDevice` ahí, pero el loop del mezclador y los handlers de WebSocket corren
en el thread pool (MTA); usar esos objetos COM desde otro apartamento falla. En
vez de crear un enumerador por llamada, todos los objetos de Core Audio viven en
un único hilo MTA propio de `AudioService` y cada método público encola su trabajo
ahí (con `GetAppSessions`, `audio.app` y el volumen maestro funcionando otra vez).

### La botonera decide el modo; sin modo asignado es Normal
El modo ya no depende de lo último que eligió el celular: al cambiar de botonera
el servidor toma `board.modeId` y, si la botonera no tiene uno (o el modo se
borró), usa el modo por defecto (Normal). `board.changed` resuelve ese mismo valor
antes de mandarse, y `welcome` usa el modo del resolver en lugar del
`activeModeId` guardado por dispositivo, que era el que devolvía un modo viejo
(por ejemplo Gaming) al reconectar.

## 2026-12-06 — Pantalla de encendido y arranque con Windows

### 12 segundos antes de ofrecer el encendido remoto
La app sigue reintentando la conexión como siempre; recién a los 12 s sin PC se
atenúa a negro y aparece un único botón de encendido. Es el tiempo que tarda un
arranque normal de Windows en levantar el Core, así que un reinicio rápido no
muestra la pantalla. El botón manda el paquete mágico de wake-on-LAN a la MAC que
la PC publica en `welcome.mac` y a la dirección de broadcast de la red; no hay
forma de encender una PC apagada por WiFi 2.4 GHz ajeno a la red ni por USB, y
eso queda dicho en la propia pantalla cuando falta la MAC.

### Inicio con Windows por clave Run del usuario
La tarea programada del instalador (`schtasks /sc onlogon`) podía no crearse sin
administrador y el ícono de la bandeja quedaba invisible. Ahora el instalador
escribe `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` con
`VexaDeck.exe --background`, Studio lo puede consultar/cambiar en caliente
(`GET/POST /api/admin/startup`) y la bandeja se re-registra cuando Explorer
recrea la barra (`TaskbarCreated`).

## 2026-12-05 — VexaDeck 2.0.0

### Versión 2.0.0 en lugar de 1.0.0
El blueprint cerraba en 1.0.0, pero el repositorio ya había publicado 1.1.2: bajar el
número rompe la comparación del instalador y la actualización del APK. Se usa **2.0.0**
para que la migración a Modos/widgets/app nativa sea monótona respecto de las versiones
ya distribuidas. `versionCode` 20000.

### Studio como app React servida por el Core
Studio no reutiliza el panel viejo (`wwwroot/admin.html`, JavaScript vanilla): se
escribió una app React + Vite (`studio-web/`) que consume la API de loopback y se
publica en `wwwroot/studio`. El panel viejo se conserva para funciones heredadas,
pero `/studio` también exige loopback en el middleware.

### La app Android no usa WebView
Se implementó en Kotlin + Compose con su propio cliente del protocolo v2/v3
(`V2Crypto.kt`, `VexaClient.kt`). La `deviceKey` se guarda cifrada con AES-GCM del
Android Keystore y los tests JVM corren los mismos vectores que el servidor.

### Firma del APK con una clave de release versionada
El release 2.0.0 se firmó, en un principio, con `signingConfigs.debug`. La clave de
depuración vive en `~/.android/debug.keystore` y cambia en cada máquina, así que el
APK del CI y el local tenían firmas distintas: instalar uno sobre el otro falla con
conflicto de firma, y el instalador queda rechazado sin más explicación. Ahora
`android/app/vexadeck-release.keystore` (alias `vexadeck`) se versiona a propósito y
`build.gradle` firma con v1/v2/v3; los secretos `-Pandroid.injected.signing.*` siguen
reemplazándola en el CI si están definidos. Como la firma cambió respecto del primer
APK publicado, hay que desinstalar una copia previa de 2.0.0 antes de instalar esta.

### Errores de compilación del scaffold
`android/app/build.gradle` tenía contenido Kotlin DSL en un archivo Groovy y el
`compileSdk` no se leía; se reescribió en Groovy. El instalador y `build.ps1` seguían
apuntando a `net8.0` y a `VexaDeck.Server.exe`: ahora publican `VexaDeck.exe` sobre
`net10.0-windows10.0.19041.0`.

### Alcance no implementado en esta versión
M8 (varias PCs simultáneas y USB/ADB dentro de la app nativa) y los tests de capturas
quedan documentados como pendientes en `docs/ESTADO-ACTUAL.md`; no se agregaron
funciones fuera del blueprint.

## 2026-12-04 — identidad visual y sitio

### El sistema visual vive en `design/tokens.json`
El sitio no inventa colores: `website/src/styles/global.css` declara en `@theme` los mismos valores
que `design/tokens.json`, para que Android y Studio puedan consumir la misma fuente cuando se
implementen. Se adoptó el sistema "Obsidiana + Brasa" del plan (`docs/PLAN-V1.md`, sección 10):
fondo obsidiana, un solo acento cálido y turquesa reservado a estados correctos.

### Las maquetas del sitio son vistas de diseño, no capturas
La app publicada sigue usando la interfaz anterior (perfiles y tema neón). Para no mostrar capturas
de una UI que ya no representa la identidad, la galería usa maquetas HTML construidas con los tokens
nuevos y el texto las presenta como "vista de diseño de la interfaz". Cuando la app nativa y Studio
existan, se reemplazan por capturas reales.

### Tipografía
Se empaquetaron Geist y Geist Mono (SIL OFL) como `woff2` en `website/public/fonts/`, sin CDN, para
cumplir la promesa de cero llamadas a internet del sitio y de la app.

## 2026-11-17 — v0.2.0

### M3: arrastrar y reposicionar sin `@dnd-kit`
El editor de grillas del panel es JavaScript vanilla alojado en `wwwroot/`, no React: usar
`@dnd-kit` habría exigido portar el editor completo a la app Vite. Se implementó con
Pointer Events (umbral de 6 px con mouse, pulsación larga de 150 ms en táctil), un clon
con `position: fixed` que hace de `DragOverlay` y las mismas reglas de `gridRules.js`
que el servidor replica en `GridService`. La API queda igual: mover, intercambiar,
rechazar si no cabe y resaltar el destino.

### M3: guardado y deshacer
Cada movimiento se persiste con `POST /api/admin/config` (escritura atómica por archivo
temporal + `File.Move` y backup `config.bak.json` en `ConfigService.Save`) y el servidor
difunde `config.updated` para que el celular se actualice sin reconectar. El deshacer
vive en memoria del panel: pila de hasta 20 copias de las páginas del perfil activo.

### M5: `InvariantGlobalization` no se activó
El resto de E2 se aplicó y midió, pero `InvariantGlobalization` quedó en `false`:
`AppCatalogService` ordena con `StringComparer.CurrentCultureIgnoreCase` y la UI y los
logs formatean fechas y números en español. El servidor idle quedó en 8,8 MB, así que la
ganancia potencial no justificaba el riesgo de cambiar textos y ordenamientos.

### M5: `System.GC.ConserveMemory=3`
Se eligió el valor bajo del rango sugerido (3–5). VexaDeck prioriza la latencia de
actions (< 50 ms) sobre el último megabyte: valores más agresivos ceden CPU al GC.

### M5: E4 acotado a lo que aporta
La telemetría se serializa una vez por tick para todos los clientes y cada cliente omite
el frame si el anterior sigue en vuelo (descarta lo atrasado en vez de acumularlo). No se
reemplazó la serialización por `Utf8JsonWriter` con buffers propios: el payload ronda los
300 bytes por segundo y el cambio no aportaba memoria pero sí riesgo sobre el protocolo.

### M5: el entorno de WebView2 se libera con el control
`CoreWebView2Environment` no expone `Dispose` en el SDK 1.0.4314.35. Al destruir el
control se libera `CoreWebView2` y el entorno nativo se cierra con él; el
`UserDataFolder` se conserva para no perder estado al reabrir.

## 2026-11-16

### M1 & M2: Esqueleto, Red Local y Certificados

- El panel de escritorio usa una sola UI web alojada por Kestrel y embebida mediante WebView2 sin duplicar código nativo.
- El puerto 47801 limita las conexiones a rangos privados y loopback; el 47802 escucha solo en loopback. El panel de administración se bloquea por IP en los puertos LAN con `403 Forbidden`.
- Autoridad Certificadora (CA) local creada mediante `CertificateService` con exportación de `ca.crt` y generación dinámica de certificados de servidor con Subject Alternative Name (SAN) para todas las IPs locales detectadas.
- Emparejamiento por código QR de un solo uso con 5 minutos de validez. Tokens almacenados únicamente como hash SHA-256.

### M3: Telemetría y Cliente Base PWA

- Telemetría implementada con LibreHardwareMonitor en C# para CPU/GPU y contadores de red pasivos vía `NetworkInterface.GetIPv4IPv6Statistics()`.
- Cliente móvil desarrollado con React 18, Vite, TypeScript y Tailwind CSS, con soporte para layout horizontal (4x3 + 2 medidores por lado) y vertical (2x2 arriba + 3x4).

### M4: Acciones, Atajos y Audio

- Simulación de teclas físicas mediante `SendInput` con soporte para hotkeys complejas (`ctrl+shift+esc`, `win+d`, etc.) y texto Unicode arbitrario.
- Control de audio WASAPI con NAudio: volumen maestro y mutear con callback en tiempo real (`AudioEndpointVolumeNotificationDelegate`) para sincronización bidireccional.

### M5: Detección y Cambio Automático de Perfiles

- Detección de ventana activa mediante hook nativo `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` con debounce de 150 ms para evitar sobrecarga.
- Manejo especial de apps UWP: cuando la ventana principal pertenece a `ApplicationFrameHost.exe`, se enumera la jerarquía de ventanas hijas con `EnumChildWindows` para obtener el proceso real.
- Servicio de íconos (`IconService`): extracción de íconos de ejecutables en formato PNG 128x128 con caché por hash SHA-256 en `<DataDir>\icons\`.

### M6: Utilidades y Seguridad

- Portapapeles bidireccional con listener Win32 `AddClipboardFormatListener` alojado en un hilo STA en segundo plano sin ventana visible. Historial limitado a 10 entradas y solo en memoria (nunca se escribe a disco).
- Integración con Windows Media Controls (GSMTC) para widget _Now Playing_ y extracción de carátula de álbum.
- Ejecución estricta de scripts: whitelist limitada a archivos `.vbs` dentro de `<DataDir>\scripts\` y validación anti-path traversal con `Path.GetFullPath`.

### M7: Panel de Configuración

- Panel visual interactivo con editor de grilla, selector de páginas, modal de edición de botones, vinculación rápida de procesos a perfiles y exportación/importación de `config.json`.
- Notificación reactiva: todo cambio guardado en el admin emite un broadcast `config.updated` sobre WebSocket a todos los clientes móviles conectados.

### M8: Pulido, Alertas y OLED

- Alertas de temperatura de CPU y GPU (>85°C) con pulso visual rojo y vibración de alta intensidad con cooldown de 30 segundos.
- Modo OLED con fondo `#000` y atenuación de pantalla por inactividad tras 1, 3 o 5 minutos con despertar al primer toque sin ejecutar comandos.
- Modo reordenar botones desde el móvil mediante pulsación larga (600 ms) y animación de wobble.

### M9: Instalador y Empaquetado

- Script Inno Setup 6 (`installer/VexaDeck.iss`) para instalación desatendida con creación de reglas de firewall y tarea programada de inicio con privilegios elevados (`schtasks /rl highest`).
- Versión portable con detección de `portable.flag`.
- Script de automatización integral `installer/build.ps1` que compila frontend, publica backend y genera el instalador y zip portable.

---

## Ronda 2 del contexto (2026-12-07)

- **Un escritor por conexión, no solo un candado**: el contador firmado se asigna dentro del `SendAsync` de un único `RunWriterAsync` alimentado por `OutboundChannel`. Así el orden del cable y el del contador no pueden discrepar aunque la telemetría y el contexto salgan de hilos distintos (J6).
- **Los mensajes de control nunca se descartan**: `OutboundChannel` limita a uno la telemetría pendiente y encola siempre `welcome`, `context.changed`, `config.updated`, `alert` y `context.ack` (J7).
- **`epoch` en el contexto**: el `seq` es monótono dentro de una sesión del Core, no entre reinicios. El celular adopta el `epoch` de cada `welcome` y reinicia `lastSeq`; con otro `epoch` acepta un `seq` menor (J10).
- **El hook tiene hilo y bucle propios** (independiente de la bandeja y de Studio) y **sondeo de respaldo cada 500 ms**; el delegado se deja en una raíz estática (J1–J3). En la versión anterior el hook vivía en el hilo de la bandeja, que sí bombea mensajes: no era la causa del fallo, pero dependía de ese detalle.
- **`context.ack` después de dibujar**: el servidor deja de adivinar si el celular aplicó el cambio; registra `applied`, el `seq`, el `epoch` y el motivo del descarte en la misma línea de tiempo (`corrId`) que la detección.
- **El reducer valida ids**: un `boardId`/`modeId` que el celular no conoce se descarta con motivo, se confirma con `applied=false` y se pide `resync` en vez de ignorarlo en silencio (J14).
- **Vectores compartidos en `protocol/vectors/`**: un solo archivo lo escribe C# y lo parsea Kotlin con el deserializador real, para que un renombre no rompa solo un lado (J11).
- **El autotest no se marca como validado sin teléfono**: `docs/DIAGNOSTICO-CONTEXTO-R2.md` separa lo probado en esta PC de lo que falta en hardware.

---

## v0.3.0

- **App Android con Expo + WebView**: se reutiliza el cliente web dentro del APK en lugar de reescribir la UI en React Native. Todo lo nuevo del cliente aparece automáticamente en la app.
- **Red en la capa nativa**: el WebView no abre sockets; el bridge JSON es la única vía. Así el APK controla reconexión, USB y Wake-on-LAN.
- **`ws://` con mensajes firmados**: no se instala ninguna CA en el celular. Se acepta que el contenido no viaje cifrado y se documenta la limitación en README/SECURITY.
- **`applicationId` en un solo lugar**: `mobile/app.config.ts` exporta `APPLICATION_ID`.
- **mDNS sin dependencia**: se implementó un responder mínimo de `_vexadeck._tcp.local` en lugar de sumar una librería, para no crecer el instalador ni arriesgar incompatibilidades.
- **USB con ADB opt-in**: ADB nunca se redistribuye; se descarga solo si el usuario toca el botón, desde `dl.google.com`.
- **Wake-on-LAN desde la app** (pedido explícito del usuario, aunque el documento lo dejaba fuera de alcance): el magic packet lo envía el celular por UDP a los broadcasts locales, porque el servidor está apagado cuando hace falta. Requiere la MAC, que se entrega en el QR de emparejamiento.
- **Límite de 5 conexiones simultáneas**: la app conecta las primeras cinco PCs emparejadas; las demás quedan offline hasta que se las active.
- **Vectores compartidos**: en vez de un proyecto xUnit nuevo, la verificación C# vive en `--verify-v2` y se ejecuta con el mismo JSON que usa Jest.
- **USB Modo B (tethering) queda para 0.3.1**: el Modo A por ADB cubre el caso principal y no requiere activar el anclaje cada vez. El modo B necesita reglas de firewall por subred del adaptador RNDIS y pruebas en hardware variado.
- **El APK no se compiló en este entorno**: no hay Android SDK ni JDK 17 acá. El código, el workflow y la documentación quedan listos; el primer APK firmado sale del workflow `release-android` o de `docs/ANDROID.md`.
