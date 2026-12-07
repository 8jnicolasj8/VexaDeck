package app.vexadeck.android.ui

import android.app.Application
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import app.vexadeck.android.data.AlertEvent
import app.vexadeck.android.data.AppConfig
import app.vexadeck.android.data.HostStore
import app.vexadeck.android.data.Mode
import app.vexadeck.android.data.PairedHost
import app.vexadeck.android.data.Welcome
import app.vexadeck.android.net.LinkState
import app.vexadeck.android.net.PairLink
import app.vexadeck.android.net.VexaClient
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.put

class VexaViewModel(application: Application) : AndroidViewModel(application) {

    private val store = HostStore(application)
    val client = VexaClient(store, viewModelScope)

    val hosts = MutableStateFlow<List<PairedHost>>(emptyList())
    val activeHost = MutableStateFlow<PairedHost?>(null)

    val welcome: StateFlow<Welcome?> = client.welcome
    val status = client.status
    val telemetry = client.telemetry
    val media = client.media
    val states = client.states
    val clipboard = client.clipboard
    val foreground = client.foreground
    val audioApps = client.audioApps
    val diagnostics = client.diagnostics

    private val _alerts = MutableStateFlow<List<AlertEvent>>(emptyList())
    val alerts: StateFlow<List<AlertEvent>> = _alerts.asStateFlow()

    private val _toast = MutableSharedFlow<String>(extraBufferCapacity = 4)
    val toast = _toast.asSharedFlow()

    val pairing = MutableStateFlow<String?>(null)
    val pairingError = MutableStateFlow<String?>(null)

    private var mutedUntil = 0L

    init {
        viewModelScope.launch {
            hosts.value = store.hosts()
            val active = store.active()
            activeHost.value = active
            if (active != null) client.connect(active)
        }
        // The PC MAC arrives with the welcome: keep it so the wake screen can
        // power the machine on even after a reboot of the phone.
        viewModelScope.launch {
            client.welcome.collect { welcome ->
                val host = activeHost.value ?: return@collect
                val mac = welcome?.mac ?: return@collect
                if (host.mac == mac) return@collect
                val updated = host.copy(mac = mac)
                store.save(updated)
                activeHost.value = updated
                hosts.value = store.hosts()
            }
        }
        viewModelScope.launch {
            client.alerts.collect { alert ->
                val now = System.currentTimeMillis()
                if (now < mutedUntil) return@collect
                _alerts.value = (_alerts.value + alert).takeLast(20)
                launch {
                    delay(5_000L)
                    dismissAlert(alert)
                }
            }
        }
        viewModelScope.launch {
            client.messages.collect { _toast.tryEmit(it) }
        }
    }

    val config: AppConfig
        get() = welcome.value?.config ?: AppConfig()

    val activeMode: Mode?
        get() {
            val cfg = config
            val welcome = welcome.value ?: return cfg.modes.firstOrNull()
            // The board decides the mode; `activeModeId` is what the PC resolved
            // for it, and the board's own mode covers Cores that omit the field.
            val boardModeId = cfg.boards.firstOrNull { it.id == welcome.activeBoardId }?.modeId
            val id = welcome.activeModeId ?: boardModeId ?: cfg.defaultModeId
            return cfg.modes.firstOrNull { it.id == id }
                ?: cfg.modes.firstOrNull { it.id == cfg.defaultModeId }
                ?: cfg.modes.firstOrNull()
        }

    val board: app.vexadeck.android.data.Board?
        get() {
            val mode = activeMode ?: return null
            val welcome = welcome.value
            val id = welcome?.activeBoardId
                ?: mode.deck.defaultBoardId
                ?: config.defaultBoardId
            return config.boards.firstOrNull { it.id == id }
                ?: config.boards.firstOrNull { it.id == mode.deck.defaultBoardId }
                ?: config.boards.firstOrNull()
        }

    val online: Boolean
        get() = status.value.state == LinkState.Connected

