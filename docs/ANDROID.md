# VexaDeck para Android

La app es **nativa**: Kotlin + Jetpack Compose, sin WebView, sin Google Play
Services y sin Firebase. Habla el protocolo v3 sobre el canal firmado v2 por
`wss://<pc>:47800/ws2` (LAN) o por el reverse de ADB cuando usás el cable.

- `applicationId`: `app.vexadeck.android` (`android/app/build.gradle`).
- `minSdk 26` (Android 8.0), `targetSdk 35`, `compileSdk 35`.
- Solo horizontal (`sensorLandscape`), inmersiva y con pantalla siempre
  encendida mientras la app está en primer plano.

## Estructura

```
android/
├─ app/src/main/java/app/vexadeck/android/
│  ├─ MainActivity.kt          actividad única, barras ocultas
│  ├─ data/Models.kt           contrato del AppConfig v3
│  ├─ data/HostStore.kt        PCs emparejadas + Keystore
│  ├─ net/V2Crypto.kt          HKDF, HMAC y sobre firmado
│  ├─ net/VexaClient.kt        WebSocket, emparejamiento y mensajes v3
│  └─ ui/                      Compose: Principal, Botonera, utilidades
├─ app/src/test/               vectores del protocolo (JVM)
└─ app/src/main/res/font/      Geist y Geist Mono (SIL OFL)
```

## Compilación

Requisitos: JDK 17 y Android SDK con la plataforma 35 y build-tools 35.
`android/local.properties` ya apunta al SDK local en Windows.

```bash
cd android
./gradlew assembleDebug     # APK de depuración
./gradlew assembleRelease   # APK de release (firma de depuración por defecto)
./gradlew testDebugUnitTest # vectores del protocolo
```

Salida: `android/app/build/outputs/apk/release/app-release.apk`.

Para firmar con la keystore de release, pasá las propiedades inyectadas (las
mismas que usa el CI):

```bash
./gradlew assembleRelease \
  -Pandroid.injected.signing.store.file="$KEYSTORE_PATH" \
  -Pandroid.injected.signing.store.password="$KEYSTORE_PASSWORD" \
  -Pandroid.injected.signing.key.alias=vexadeck \
  -Pandroid.injected.signing.key.password="$KEY_PASSWORD"
```

**Guardá la keystore fuera del repositorio.** Si se pierde, Android rechaza las
actualizaciones sobre el mismo `applicationId`.

## Tests

`./gradlew testDebugUnitTest` corre `V2CryptoTest` contra
`docs/protocol-v2-vectors.json` (copiado a `app/src/test/resources`). Es el
mismo archivo que verifica el servidor con `VexaDeck.exe --verify-v2`, así que
un cambio de protocolo rompe los dos lados.

## Permisos

| Permiso | Uso |
|---|---|
| `INTERNET` | WebSocket a la PC en la LAN |
| `ACCESS_NETWORK_STATE` / `ACCESS_WIFI_STATE` | detectar cambios de red |
| `CHANGE_WIFI_MULTICAST_STATE` | mDNS (previsto) |
| `CAMERA` | escanear el QR de emparejamiento; se pide al abrir el escáner |
| `VIBRATE` | háptico y alertas |

No hay ubicación, contactos, almacenamiento ni notificaciones.

## Seguridad

- La `deviceKey` se deriva con HKDF del secreto del QR y se guarda cifrada con
  una clave AES-GCM del **Android Keystore** (nunca sale del dispositivo).
- Los mensajes viajan en sobres firmados con HMAC-SHA256 y contador estricto:
  un mensaje repetido, salteado o alterado cierra la conexión.
- `ws://` no cifra el contenido: alguien en la misma red podría leer telemetría
  o el portapapeles, pero **no puede ejecutar acciones ni suplantar a la PC**.
  Para cifrado total, usá la PWA por HTTPS o una VPN (Tailscale/WireGuard).
- El portapapeles PC→celular está desactivado por defecto.

## Instalación

1. Descargá `VexaDeck-Android.apk` desde el release.
2. Al abrirlo, Android pide **"Permitir instalar apps de esta fuente"**.
3. En Studio: **Dispositivos → Emparejar por QR**.
4. En la app: escaneá el QR (o pegá el enlace). El enlace vence a los 5 minutos
   y se usa una sola vez.
