package app.vexadeck.android.data

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull

/**
 * Mirrors the config v3 contract of the Core (protocol/v3.schema.json).
 * Every field has a default so an older or newer Core never breaks the app.
 */
@Serializable
data class IconRef(
    val kind: String = "lucide",
    val value: String = "circle",
    val source: String? = null,
)

@Serializable
data class ActionRef(
    val kind: String = "",
    val params: JsonObject? = null,
)

@Serializable
data class ButtonPos(
    val row: Int = 0,
    val col: Int = 0,
    @SerialName("rowSpan") val rowSpan: Int = 1,
    @SerialName("colSpan") val colSpan: Int = 1,
)

@Serializable
data class DeckButton(
    val id: String,
    val type: String = "action",
    val label: String = "",
    val icon: IconRef = IconRef(),
    val pos: ButtonPos = ButtonPos(),
    val action: ActionRef? = null,
    val stateBinding: String? = null,
    val folderPageId: String? = null,
)

@Serializable
data class DeckPage(
    val id: String,
    val name: String = "",
    val buttons: List<DeckButton> = emptyList(),
)

@Serializable
data class GridSpec(
    val cols: Int = 4,
    val rows: Int = 3,
)

@Serializable
data class Board(
    val id: String,
    val name: String = "",
    val accent: String = "#FF7A3D",
    val grid: GridSpec = GridSpec(),
    val pages: List<DeckPage> = emptyList(),
    val match: MatchSpec? = null,
    val gridPortrait: GridSpec? = null,
    val modeId: String? = null,
)

@Serializable
data class MatchSpec(
    val processes: List<String> = emptyList(),
)

@Serializable
data class WidgetPos(
    val col: Int = 0,
    val row: Int = 0,
    val w: Int = 1,
    val h: Int = 1,
)

@Serializable
data class WidgetInstance(
    val id: String,
    val type: String,
    val pos: WidgetPos = WidgetPos(),
    val config: JsonObject = JsonObject(emptyMap()),
)

@Serializable
data class HomeSpec(
    val cols: Int = 12,
    val rows: Int = 6,
    val widgets: List<WidgetInstance> = emptyList(),
)

@Serializable
data class AppBoardRule(
    val processes: List<String> = emptyList(),
    val boardId: String = "",
)

@Serializable
data class DeckBinding(
    val defaultBoardId: String? = null,
    val appBoards: List<AppBoardRule> = emptyList(),
)

@Serializable
data class ScreenSpec(
    val oled: Boolean = false,
    val dimAfterMin: Int = 5,
)

@Serializable
data class Mode(
    val id: String,
    val name: String,
    val icon: String = "monitor",
    val accent: String = "#FF7A3D",
    val home: HomeSpec = HomeSpec(),
    val deck: DeckBinding = DeckBinding(),
    val telemetryBar: List<String> = emptyList(),
    val screen: ScreenSpec = ScreenSpec(),
)

@Serializable
data class AlertRule(
    val id: String,
    val metric: String = "",
    val op: String = ">",
    val value: Double = 0.0,
    val severity: String = "critical",
    val cooldownSec: Int = 30,
    val forSeconds: Int = 5,
    val vibrate: Boolean = true,
    val banner: Boolean = true,
)

@Serializable
data class MediaSettings(val source: String = "auto")

@Serializable
data class ClipboardSettings(val enabled: Boolean = false)

@Serializable
data class HostIdentity(
    val serverId: String = "",
    val pcName: String? = null,
    val pcColor: String = "#FF7A3D",
    val pcIcon: String = "monitor",
)

@Serializable
data class AppConfig(
    val version: Int = 3,
    val host: HostIdentity = HostIdentity(),
    val revision: Int = 1,
    val defaultBoardId: String = "global",
    val boards: List<Board> = emptyList(),
    val defaultModeId: String = "mode_normal",
    val modes: List<Mode> = emptyList(),
    val media: MediaSettings = MediaSettings(),
    val clipboard: ClipboardSettings = ClipboardSettings(),
    val alerts: List<AlertRule> = emptyList(),
)

@Serializable
data class MediaState(
    val source: String = "auto",
    val app: String = "",
    val title: String = "",
    val artist: String = "",
    val album: String = "",
    val status: String = "stopped",
    val positionMs: Long = 0,
    val durationMs: Long = 0,
    val capturedAt: Long = 0,
    val canSeek: Boolean = false,
    val canNext: Boolean = false,
    val canPrev: Boolean = false,
    val shuffle: Boolean? = null,
    val repeat: String? = null,
    val artHash: String? = null,
) {
    val isPlaying: Boolean get() = status == "playing"
    val hasSession: Boolean get() = title.isNotBlank()
}

/**
 * The `welcome` payload (and every `config.updated` document) as delivered by
 * the Core. Unknown fields are ignored so the app tolerates newer Cores.
 */
