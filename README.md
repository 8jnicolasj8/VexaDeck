# VexaDeck 🎛️

Botonera macro local y monitor de telemetría por LAN para Windows. Convierte cualquier celular o tablet en un Stream Deck personal con cero dependencias en la nube y privacidad absoluta.

![VexaDeck](docs/assets/vexadeck-logo.png)

## ✨ Características principales

- **100% Local & Privado**: Sin cuentas, sin nube, sin telemetría ni analítica en internet. Todo el tráfico corre en tu red Wi-Fi local.
- **Conexión Segura (HTTPS/WSS)**: Autoridad de Certificación (CA) local propia con certificados SAN dinámicos para tus IPs locales. Emparejamiento por código QR de un solo uso.
- **App Android nativa**: Kotlin + Jetpack Compose, solo horizontal e inmersiva. Dos pantallas por deslizamiento (Principal y Botonera), emparejamiento por QR, protocolo firmado y reconexión automática. Sin WebView, sin Google Play Services.
- **Modos**: Normal, Gaming y Creación agrupan pantalla principal, botoneras por app, barra de telemetría y color de acento. El modo activo se guarda por dispositivo.
- **Pantalla Principal con widgets**: Reproduciendo (carátula, título, artista, álbum, progreso y controles), Reloj, Telemetría, Mixer, App activa, Teclas rápidas, Salida de audio, Portapapeles y Temporizador.
- **Auto-Switching por app**: Detección pasiva en tiempo real (`SetWinEventHook`) del programa enfocado en Windows (VS Code, Spotify, juegos, terminal); la botonera cambia sola.
- **Telemetría en Vivo**: LibreHardwareMonitor (carga y temperatura de CPU/GPU, memoria RAM y red) con barra minimalista de 6 métricas y alertas por umbral.
- **Acciones y Multimedia**: Atajos de teclado (`hotkey`), volumen maestro y por aplicación (WASAPI), salidas de audio, toggles sincronizados y widget **Reproduciendo vía SMTC** (Spotify de escritorio y cualquier reproductor, sin cuentas ni Premium).
- **Portapapeles Bidireccional**: Envía y recibe texto entre el celular y la PC al instante con historial de los últimos 10 elementos en memoria.
- **Scripts Seguros (.vbs)**: Ejecución de scripts locales con lista blanca estricta y protección contra path-traversal.
- **VexaDeck Studio**: ventana de escritorio propia (proceso separado sobre WebView2) con diseñador de pantalla principal 12×6, editor de botoneras y páginas, asignación app → botonera, telemetría y alertas, dispositivos y sistema.

### Novedades en 2.0.0
- **App Android nativa** con Modos, widgets y barra de telemetría; reemplaza el shell Expo con WebView.
- **VexaDeck Studio** rediseñado, con vista previa del celular y guardado automático.
- **Core y Studio separados**: cerrar Studio libera WebView2 y deja el servidor liviano en la bandeja.
- **.NET 10 LTS** y configuración v3 con migración automática desde perfiles.
- **Reproduciendo por SMTC**: sin login de Spotify; funciona con cualquier reproductor de Windows.

El historial completo de versiones está en [`CHANGELOG.md`](CHANGELOG.md).

---

## 🚀 Instalación y Uso

### Opción 1: Instalador oficial (Recomendada)
Descargá `VexaDeck-Setup-1.1.1.exe` desde la sección de lanzamientos o compilalo con el script de empaquetado.
- Configura automáticamente la tarea programada sin UAC para arrancar con Windows.
- Crea las reglas necesarias en el Firewall de Windows para red privada.
- Te permite elegir la carpeta donde se almacenan tus datos y configuraciones.

### Opción 2: Versión Portable
Descargá y descomprimí `VexaDeck-1.1.1-portable.zip` en cualquier carpeta o pendrive. Los datos se guardan en la subcarpeta local `data/`.

### Opción 3: App Android
Descargá `VexaDeck-Android.apk` desde el release, aceptá "instalar apps de esta fuente" y escaneá el QR de **Panel → Emparejar → Android (app)**. Requiere Android 8 o superior y no necesita ningún certificado. Detalles de compilación y firma en [`docs/ANDROID.md`](docs/ANDROID.md).

---

## 🛠️ Compilación desde el código fuente

### Requisitos
- Windows 10 (versión 2004+) o Windows 11
- .NET 8 SDK
- Node.js 18+ y npm
- Inno Setup 6 (opcional, para compilar el instalador `.exe`)

### Pasos de compilación rápida

Ejecutá el script de build integral:
```powershell
powershell -ExecutionPolicy Bypass -File installer/build.ps1
```

Este script compila la PWA y **VexaDeck Studio**, publica el servidor .NET auto-contenido y genera el portable `.zip`, el instalador `VexaDeck-Setup-2.0.0.exe` y `SHA256SUMS.txt` en `dist/`.

Para la app Android hace falta JDK 17 y el Android SDK (plataforma 35):
```bash
cd android && ./gradlew assembleRelease
# APK: android/app/build/outputs/apk/release/app-release.apk
```

Con `VexaDeck.exe` corriendo, Studio se abre en `http://127.0.0.1:47802/studio/` (sólo loopback).

---

## 📂 Estructura del Proyecto

```
VexaDeck/
├── server/              # Core .NET 10 (Kestrel, WASAPI, sensores, SMTC, Tray, Studio)
│   └── src/VexaDeck.Server/
├── studio-web/          # VexaDeck Studio (React, TypeScript, Vite, Zustand)
├── android/             # App Android nativa (Kotlin + Jetpack Compose)
├── web/                 # PWA congelada (React, TypeScript, Vite, Tailwind)
├── mobile/              # Shell Expo histórico (ya no se compila)
├── installer/           # Script Inno Setup 6 y build.ps1
├── website/             # Sitio oficial (Astro + Tailwind)
├── design/               # Tokens, marca e inspiración visual
├── docs/                # Documentación técnica, plan y arquitectura
└── marketing/           # Material de lanzamiento
```

---

## 📖 Documentación adicional

- [English Documentation (README.en.md)](README.en.md)
- [Estado actual y plan v1 (docs/ESTADO-ACTUAL.md)](docs/ESTADO-ACTUAL.md)
- [Arquitectura del Sistema (docs/ARQUITECTURA.md)](docs/ARQUITECTURA.md)
- [Protocolo WebSocket y Seguridad (docs/PROTOCOLO.md)](docs/PROTOCOLO.md)
- [Política de Seguridad (SECURITY.md)](SECURITY.md)
- [Avisos de Terceros y Licencias (THIRD-PARTY-NOTICES.md)](THIRD-PARTY-NOTICES.md)
- [Guía de Contribución (CONTRIBUTING.md)](CONTRIBUTING.md)

---

## 📄 Licencia

Este proyecto está bajo la Licencia MIT. Consultá el archivo [LICENSE](LICENSE) para más detalles.