    /** Sends the wake-on-LAN magic packet to the paired PC. */
    fun wakeOnLan() {
        val host = activeHost.value
        val mac = welcome.value?.mac ?: host?.mac
        val sent = app.vexadeck.android.net.WakeOnLan.send(mac, host?.addresses ?: emptyList())
        _toast.tryEmit(
            if (sent) "Encendiendo ${host?.name ?: "la PC"}…"
            else "No pude mandar el encendido: falta la MAC o no estás en la misma WiFi."
        )
    }

    fun pair(link: PairLink, deviceName: String = android.os.Build.MODEL ?: "Android") {
        viewModelScope.launch {
            pairing.value = "Conectando con ${link.name}…"
            pairingError.value = null
            try {
                val host = withContext(Dispatchers.IO) { client.pair(link, deviceName) }
                hosts.value = store.hosts()
                activeHost.value = host
                pairing.value = null
                client.connect(host)
            } catch (ex: Exception) {
                pairing.value = null
                pairingError.value = ex.message ?: "No se pudo emparejar."
            }
        }
    }

    fun pairFromText(text: String) {
        val link = PairLink.parse(text)
        if (link == null) {
            pairingError.value = "El enlace no es válido. Copiá el que muestra la PC."
            return
        }
        pair(link)
    }

    fun connect(host: PairedHost) {
        viewModelScope.launch {
            store.markActive(host.serverId)
            activeHost.value = host
            client.connect(host)
        }
    }

    fun connectActive() {
        activeHost.value?.let { client.connect(it) }
    }

    fun forget(host: PairedHost) {
        viewModelScope.launch {
            store.remove(host.serverId)
            hosts.value = store.hosts()
            if (activeHost.value?.serverId == host.serverId) {
                val next = hosts.value.firstOrNull()
                activeHost.value = next
                if (next != null) client.connect(next) else client.disconnect()
            }
        }
    }

    fun setMode(modeId: String) = client.setMode(modeId)

    fun sendAction(buttonId: String, value: kotlinx.serialization.json.JsonElement? = null) =
        client.sendAction(buttonId, value)

    fun directAction(kind: String, params: Map<String, Any?>) {
        val obj = kotlinx.serialization.json.buildJsonObject {
            put("kind", kind)
            put("params", kotlinx.serialization.json.buildJsonObject {
                params.forEach { (key, value) ->
                    when (value) {
                        is Number -> put(key, value.toDouble())
                        is Boolean -> put(key, value)
                        is String -> put(key, value)
                    }
                }
            })
        }
        client.sendAction("", obj)
    }

    fun setMasterVolume(value: Int) = client.sendAction("", kotlinx.serialization.json.buildJsonObject {
        put("kind", "volume.master")
        put("params", kotlinx.serialization.json.buildJsonObject { put("value", value) })
    })

    fun toggleMute(target: String = "audio") = client.sendAction("", kotlinx.serialization.json.buildJsonObject {
        put("kind", "mute.toggle")
        put("params", kotlinx.serialization.json.buildJsonObject { put("target", target) })
    })

    fun mediaCommand(cmd: String, value: Double? = null) = client.mediaCommand(cmd, value)

    fun setAppVolume(process: String, value: Int) = client.setAppVolume(process, value)

    fun setAppMute(process: String, muted: Boolean) = client.setAppMute(process, muted)

    fun sendClipboard(text: String, paste: Boolean) = client.sendClipboard(text, paste)

    fun requestClipboard() = client.requestClipboardHistory()

    fun pinBoard(boardId: String?) = client.pinBoard(boardId)

    fun resync() = client.requestResync()

    fun dismissAlert(alert: AlertEvent) {
        _alerts.value = _alerts.value.filterNot { it.receivedAt == alert.receivedAt && it.text == alert.text }
    }

    fun clearAlerts() {
        _alerts.value = emptyList()
    }

    fun muteAlerts(minutes: Int = 30) {
        mutedUntil = System.currentTimeMillis() + minutes * 60_000L
        _alerts.value = emptyList()
    }

    fun toast(text: String) {
        _toast.tryEmit(text)
    }

    fun reconnect() = client.reconnect()

    fun disconnect() = client.disconnect()

    val currentBoardName: StateFlow<String?> = kotlinx.coroutines.flow.combine(welcome, hosts) { w, _ ->
        w?.activeBoardId
    }.stateIn(viewModelScope, SharingStarted.Eagerly, null)
}