/**
 * Atomic context decided by the PC: board and mode always change together.
 * `seq` is monotonic per device, so a late frame is discarded.
 */
@Serializable
data class ContextState(
    val seq: Int = 0,
    val boardId: String = "",
    val modeId: String = "",
    val process: String? = null,
    val reason: String? = null,
    val pinned: Boolean = false,
    /** Core session id: a new epoch resets `seq`, so old frames are not "newer". */
    val epoch: String = "",
)

/** E4: what the phone drew (or why it discarded the frame). */
@Serializable
data class ContextAck(
    val seq: Int = 0,
    val epoch: String = "",
    val applied: Boolean = false,
    val boardId: String = "",
    val modeId: String = "",
    val reason: String? = null,
)

@Serializable
data class Welcome(
    val config: AppConfig = AppConfig(),
    val activeModeId: String? = null,
    val context: ContextState? = null,
    val activeBoardId: String? = null,
    val pinned: Boolean = false,
    val states: JsonObject = JsonObject(emptyMap()),
    val clipboard: String? = null,
    val media: MediaState? = null,
    val serverId: String = "",
    val pcName: String? = null,
    val pcColor: String? = null,
    val pcIcon: String? = null,
    /** LAN MAC of the PC, used for wake-on-LAN from the phone. */
    val mac: String? = null,
    val activeProcess: String = "",
    val activeProcessTitle: String = "",
    val configRevision: Int = 0,
    val serverVersion: String = "",
    /** Identifies the running Core; changes on restart (J10). */
    val epoch: String = "",
)

/** One process with a live audio session on the PC (the mixer rows). */
@Serializable
data class AudioApp(
    val process: String = "",
    val name: String = "",
    val title: String = "",
    val volume: Int = 100,
    val muted: Boolean = false,
    val peak: Int = 0,
    val active: Boolean = false,
)

/** The window in the foreground on the PC, for the "app activa" widget. */
data class ForegroundInfo(
    val process: String = "",
    val name: String = "",
    val title: String = "",
)

@Serializable
data class AlertEvent(
    val alertId: String = "",
    val severity: String = "info",
    val metric: String? = null,
    val text: String = "",
    val value: Double? = null,
    val receivedAt: Long = System.currentTimeMillis(),
)

data class Telemetry(
    val timestamp: Long = 0,
    val metrics: Map<String, Double> = emptyMap(),
)

/** Metric metadata: label, unit and the range used by the micro bars. */
data class MetricInfo(val label: String, val unit: String, val max: Double)

object Metrics {
    private val table = mapOf(
        "cpu.load" to MetricInfo("CPU", "%", 100.0),
        "cpu.temp" to MetricInfo("CPU", "°", 100.0),
        "gpu.load" to MetricInfo("GPU", "%", 100.0),
        "gpu.temp" to MetricInfo("GPU", "°", 100.0),
        "gpu.vram" to MetricInfo("VRAM", "%", 100.0),
        "ram.used" to MetricInfo("RAM", "%", 100.0),
        "ram.used_gb" to MetricInfo("RAM", "GB", 32.0),
        "disk.usage" to MetricInfo("DISCO", "%", 100.0),
        "net.down" to MetricInfo("↓", "MB/s", 100.0),
        "net.up" to MetricInfo("↑", "MB/s", 100.0),
        "ping.app" to MetricInfo("PING", "ms", 200.0),
        "ping.internet" to MetricInfo("NET", "ms", 200.0),
    )

    fun of(key: String): MetricInfo = table[key] ?: MetricInfo(key.substringAfter('.').uppercase(), "", 100.0)

    fun format(key: String, value: Double): String {
        val info = of(key)
        val number = when {
            info.unit == "GB" -> "%.1f".format(value)
            value >= 100 -> "%.0f".format(value)
            value >= 10 -> "%.0f".format(value)
            else -> "%.0f".format(value)
        }
        return "$number${info.unit}"
    }
}

// --- helpers over the untyped `config` maps of widgets ---------------------

fun JsonObject.string(key: String, fallback: String = ""): String =
    (this[key] as? JsonPrimitive)?.contentOrNull ?: fallback

fun JsonObject.boolean(key: String, fallback: Boolean = false): Boolean =
    (this[key] as? JsonPrimitive)?.booleanOrNull ?: fallback

fun JsonObject.int(key: String, fallback: Int): Int =
    (this[key] as? JsonPrimitive)?.contentOrNull?.toIntOrNull() ?: fallback

fun JsonObject.stringList(key: String): List<String> =
    (this[key] as? kotlinx.serialization.json.JsonArray)
        ?.mapNotNull { (it as? JsonPrimitive)?.contentOrNull }
        ?: emptyList()

val ProtocolJson: Json = Json {
    ignoreUnknownKeys = true
    isLenient = true
    explicitNulls = false
    encodeDefaults = false
}
