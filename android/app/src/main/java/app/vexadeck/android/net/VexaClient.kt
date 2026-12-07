package app.vexadeck.android.net

import app.vexadeck.android.BuildConfig
import app.vexadeck.android.data.AlertEvent
import app.vexadeck.android.data.ContextReducer
import app.vexadeck.android.data.ContextResult
import app.vexadeck.android.data.HostStore
import app.vexadeck.android.data.KeyVault
import app.vexadeck.android.data.MediaState
import app.vexadeck.android.data.PairedHost
import app.vexadeck.android.data.ProtocolJson
import app.vexadeck.android.data.Telemetry
import app.vexadeck.android.data.Welcome
import java.net.URI
import java.net.URLDecoder
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.longOrNull
import kotlinx.serialization.json.put
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener

/** Everything a QR / deep link carries. */
data class PairLink(
    val serverId: String,
    val name: String,
    val color: String,
    val addresses: List<String>,
    val port: Int,
    val secret: String,
    val mac: String? = null,
    val expiresAt: Long = 0,
) {
    companion object {
        private val schemes = setOf("vexadeck", "http", "https")

        /** Accepts vexadeck://pair?... and the plain link the PC shows. */
        fun parse(raw: String): PairLink? {
            val text = raw.trim()
            if (text.isEmpty()) return null
            val uri = runCatching { URI(text.replace("vexadeck://pair", "https://pair.local")) }.getOrNull() ?: return null
            if (uri.scheme !in schemes && !text.startsWith("vexadeck:")) return null
            val params = parseQuery(uri.rawQuery ?: text.substringAfter('?', ""))
            val serverId = params["sid"] ?: return null
            val secret = params["s"] ?: return null
            val addresses = (params["addr"] ?: params["address"] ?: "")
                .split(",")
                .map { it.trim() }
                .filter { it.isNotEmpty() }
            return PairLink(
                serverId = serverId,
                name = params["name"] ?: "PC",
                color = params["color"] ?: "#FF7A3D",
                addresses = if (addresses.isEmpty()) listOf("127.0.0.1") else addresses,
                port = params["port"]?.toIntOrNull() ?: 47801,
                secret = secret,
                mac = params["mac"],
                expiresAt = params["exp"]?.toLongOrNull() ?: 0,
            )
        }

        private fun parseQuery(query: String): Map<String, String> =
            query.split('&').mapNotNull { pair ->
                if (pair.isBlank()) return@mapNotNull null
                val key = pair.substringBefore('=')
                val value = pair.substringAfter('=', "")
                runCatching { key to URLDecoder.decode(value, "UTF-8") }.getOrNull()
            }.toMap()
    }
}

data class ContextDiagMessage(val at: Long, val type: String, val result: String)

/** What the phone actually received and drew; shown in Ajustes → Diagnóstico. */
data class ContextDiagnostics(
    val clientVersion: String = "",
    val serverVersion: String = "",
    val caps: List<String> = emptyList(),
    val epoch: String = "",
    val lastSeq: Int = -1,
    val lastBoardId: String = "",
    val lastModeId: String = "",
    val lastContextAt: Long = 0,
    val lastAck: String = "",
    val messages: List<ContextDiagMessage> = emptyList(),
)

enum class LinkState { Idle, Connecting, Pairing, Authenticating, Connected, Offline, Error }

data class LinkStatus(
    val state: LinkState = LinkState.Idle,
    val latencyMs: Int? = null,
    val hostName: String? = null,
    val hostColor: String = "#FF7A3D",
    val message: String? = null,
    val transport: String = "lan",
)

class PairingException(message: String) : Exception(message)

/**
 * The only networking in the app: one signed WebSocket to the active PC.
 * Nothing here talks to the internet, and no command is ever sent while the
 * socket is down (the UI reads [status] before enabling keys).
 */
class VexaClient(
    private val hostStore: HostStore,
    private val scope: CoroutineScope,
) {
    private val http = OkHttpClient.Builder()
        .pingInterval(20, TimeUnit.SECONDS)
        .connectTimeout(4, TimeUnit.SECONDS)
        .readTimeout(0, TimeUnit.MILLISECONDS)
        .build()

    private val json = ProtocolJson

    private val _status = MutableStateFlow(LinkStatus())
    val status: StateFlow<LinkStatus> = _status.asStateFlow()

    private val _welcome = MutableStateFlow<Welcome?>(null)
    val welcome: StateFlow<Welcome?> = _welcome.asStateFlow()

    private val _telemetry = MutableStateFlow(Telemetry())
    val telemetry: StateFlow<Telemetry> = _telemetry.asStateFlow()

    private val _media = MutableStateFlow(MediaState())
    val media: StateFlow<MediaState> = _media.asStateFlow()

    private val _states = MutableStateFlow<Map<String, JsonElement>>(emptyMap())
    val states: StateFlow<Map<String, JsonElement>> = _states.asStateFlow()

    private val _clipboard = MutableStateFlow<String?>(null)
    val clipboard: StateFlow<String?> = _clipboard.asStateFlow()

    private val _foreground = MutableStateFlow(app.vexadeck.android.data.ForegroundInfo())
    val foreground: StateFlow<app.vexadeck.android.data.ForegroundInfo> = _foreground.asStateFlow()

    private val _audioApps = MutableStateFlow<List<app.vexadeck.android.data.AudioApp>>(emptyList())
    val audioApps: StateFlow<List<app.vexadeck.android.data.AudioApp>> = _audioApps.asStateFlow()

    private val _alerts = MutableSharedFlow<AlertEvent>(extraBufferCapacity = 8)
    val alerts = _alerts.asSharedFlow()

    private val _messages = MutableSharedFlow<String>(extraBufferCapacity = 8)
    val messages = _messages.asSharedFlow()

    private val _diagnostics = MutableStateFlow(ContextDiagnostics())
    val diagnostics: StateFlow<ContextDiagnostics> = _diagnostics.asStateFlow()

    private val clientVersion = BuildConfig.VERSION_NAME
    private val clientBuild = BuildConfig.VERSION_CODE.toString()
    private val caps = listOf("context")

    private var socket: WebSocket? = null
    private var outbound: SignedChannel? = null
    private var inbound: SignedChannel? = null
    private var phase = Phase.Idle
    private var host: PairedHost? = null
    private var nonceC: String = ""
    /** Last context sequence applied; anything older is stale and ignored. */
    private var lastContextSeq: Int = -1
    /** Core session of the last welcome; a change restarts the sequence (J10). */
    private var serverEpoch: String = ""
    private var deviceKey: ByteArray? = null
    private var sessionKey: ByteArray? = null
    private var reconnectJob: Job? = null
    private var pingJob: Job? = null
    private var attempt = 0
    private var addressIndex = 0
    private var explicitClose = false
    private var pingSentAt = 0L

    /**
     * Inbound frames go through one consumer: the signed channel only accepts
     * counter = previous + 1, so two frames handled in parallel would look like
     * a forge/replay and drop the socket.
     */
    private val frames = Channel<String>(Channel.UNLIMITED)

    /** Keeps signing and sending atomic so wire order matches the counter order. */
    private val sendLock = Any()

    init {
        _diagnostics.value = ContextDiagnostics(clientVersion = "$clientVersion ($clientBuild)", caps = caps)
        scope.launch(Dispatchers.IO) {
            for (text in frames) handleFrame(text)
        }
    }

    private enum class Phase { Idle, Hello, Auth, Open }

    // ---------------------------------------------------------------- pairing

    /** Pairs with the PC in the link and returns the stored host. */
    suspend fun pair(link: PairLink, deviceName: String): PairedHost = withContext(Dispatchers.IO) {
        val deviceId = hostStore.deviceId()
        val secret = V2.fromB64(link.secret)
        var lastError: Exception? = null

        for (address in link.addresses) {
            try {
                val pairSocket = BlockingSocket(address, link.port)
                val nonceC = V2.randomB64(16)
                val proof = V2.hmacB64(secret, "pair|${link.serverId}|$deviceId|$nonceC")
                pairSocket.send(
                    buildJsonObject {
                        put("v", 2)
                        put("t", "pair2")
                        put("d", buildJsonObject {
                            put("deviceId", deviceId)
                            put("deviceName", deviceName.take(64))
                            put("nonceC", nonceC)
                            put("proof", proof)
                        })
                    }.toString()
                )
                val reply = pairSocket.await(6000) ?: run {
                    pairSocket.close()
                    throw PairingException("La PC no respondió al emparejamiento.")
                }
                val type = reply["t"]?.jsonPrimitive?.content
                if (type != "pair2ok") {
                    val message = reply["d"]?.jsonObject?.get("message")?.jsonPrimitive?.content
                    pairSocket.close()
                    throw PairingException(message ?: "El código venció o ya se usó. Generá otro en la PC.")
                }
                val nonceS = reply["d"]?.jsonObject?.get("nonceS")?.jsonPrimitive?.content
                    ?: throw PairingException("Respuesta de emparejamiento incompleta.")
                pairSocket.close()

                val derived = V2.hkdf(
                    secret,
                    deviceId.toByteArray(Charsets.UTF_8),
                    "vexadeck-device-key|${link.serverId}|$nonceC|$nonceS",
                    32,
                )
                val host = PairedHost(
                    deviceId = deviceId,
                    serverId = link.serverId,
                    name = link.name,
                    color = link.color,
                    addresses = link.addresses,
                    port = link.port,
                    mac = link.mac,
                    protectedKey = KeyVault.wrap(derived),
                    lastUsed = System.currentTimeMillis(),
                )
                hostStore.save(host)
                return@withContext host
            } catch (ex: PairingException) {
                throw ex
            } catch (ex: Exception) {
                lastError = ex
            }
        }
        throw PairingException(lastError?.message ?: "No se pudo llegar a la PC. Revisá que estén en la misma red.")
    }

    /** One-shot websocket used only for the panel exchange. Blocking. */
    private inner class BlockingSocket(address: String, port: Int) {
        private val queue = LinkedBlockingQueue<JsonObject>()
        private val socket: WebSocket

        init {
            val request = Request.Builder().url("ws://$address:$port/ws2").build()
            socket = http.newWebSocket(request, object : WebSocketListener() {
                override fun onMessage(webSocket: WebSocket, text: String) {
                    runCatching { json.parseToJsonElement(text).jsonObject }.getOrNull()?.let { queue.offer(it) }
                }

                override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
                    queue.offer(JsonObject(emptyMap()))
                }
            })
        }

        fun send(text: String) = socket.send(text)

        fun await(timeoutMs: Long): JsonObject? {
            val item = queue.poll(timeoutMs, TimeUnit.MILLISECONDS) ?: return null
            return if (item.isEmpty()) null else item
        }

        fun close() {
            runCatching { socket.close(1000, "bye") }
        }
    }

    // -------------------------------------------------------------- connection

    fun connect(host: PairedHost) {
        explicitClose = false
        reconnectJob?.cancel()
        this.host = host
        attempt = 0
        _status.value = LinkStatus(
            state = LinkState.Connecting,
            hostName = host.name,
            hostColor = host.color,
        )
        open(host)
    }

    /**
     * Drops the live socket without letting its callbacks schedule a reconnect.
     * Reconnect/abort races used to leave two sockets open, and the PC aborts
     * the older session as soon as the new one authenticates.
     */
    private fun dropSocket() {
        val current = socket ?: return
        socket = null
        runCatching { current.close(1000, "bye") }
        runCatching { current.cancel() }
    }

    fun reconnect() {
        host?.let {
            disconnect()
            connect(it)
        }
    }

    fun disconnect() {
        explicitClose = true
        reconnectJob?.cancel()
        pingJob?.cancel()
        phase = Phase.Idle
        outbound = null
        inbound = null
        dropSocket()
        _status.value = _status.value.copy(state = LinkState.Idle, latencyMs = null)
    }

    private fun open(host: PairedHost) {
        dropSocket()
        val address = host.addresses[addressIndex % host.addresses.size.coerceAtLeast(1)]
        addressIndex++
        val request = Request.Builder().url("ws://$address:${host.port}/ws2").build()
        socket = http.newWebSocket(request, listener)
    }

    private val listener = object : WebSocketListener() {
        override fun onOpen(webSocket: WebSocket, response: Response) {
            if (webSocket !== socket) { runCatching { webSocket.cancel() }; return }
            attempt = 0
            _status.value = _status.value.copy(state = LinkState.Authenticating, message = null)
            scope.launch(Dispatchers.IO) { startHandshake(webSocket) }
        }

        override fun onMessage(webSocket: WebSocket, text: String) {
            // Stale sockets (an aborted retry) must not feed the live session.
            if (webSocket !== socket) return
            frames.trySend(text)
        }

        override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
            if (webSocket !== socket) return
            socket = null
            scheduleReconnect(t.message)
        }

        override fun onClosed(webSocket: WebSocket, code: Int, reason: String) {
            if (webSocket !== socket) return
            socket = null
            if (!explicitClose) scheduleReconnect(if (code == 4401) "La clave del celular ya no es válida." else reason)
        }
    }

    private suspend fun startHandshake(webSocket: WebSocket) {
        val host = host ?: return
        try {
            lastContextSeq = -1
            nonceC = V2.randomB64(16)
            deviceKey = KeyVault.unwrap(host.protectedKey)
            phase = Phase.Hello
            webSocket.send(
                buildJsonObject {
                    put("v", 3)
                    put("t", "hello2")
                    put("d", buildJsonObject {
                        put("deviceId", host.deviceId)
                        put("nonceC", nonceC)
                        put("deviceName", android.os.Build.MODEL ?: "Android")
                        put("clientVersion", clientVersion)
                        put("build", clientBuild)
                        put("caps", buildJsonArray {
                            caps.forEach { add(JsonPrimitive(it)) }
                        })
                    })
                }.toString()
            )
            // If the PC never answers, the socket timeout handles it.
        } catch (ex: Exception) {
            scheduleReconnect("No se pudo descifrar la clave del dispositivo.")
        }
    }

    private suspend fun handleFrame(text: String) {
        val element = runCatching { json.parseToJsonElement(text) }.getOrNull() ?: return
        val obj = element as? JsonObject ?: return
        when (phase) {
            Phase.Hello -> {
                if (obj["t"]?.jsonPrimitive?.content != "challenge") {
                    scheduleReconnect("La PC no aceptó la sesión.")
                    return
                }
                val data = obj["d"]?.jsonObject ?: return
                val serverId = data["serverId"]?.jsonPrimitive?.content ?: return
                val nonceS = data["nonceS"]?.jsonPrimitive?.content ?: return
                val key = deviceKey ?: return
                val proof = V2.hmacB64(key, "auth|$serverId|$nonceS|$nonceC")
                sessionKey = V2.hmac(key, "sess|$serverId|$nonceS|$nonceC")
                phase = Phase.Auth
                socket?.send(
                    buildJsonObject {
                        put("v", 3)
                        put("t", "auth")
                        put("d", buildJsonObject { put("proof", proof) })
                    }.toString()
                )
            }

            Phase.Auth -> {
                val key = sessionKey ?: return
                outbound = SignedChannel(key, "c2s")
                val channel = SignedChannel(key, "s2c")
                inbound = channel
                phase = Phase.Open
                // The welcome is the first signed frame: a valid MAC proves the
                // PC knows the device key (mutual authentication).
                val payload = channel.unwrap(element) ?: run {
                    scheduleReconnect("La PC no pudo probar su identidad.")
                    return
                }
                val inner = runCatching { json.parseToJsonElement(payload).jsonObject }.getOrNull() ?: return
                dispatch(inner)
            }

            Phase.Open -> {
                val payload = inbound?.unwrap(element) ?: run {
                    scheduleReconnect("Firma inválida.")
                    return
                }
                val inner = runCatching { json.parseToJsonElement(payload).jsonObject }.getOrNull() ?: return
                dispatch(inner)
            }

            Phase.Idle -> Unit
        }
    }

    private fun dispatch(message: JsonObject) {
        val type = message["t"]?.jsonPrimitive?.content
        if (type == null) {
            recordDiag("?", "error de parseo")
            return
        }
        if (type !in knownTypes) {
            recordDiag(type, "tipo desconocido")
            return
        }
        when (type) {
            "welcome" -> {
                val data = message["d"] as? JsonObject ?: return
                val welcome = runCatching { json.decodeFromJsonElement(Welcome.serializer(), data) }.getOrNull() ?: return
                val context = welcome.context
                // A welcome is a fresh session: adopt its epoch and its base
                // sequence instead of keeping numbers from the old Core (J10).
                serverEpoch = welcome.epoch.ifBlank { context?.epoch.orEmpty() }
                lastContextSeq = context?.seq ?: -1
                _welcome.value = if (context != null && context.boardId.isNotBlank()) {
                    welcome.copy(activeBoardId = context.boardId, activeModeId = context.modeId, pinned = context.pinned)
                } else {
                    welcome
                }
                _diagnostics.value = _diagnostics.value.copy(
                    serverVersion = welcome.serverVersion,
                    epoch = serverEpoch,
                    lastSeq = lastContextSeq,
                )
                welcome.media?.let { _media.value = it }
                _states.value = welcome.states
                _foreground.value = app.vexadeck.android.data.ForegroundInfo(
                    process = welcome.activeProcess,
                    name = prettyProcess(welcome.activeProcess),
                    title = welcome.activeProcessTitle,
                )
                welcome.clipboard?.let { _clipboard.value = it }
                requestAudioSessions()
                _status.value = _status.value.copy(
                    state = LinkState.Connected,
                    hostName = welcome.pcName ?: host?.name ?: _status.value.hostName,
                    hostColor = welcome.pcColor ?: _status.value.hostColor,
                    message = null,
                )
                sendRaw("view", buildJsonObject { put("active", true) })
                startPings()
            }

            "config.updated" -> {
                val data = message["d"] as? JsonObject ?: return
                val config = data["config"]?.let {
                    runCatching { json.decodeFromJsonElement(app.vexadeck.android.data.AppConfig.serializer(), it) }.getOrNull()
                }
                if (config != null) {
                    _welcome.value = _welcome.value?.copy(config = config, configRevision = config.revision)
                }
            }

            "telemetry" -> {
                val data = message["d"] as? JsonObject ?: return
                val metrics = data["m"] as? JsonObject ?: return
                val values = metrics.mapNotNull { (key, value) ->
                    val number = (value as? JsonPrimitive)?.doubleOrNull ?: return@mapNotNull null
                    key to number
                }.toMap()
                val ts = (data["ts"] as? JsonPrimitive)?.longOrNull ?: System.currentTimeMillis()
                _telemetry.value = Telemetry(ts, values)
            }

            "media.state" -> {
                val data = message["d"] as? JsonObject ?: return
                runCatching { json.decodeFromJsonElement(MediaState.serializer(), data) }
                    .getOrNull()?.let { _media.value = it }
            }

            "context.changed" -> {
                // A single state update: board and mode move together, and a frame
                // with an old sequence number is dropped instead of reviving it.
                val data = message["d"] as? JsonObject ?: run {
                    recordDiag("context.changed", "error de parseo")
                    return
                }
                applyContext(data)
            }

            "mode.changed" -> {
                val modeId = (message["d"] as? JsonObject)?.get("modeId")?.jsonPrimitive?.content ?: return
                _welcome.value = _welcome.value?.copy(activeModeId = modeId)
            }

            "board.changed" -> {
                val data = message["d"] as? JsonObject ?: return
                // Each board owns a mode: the PC sends it already resolved, and if
                // an older Core omits it the local config (board.modeId, else the
                // default) fills it in, so the mode always follows the board.
                val boardId = data["boardId"]?.jsonPrimitive?.content
                val current = _welcome.value
                val modeId = data["modeId"]?.jsonPrimitive?.contentOrNull
                    ?: current?.config?.boards?.firstOrNull { it.id == boardId }?.modeId
                    ?: current?.config?.defaultModeId
                _welcome.value = current?.copy(
                    activeBoardId = boardId,
                    pinned = data["pinned"]?.jsonPrimitive?.content?.toBoolean() ?: false,
                    activeModeId = modeId ?: current.activeModeId,
                )
                val process = data["process"]?.jsonPrimitive?.contentOrNull
                if (!process.isNullOrBlank()) {
                    _foreground.value = _foreground.value.copy(
                        process = process,
                        name = prettyProcess(process),
                    )
                }
            }

            "foreground" -> {
                val data = message["d"] as? JsonObject ?: return
                val process = data["process"]?.jsonPrimitive?.contentOrNull ?: ""
                _foreground.value = app.vexadeck.android.data.ForegroundInfo(
                    process = process,
                    name = data["name"]?.jsonPrimitive?.contentOrNull ?: prettyProcess(process),
                    title = data["title"]?.jsonPrimitive?.contentOrNull ?: "",
                )
                data["boardId"]?.jsonPrimitive?.contentOrNull?.let { boardId ->
                    _welcome.value = _welcome.value?.copy(activeBoardId = boardId)
                }
            }

            "audio.sessions" -> {
                val data = message["d"] as? JsonObject ?: return
                val array = data["apps"] as? kotlinx.serialization.json.JsonArray ?: return
                _audioApps.value = array.mapNotNull { element ->
                    runCatching {
                        json.decodeFromJsonElement(app.vexadeck.android.data.AudioApp.serializer(), element)
                    }.getOrNull()
                }
            }

            "state.update" -> {
                val data = message["d"] as? JsonObject ?: return
                val key = data["key"]?.jsonPrimitive?.content ?: return
                val value = data["value"] ?: return
                _states.value = _states.value + (key to value)
            }

            "clipboard.changed" -> {
                _clipboard.value = (message["d"] as? JsonObject)?.get("text")?.jsonPrimitive?.content
            }

            "clipboard.history" -> {
                val first = ((message["d"] as? JsonObject)?.get("items") as? kotlinx.serialization.json.JsonArray)
                    ?.firstOrNull() as? JsonObject
                first?.get("text")?.jsonPrimitive?.content?.let { _clipboard.value = it }
            }

            "alert" -> {
                val data = message["d"] as? JsonObject ?: return
                val event = runCatching {
                    json.decodeFromJsonElement(AlertEvent.serializer(), data)
                }.getOrNull() ?: return
                _alerts.tryEmit(event)
            }

            "error" -> {
                val text = (message["d"] as? JsonObject)?.get("message")?.jsonPrimitive?.content
                if (!text.isNullOrBlank()) _messages.tryEmit(text)
            }

            "pong" -> {
                if (pingSentAt > 0) {
                    val rtt = (System.currentTimeMillis() - pingSentAt).toInt()
                    _status.value = _status.value.copy(latencyMs = rtt)
                }
            }

            "action.ok" -> {
                val name = (message["d"] as? JsonObject)?.get("pcName")?.jsonPrimitive?.content
                _messages.tryEmit("Acción enviada a ${name ?: "la PC"}.")
            }
        }
        recordDiag(type, "ok")
    }

    private fun recordDiag(type: String, result: String) {
        val entry = ContextDiagMessage(System.currentTimeMillis(), type, result)
        _diagnostics.value = _diagnostics.value.copy(messages = (_diagnostics.value.messages + entry).takeLast(20))
    }

    private fun prettyProcess(process: String): String {
        val name = process.removeSuffix(".exe")
        if (name.isEmpty()) return process
        return name.replaceFirstChar { it.uppercase() }
    }

    private fun startPings() {
        if (pingJob?.isActive == true) return
        pingJob = scope.launch(Dispatchers.IO) {
            while (true) {
                delay(4000)
                if (phase == Phase.Open) {
                    pingSentAt = System.currentTimeMillis()
                    sendRaw("ping", buildJsonObject { put("ts", pingSentAt) })
                }
            }
        }
    }

    private fun scheduleReconnect(reason: String?) {
        if (explicitClose) return
        phase = Phase.Idle
        pingJob?.cancel()
        _status.value = _status.value.copy(
            state = LinkState.Offline,
            latencyMs = null,
            message = reason,
        )
        if (reconnectJob?.isActive == true) return
        reconnectJob = scope.launch(Dispatchers.IO) {
            attempt++
            val wait = minOf(1000L * attempt, 6000L)
            delay(wait)
            val host = host ?: return@launch
            if (explicitClose) return@launch
            _status.value = _status.value.copy(state = LinkState.Connecting)
            open(host)
        }
    }

    // ----------------------------------------------------------------- output

    fun sendRaw(type: String, data: JsonObject? = null) {
        val channel = outbound ?: return
        if (phase != Phase.Open) return
        val message = buildJsonObject {
            put("v", 3)
            put("t", type)
            if (data != null) put("d", data)
        }.toString()
        // Wrap inside the lock: two threads wrapping in one order and sending
        // in another makes the PC see a gap and close the socket.
        synchronized(sendLock) {
            val current = socket ?: return
            current.send(channel.wrap(message))
        }
    }

    private fun applyContext(data: JsonObject) {
        when (val result = ContextReducer.apply(_welcome.value, data, lastContextSeq, serverEpoch)) {
            is ContextResult.Applied -> {
                lastContextSeq = result.seq
                if (result.epoch.isNotBlank()) serverEpoch = result.epoch
                _welcome.value = result.welcome
                val board = result.welcome.activeBoardId.orEmpty()
                val mode = result.welcome.activeModeId.orEmpty()
                _diagnostics.value = _diagnostics.value.copy(
                    epoch = serverEpoch,
                    lastSeq = result.seq,
                    lastBoardId = board,
                    lastModeId = mode,
                    lastContextAt = System.currentTimeMillis(),
                    lastAck = "applied=true · seq ${result.seq}",
                )
                recordDiag("context.changed", "ok")
                sendContextAck(result.seq, serverEpoch, true, board, mode, null)
            }

            is ContextResult.Discarded -> {
                _diagnostics.value = _diagnostics.value.copy(
                    lastAck = "applied=false · ${result.reason}",
                )
                recordDiag("context.changed", "descartado: ${result.reason}")
                val board = data["boardId"]?.jsonPrimitive?.contentOrNull.orEmpty()
                val mode = data["modeId"]?.jsonPrimitive?.contentOrNull.orEmpty()
                sendContextAck(result.seq, result.epoch, false, board, mode, result.reason)
                // A context naming ids this phone does not know is useless until
                // the config catches up: ask for a full welcome.
                if (result.reason == ContextReducer.ReasonUnknown) requestResync()
            }
        }
    }

    private fun sendContextAck(seq: Int, epoch: String, applied: Boolean, boardId: String, modeId: String, reason: String?) {
        sendRaw("context.ack", buildJsonObject {
            put("seq", seq)
            put("epoch", epoch)
            put("applied", applied)
            put("boardId", boardId)
            put("modeId", modeId)
            if (reason != null) put("reason", reason)
        })
    }

    private companion object {
        val knownTypes = setOf(
            "welcome", "config.updated", "telemetry", "media.state", "context.changed",
            "mode.changed", "board.changed", "foreground", "audio.sessions", "state.update",
            "clipboard.changed", "clipboard.history", "alert", "error", "pong", "action.ok",
        )
    }

    fun sendAction(buttonId: String, value: JsonElement? = null) {
        sendRaw("action", buildJsonObject {
            put("buttonId", buttonId)
            if (value != null) put("value", value)
        })
    }

    fun setMode(modeId: String) {
        sendRaw("mode.set", buildJsonObject { put("modeId", modeId) })
    }

    fun pinBoard(boardId: String?) {
        sendRaw("board.pin", buildJsonObject {
            put("boardId", boardId?.let { JsonPrimitive(it) } ?: kotlinx.serialization.json.JsonNull)
        })
    }

    fun setAppVolume(process: String, volume: Int) {
        sendRaw("audio.app", buildJsonObject {
            put("process", process)
            put("volume", volume)
        })
    }

    fun setAppMute(process: String, muted: Boolean) {
        sendRaw("audio.app", buildJsonObject {
            put("process", process)
            put("mute", muted)
        })
    }

    fun requestAudioSessions() {
        sendRaw("audio.sessions", buildJsonObject { })
    }

    fun mediaCommand(command: String, value: Double? = null) {
        sendRaw("media.cmd", buildJsonObject {
            put("cmd", command)
            if (value != null) put("value", value)
        })
    }

    fun sendClipboard(text: String, paste: Boolean = false) {
        sendRaw("clipboard.send", buildJsonObject {
            put("text", text)
            put("paste", paste)
        })
    }

    fun requestClipboardHistory() {
        sendRaw("clipboard.getHistory", buildJsonObject { })
    }

    fun requestResync() {
        sendRaw("resync", buildJsonObject { })
    }

    fun reorder(profileId: String, pageId: String, buttonsJson: String) {
        val buttons = runCatching { json.parseToJsonElement(buttonsJson) }.getOrNull() ?: return
        sendRaw("layout.reorder", buildJsonObject {
            put("profileId", profileId)
            put("pageId", pageId)
            put("buttons", buttons)
        })
    }

    /** Cached art URL for the current session, if the PC published one. */
    fun artUrl(hash: String?): String? {
        val id = hash ?: return null
        val host = host ?: return null
        val address = host.addresses.firstOrNull() ?: return null
        return "http://$address:${host.port}/media/art/$id.jpg"
    }
}
