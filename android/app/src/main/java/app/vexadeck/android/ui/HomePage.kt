package app.vexadeck.android.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.ContentPaste
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Repeat
import androidx.compose.material.icons.filled.Shuffle
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.material.icons.filled.SkipPrevious
import androidx.compose.material.icons.filled.VolumeOff
import androidx.compose.material.icons.filled.VolumeUp
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.vexadeck.android.data.AudioApp
import app.vexadeck.android.data.DeckButton
import app.vexadeck.android.data.ForegroundInfo
import app.vexadeck.android.data.HomeSpec
import app.vexadeck.android.data.MediaState
import app.vexadeck.android.data.Metrics
import app.vexadeck.android.data.Mode
import app.vexadeck.android.data.ProtocolJson
import app.vexadeck.android.data.WidgetInstance
import app.vexadeck.android.data.boolean
import app.vexadeck.android.data.int
import app.vexadeck.android.data.string
import app.vexadeck.android.data.stringList
import app.vexadeck.android.ui.components.CardSurface
import app.vexadeck.android.ui.components.Keycap
import app.vexadeck.android.ui.theme.GeistMono
import app.vexadeck.android.ui.theme.LocalAccent
import app.vexadeck.android.ui.theme.VexaColors
import coil.compose.AsyncImage
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.Locale
import kotlinx.coroutines.delay
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject

@Composable
fun HomeScreen(
    mode: Mode?,
    media: MediaState,
    telemetry: Map<String, Double>,
    states: Map<String, JsonElement>,
    artUrl: String?,
    activeBoardName: String?,
    foreground: ForegroundInfo,
    audioApps: List<AudioApp>,
    online: Boolean,
    onMedia: (String, Double?) -> Unit,
    onAction: (String, JsonElement?) -> Unit,
    onVolume: (Int) -> Unit,
    onMute: () -> Unit,
    onAppVolume: (String, Int) -> Unit,
    onAppMute: (String, Boolean) -> Unit,
    onClipboard: () -> Unit,
    onOpenUtilities: () -> Unit,
    modifier: Modifier = Modifier,
) {
    if (mode == null) {
        Box(modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
            Text("Sin modos — creá uno en VexaDeck Studio.", color = VexaColors.Muted, fontSize = 13.sp)
        }
        return
    }

    WidgetCanvas(
        home = mode.home,
        modifier = modifier.padding(horizontal = 16.dp, vertical = 6.dp),
    ) { widget ->
        when (widget.type) {
            "nowplaying" -> NowPlayingWidget(
                widget = widget,
                media = media,
                artUrl = artUrl,
                enabled = online,
                onMedia = onMedia,
            )

            "clock" -> ClockWidget(widget)
            "telemetry" -> TelemetryWidget(widget, telemetry)
            "mixer" -> MixerWidget(
                widget = widget,
                states = states,
                apps = audioApps,
                enabled = online,
                onVolume = onVolume,
                onMute = onMute,
                onAppVolume = onAppVolume,
                onAppMute = onAppMute,
            )
            "audiooutput" -> AudioOutputWidget(states, enabled = online, onVolume = onVolume, onMute = onMute)
            "activeapp" -> ActiveAppWidget(foreground, activeBoardName, online)
            "quickkeys" -> QuickKeysWidget(widget, enabled = online, onAction = onAction)
            "clipboard" -> ClipboardWidget(onOpenUtilities)
            "timer" -> TimerWidget(widget)
            else -> null
        }
    }
}

/**
 * Places widgets on the 12×6 canvas. Each widget gets exactly its cell area,
 * so the phone and the Studio preview share the same layout rules.
 */
@Composable
private fun WidgetCanvas(
    home: HomeSpec,
    modifier: Modifier = Modifier,
    content: @Composable (WidgetInstance) -> Unit,
) {
    val cols = home.cols.coerceAtLeast(1)
    val rows = home.rows.coerceAtLeast(1)
    val widgets = home.widgets.filter { it.pos.col < cols && it.pos.row < rows }
    val gap = 10.dp

    Layout(
        modifier = modifier.fillMaxSize(),
        content = { widgets.forEach { content(it) } },
    ) { measurables, constraints ->
        val cellWidth = constraints.maxWidth / cols.toFloat()
        val cellHeight = constraints.maxHeight / rows.toFloat()
        val placeables = measurables.mapIndexed { index, measurable ->
            val pos = widgets[index].pos
            val w = (cellWidth * pos.w.coerceIn(1, cols)).toInt() - gap.roundToPx()
            val h = (cellHeight * pos.h.coerceIn(1, rows)).toInt() - gap.roundToPx()
            measurable.measure(androidx.compose.ui.unit.Constraints.fixed(w.coerceAtLeast(1), h.coerceAtLeast(1)))
        }
        layout(constraints.maxWidth, constraints.maxHeight) {
            placeables.forEachIndexed { index, placeable ->
                val pos = widgets[index].pos
                val x = (cellWidth * pos.col).toInt() + gap.roundToPx() / 2
                val y = (cellHeight * pos.row).toInt() + gap.roundToPx() / 2
                placeable.place(x, y)
            }
        }
    }
}

@Composable
private fun NowPlayingWidget(
    widget: WidgetInstance,
    media: MediaState,
    artUrl: String?,
    enabled: Boolean,
    onMedia: (String, Double?) -> Unit,
) {
    val showArt = widget.config.boolean("showArt", true)
    val showProgress = widget.config.boolean("showProgress", true)
    val accent = LocalAccent.current
    var position by remember { mutableLongStateOf(media.positionMs) }
    var dragging by remember { mutableStateOf(false) }

    LaunchedEffect(media.artHash, media.capturedAt, media.status) {
        // The PC sends a state every 5 s; the phone interpolates in between.
        while (true) {
            position = if (media.isPlaying) {
                media.positionMs + (System.currentTimeMillis() - media.capturedAt)
            } else {
                media.positionMs
            }.coerceAtMost(media.durationMs.coerceAtLeast(0))
            delay(500)
        }
    }

    CardSurface(Modifier.fillMaxSize(), accentBorder = media.isPlaying) {
        Row(Modifier.fillMaxSize().padding(12.dp), verticalAlignment = Alignment.CenterVertically) {
            if (showArt && artUrl != null) {
                val isSpotify = media.app.contains("spotify", ignoreCase = true)
                // The cover is always 1:1; keep it compact (70% of card height)
                // and trim the bottom ~22% Spotify watermark strip when present.
                Box(
                    modifier = Modifier
                        .fillMaxHeight(0.70f)
                        .aspectRatio(1f)
                        .clip(RoundedCornerShape(12.dp)),
                ) {
                    AsyncImage(
                        model = artUrl,
                        contentDescription = "Carátula",
                        contentScale = ContentScale.Crop,
                        alignment = Alignment.TopCenter,
                        modifier = Modifier
                            .fillMaxSize()
                            .then(
                                if (isSpotify) {
                                    Modifier.graphicsLayer {
                                        scaleX = 1.28f
                                        scaleY = 1.28f
                                        transformOrigin = TransformOrigin(0.5f, 0f)
                                    }
                                } else {
                                    Modifier
                                }
                            ),
                    )
                }
                Spacer(Modifier.width(12.dp))
            }
            Column(Modifier.weight(1f)) {
                if (!media.hasSession) {
                    Text("Nada en reproducción", color = VexaColors.Text2, fontSize = 14.sp, fontWeight = FontWeight.Medium)
                    Text("Abrí Spotify en tu PC.", color = VexaColors.Muted, fontSize = 12.sp)
                    return@Column
                }
                Text(
                    text = media.title,
                    color = VexaColors.Text,
                    fontSize = 16.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Text(
                    text = media.artist,
                    color = VexaColors.Text2,
                    fontSize = 12.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                if (media.album.isNotBlank()) {
                    Text(
                        text = media.album,
                        color = VexaColors.Muted,
                        fontSize = 11.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }

                if (showProgress) {
                    val fraction = if (media.durationMs > 0) (position.toFloat() / media.durationMs).coerceIn(0f, 1f) else 0f
                    Box(
                        Modifier
                            .fillMaxWidth()
                            .padding(top = 10.dp)
                            .height(16.dp)
                            .pointerInput(media.durationMs, enabled) {
                                if (!enabled || !media.canSeek || media.durationMs <= 0) return@pointerInput
                                detectTapGestures { offset ->
                                    val target = offset.x / size.width
                                    onMedia("seek", (target * media.durationMs).toDouble())
                                }
                            },
                        contentAlignment = Alignment.CenterStart,
                    ) {
                        Box(
                            Modifier
                                .fillMaxWidth()
                                .height(3.dp)
                                .clip(RoundedCornerShape(2.dp))
                                .background(VexaColors.Surface3)
                        )
                        Box(
                            Modifier
                                .fillMaxWidth(fraction)
                                .height(3.dp)
                                .clip(RoundedCornerShape(2.dp))
                                .background(accent)
                        )
                    }
                    Row(
                        Modifier.fillMaxWidth().padding(top = 2.dp),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(formatTime(position), color = VexaColors.Muted, fontSize = 10.sp, fontFamily = GeistMono)
                        Text(formatTime(media.durationMs), color = VexaColors.Muted, fontSize = 10.sp, fontFamily = GeistMono)
                    }
                }

                // Centred against the progress bar above, which spans the column.
                Box(Modifier.fillMaxWidth().padding(top = 6.dp), contentAlignment = Alignment.Center) {
                Row(
                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    MediaIcon(Icons.Filled.Shuffle, media.shuffle == true, enabled && media.canSeek) { onMedia("shuffle", null) }
                    MediaIcon(Icons.Filled.SkipPrevious, false, enabled && media.canPrev) { onMedia("prev", null) }
                    Box(
                        Modifier
                            .size(38.dp)
                            .clip(CircleShape)
                            .background(accent)
                            .clickable(enabled = enabled) { onMedia("playpause", null) },
                        contentAlignment = Alignment.Center,
                    ) {
                        Icon(
                            imageVector = if (media.isPlaying) Icons.Filled.Pause else Icons.Filled.PlayArrow,
                            contentDescription = "Reproducir",
                            tint = VexaColors.OnAccent,
                            modifier = Modifier.size(22.dp),
                        )
                    }
                    MediaIcon(Icons.Filled.SkipNext, false, enabled && media.canNext) { onMedia("next", null) }
                    MediaIcon(Icons.Filled.Repeat, media.repeat != null && media.repeat != "none", enabled) { onMedia("repeat", null) }
                }
                }
            }
        }
    }
}

@Composable
private fun MediaIcon(
    icon: androidx.compose.ui.graphics.vector.ImageVector,
    active: Boolean,
    enabled: Boolean,
    onClick: () -> Unit,
) {
    Icon(
        imageVector = icon,
        contentDescription = null,
        tint = when {
            !enabled -> VexaColors.Surface3
            active -> LocalAccent.current
            else -> VexaColors.Text2
        },
        modifier = Modifier
            .size(30.dp)
            .clip(CircleShape)
            .clickable(enabled = enabled) { onClick() }
            .padding(6.dp),
    )
}

@Composable
private fun ClockWidget(widget: WidgetInstance) {
    val showSeconds = widget.config.boolean("seconds", false)
    val use24h = widget.config.string("format", "24") != "12"
    var now by remember { mutableStateOf(LocalDateTime.now()) }
    LaunchedEffect(showSeconds) {
        while (true) {
            now = LocalDateTime.now()
            delay(if (showSeconds) 500 else 5_000)
        }
    }
    val pattern = if (use24h) (if (showSeconds) "HH:mm:ss" else "HH:mm") else (if (showSeconds) "h:mm:ss" else "h:mm")
    CardSurface(Modifier.fillMaxSize()) {
        Column(
            Modifier.fillMaxSize().padding(14.dp),
            verticalArrangement = Arrangement.Center,
        ) {
            Text(
                text = now.format(DateTimeFormatter.ofPattern(pattern)),
                color = VexaColors.Text,
                fontSize = 34.sp,
                fontFamily = GeistMono,
                fontWeight = FontWeight.Medium,
            )
            Text(
                text = now.format(DateTimeFormatter.ofPattern("EEE d MMM", Locale("es", "AR"))),
                color = VexaColors.Muted,
                fontSize = 11.sp,
            )
        }
    }
}

@Composable
private fun TelemetryWidget(widget: WidgetInstance, telemetry: Map<String, Double>) {
    val keys = widget.config.stringList("metrics").ifEmpty {
        listOf("cpu.load", "cpu.temp", "gpu.load", "gpu.temp")
    }.take(4)
    val segments = widget.config.string("style", "segmented") != "numbers"
    val accent = LocalAccent.current

    CardSurface(Modifier.fillMaxSize()) {
        Column(
            Modifier.fillMaxSize().padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterVertically),
        ) {
            keys.forEach { key ->
                val value = telemetry[key]
                val info = Metrics.of(key)
                val fraction = value?.let { (it / info.max).coerceIn(0.0, 1.0).toFloat() } ?: 0f
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Text(
                        text = info.label,
                        color = VexaColors.Text2,
                        fontSize = 11.sp,
                        letterSpacing = 0.6.sp,
                        modifier = Modifier.width(50.dp),
                    )
                    if (segments) {
                        Row(Modifier.weight(1f), horizontalArrangement = Arrangement.spacedBy(3.dp)) {
                            repeat(12) { index ->
                                val lit = fraction * 12f > index
                                Box(
                                    Modifier
                                        .weight(1f)
                                        .height(8.dp)
                                        .clip(RoundedCornerShape(2.dp))
                                        .background(if (lit) accent else VexaColors.Surface3)
                                )
                            }
                        }
                    } else {
                        Spacer(Modifier.weight(1f))
                    }
                    Text(
                        text = value?.let { Metrics.format(key, it) } ?: "—",
                        color = VexaColors.Text,
                        fontSize = 13.sp,
                        fontFamily = GeistMono,
                        modifier = Modifier.width(64.dp),
                        textAlign = androidx.compose.ui.text.style.TextAlign.End,
                    )
                }
            }
        }
    }
}

@Composable
private fun MixerWidget(
    widget: WidgetInstance,
    states: Map<String, JsonElement>,
    apps: List<AudioApp>,
    enabled: Boolean,
    onVolume: (Int) -> Unit,
    onMute: () -> Unit,
    onAppVolume: (String, Int) -> Unit,
    onAppMute: (String, Boolean) -> Unit,
) {
    val master = (states["audio.masterVolume"] as? kotlinx.serialization.json.JsonPrimitive)?.content?.toFloatOrNull() ?: 50f
    val muted = (states["audio.muted"] as? kotlinx.serialization.json.JsonPrimitive)?.content?.toBoolean() ?: false
    var local by remember { mutableStateOf<Float?>(null) }
    var lastSent by remember { mutableLongStateOf(0L) }
    val value = local ?: master
    val accent = LocalAccent.current

    // The PC confirms the volume with a `state.update`; sending while dragging
    // keeps the fader live instead of waiting for the finger to lift.
    fun emitMaster(next: Float) {
        local = next
        val now = System.currentTimeMillis()
        if (now - lastSent > 120) {
            lastSent = now
            onVolume(next.toInt())
        }
    }

    CardSurface(Modifier.fillMaxSize()) {
        Row(Modifier.fillMaxSize().padding(12.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Box(
                Modifier
                    .width(14.dp)
                    .fillMaxHeight()
                    .clip(RoundedCornerShape(7.dp))
                    .background(VexaColors.Surface3)
                    .pointerInput(enabled) {
                        if (!enabled) return@pointerInput
                        detectDragGestures(
                            onDragEnd = { local?.let { onVolume(it.toInt()) } },
                            onDragCancel = { local = null },
                        ) { change, _ ->
                            change.consume()
                            emitMaster((100f * (1f - change.position.y / size.height)).coerceIn(0f, 100f))
                        }
                    }
                    .pointerInput(enabled) {
                        if (!enabled) return@pointerInput
                        detectTapGestures { offset ->
                            val next = (100f * (1f - offset.y / size.height)).coerceIn(0f, 100f)
                            local = next
                            onVolume(next.toInt())
                        }
                    },
                contentAlignment = Alignment.BottomCenter,
            ) {
                Box(
                    Modifier
                        .fillMaxWidth()
                        .fillMaxHeight(value / 100f)
                        .background(accent)
                )
            }
            Column(Modifier.weight(1f)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text("GENERAL", color = VexaColors.Muted, fontSize = 9.sp, letterSpacing = 0.8.sp)
                        Text(
                            text = "${value.toInt()}%",
                            color = VexaColors.Text,
                            fontSize = 18.sp,
                            fontFamily = GeistMono,
                        )
                    }
                    Box(
                        Modifier
                            .clip(RoundedCornerShape(999.dp))
                            .border(1.dp, VexaColors.Hairline, RoundedCornerShape(999.dp))
                            .clickable(enabled = enabled) { onMute() }
                            .padding(horizontal = 8.dp, vertical = 4.dp),
                    ) {
                        Icon(
                            imageVector = if (muted) Icons.Filled.VolumeOff else Icons.Filled.VolumeUp,
                            contentDescription = "Silenciar",
                            tint = if (muted) VexaColors.Danger else VexaColors.Text2,
                            modifier = Modifier.size(15.dp),
                        )
                    }
                }

                // One row per process with a live audio session on the PC.
                if (apps.isEmpty()) {
                    Spacer(Modifier.height(6.dp))
                    Text(
                        text = if (enabled) "Ninguna app emite sonido" else "Sin conexión",
                        color = VexaColors.Muted,
                        fontSize = 10.sp,
                    )
                } else {
                    Column(
                        Modifier
                            .padding(top = 6.dp)
                            .verticalScroll(rememberScrollState()),
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        apps.take(8).forEach { app ->
                            AppMixerRow(
                                app = app,
                                enabled = enabled,
                                accent = accent,
                                onVolume = onAppVolume,
                                onMute = onAppMute,
                            )
                        }
                    }
                }
            }
        }
    }
}

/** One mixer strip: dot when the app is really sounding, slider, mute. */
@Composable
private fun AppMixerRow(
    app: AudioApp,
    enabled: Boolean,
    accent: Color,
    onVolume: (String, Int) -> Unit,
    onMute: (String, Boolean) -> Unit,
) {
    var local by remember(app.process) { mutableStateOf(app.volume.toFloat()) }
    var dragging by remember(app.process) { mutableStateOf(false) }
    var lastSent by remember(app.process) { mutableLongStateOf(0L) }
    LaunchedEffect(app.volume) { if (!dragging) local = app.volume.toFloat() }
    val sounding = app.peak > 3 && !app.muted

    Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Box(
            Modifier
                .size(5.dp)
                .clip(CircleShape)
                .background(if (sounding) accent else VexaColors.Surface3)
        )
        Text(
            text = app.name,
            color = if (app.muted) VexaColors.Muted else VexaColors.Text2,
            fontSize = 10.sp,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.width(56.dp),
        )
        Box(
            Modifier
                .weight(1f)
                .height(16.dp)
                .pointerInput(app.process, enabled) {
                    if (!enabled) return@pointerInput
                    detectDragGestures(
                        onDragStart = { dragging = true },
                        onDragEnd = {
                            dragging = false
                            onVolume(app.process, local.toInt())
                        },
                        onDragCancel = { dragging = false },
                    ) { change, _ ->
                        change.consume()
                        local = (100f * (change.position.x / size.width)).coerceIn(0f, 100f)
                        val now = System.currentTimeMillis()
                        if (now - lastSent > 140) {
                            lastSent = now
                            onVolume(app.process, local.toInt())
                        }
                    }
                }
                .pointerInput(app.process, enabled) {
                    if (!enabled) return@pointerInput
                    detectTapGestures { offset ->
                        local = (100f * (offset.x / size.width)).coerceIn(0f, 100f)
                        onVolume(app.process, local.toInt())
                    }
                },
            contentAlignment = Alignment.CenterStart,
        ) {
            Box(
                Modifier
                    .fillMaxWidth()
                    .height(4.dp)
                    .clip(RoundedCornerShape(2.dp))
                    .background(VexaColors.Surface3)
            )
            Box(
                Modifier
                    .fillMaxWidth(local / 100f)
                    .height(4.dp)
                    .clip(RoundedCornerShape(2.dp))
                    .background(if (app.muted) VexaColors.Muted else accent)
            )
        }
        Text(
            text = "${local.toInt()}",
            color = VexaColors.Muted,
            fontSize = 9.sp,
            fontFamily = GeistMono,
            textAlign = androidx.compose.ui.text.style.TextAlign.End,
            modifier = Modifier.width(20.dp),
        )
        Icon(
            imageVector = if (app.muted) Icons.Filled.VolumeOff else Icons.Filled.VolumeUp,
            contentDescription = "Silenciar ${app.name}",
            tint = if (app.muted) VexaColors.Danger else VexaColors.Text2,
            modifier = Modifier
                .size(18.dp)
                .clip(CircleShape)
                .clickable(enabled = enabled) { onMute(app.process, !app.muted) },
        )
    }
}

@Composable
private fun AudioOutputWidget(
    states: Map<String, JsonElement>,
    enabled: Boolean,
    onVolume: (Int) -> Unit,
    onMute: () -> Unit,
) {
    val master = (states["audio.masterVolume"] as? kotlinx.serialization.json.JsonPrimitive)?.content?.toFloatOrNull() ?: 50f
    val muted = (states["audio.muted"] as? kotlinx.serialization.json.JsonPrimitive)?.content?.toBoolean() ?: false
    CardSurface(Modifier.fillMaxSize()) {
        Column(
            Modifier.fillMaxSize().padding(12.dp),
            verticalArrangement = Arrangement.SpaceBetween,
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Icon(
                    imageVector = if (muted) Icons.Filled.VolumeOff else Icons.Filled.VolumeUp,
                    contentDescription = null,
                    tint = if (muted) VexaColors.Danger else LocalAccent.current,
                    modifier = Modifier.size(20.dp),
                )
                Text(
                    text = "Salida de audio",
                    color = VexaColors.Text2,
                    fontSize = 12.sp,
                    modifier = Modifier.padding(start = 8.dp),
                )
            }
            Text(
                text = "${master.toInt()}%",
                color = VexaColors.Text,
                fontSize = 26.sp,
                fontFamily = GeistMono,
            )
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                MiniButton(if (muted) "Activar" else "Silenciar", enabled) { onMute() }
                MiniButton("-10", enabled) { onVolume((master - 10).coerceIn(0f, 100f).toInt()) }
                MiniButton("+10", enabled) { onVolume((master + 10).coerceIn(0f, 100f).toInt()) }
            }
        }
    }
}

@Composable
private fun MiniButton(label: String, enabled: Boolean, onClick: () -> Unit) {
    Box(
        Modifier
            .clip(RoundedCornerShape(999.dp))
            .border(1.dp, VexaColors.Hairline, RoundedCornerShape(999.dp))
            .clickable(enabled = enabled) { onClick() }
            .padding(horizontal = 10.dp, vertical = 5.dp),
    ) {
        Text(label, color = VexaColors.Text2, fontSize = 11.sp)
    }
}

@Composable
private fun ActiveAppWidget(foreground: ForegroundInfo, boardName: String?, online: Boolean) {
    val appName = foreground.name.ifBlank { if (online) "Escritorio" else "Ninguna" }
    CardSurface(Modifier.fillMaxSize()) {
        Column(
            Modifier.fillMaxSize().padding(12.dp),
            verticalArrangement = Arrangement.Center,
        ) {
            Text("APP ACTIVA", color = VexaColors.Muted, fontSize = 9.sp, letterSpacing = 0.8.sp)
            Text(
                text = appName,
                color = VexaColors.Text,
                fontSize = 15.sp,
                fontWeight = FontWeight.Medium,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.padding(top = 4.dp),
            )
            if (foreground.title.isNotBlank()) {
                Text(
                    text = foreground.title,
                    color = VexaColors.Text2,
                    fontSize = 10.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            if (!boardName.isNullOrBlank()) {
                Text(
                    text = "Botonera: $boardName",
                    color = VexaColors.Muted,
                    fontSize = 9.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 6.dp)) {
                Box(
                    Modifier
                        .size(6.dp)
                        .clip(CircleShape)
                        .background(if (online) VexaColors.Ok else VexaColors.Muted)
                )
                Text(
                    text = if (online) "En primer plano" else "Sin conexión",
                    color = VexaColors.Muted,
                    fontSize = 10.sp,
                    modifier = Modifier.padding(start = 6.dp),
                )
            }
        }
    }
}

@Composable
private fun QuickKeysWidget(
    widget: WidgetInstance,
    enabled: Boolean,
    onAction: (String, JsonElement?) -> Unit,
) {
    val buttons = remember(widget.config) {
        (widget.config["buttons"] as? kotlinx.serialization.json.JsonArray)?.mapNotNull { element ->
            runCatching { ProtocolJson.decodeFromJsonElement(DeckButton.serializer(), element) }.getOrNull()
        } ?: emptyList()
    }
    CardSurface(Modifier.fillMaxSize()) {
        Row(
            Modifier.fillMaxSize().padding(8.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            buttons.take(4).forEach { button ->
                Keycap(
                    label = button.label,
                    icon = button.icon.value,
                    iconKind = button.icon.kind,
                    modifier = Modifier.weight(1f).fillMaxHeight(),
                    compact = true,
                    onTap = { if (enabled) onAction(button.id, null) },
                )
            }
            if (buttons.isEmpty()) {
                Text(
                    "Sin teclas rápidas",
                    color = VexaColors.Muted,
                    fontSize = 11.sp,
                    modifier = Modifier.align(Alignment.CenterVertically),
                )
            }
        }
    }
}

@Composable
private fun ClipboardWidget(onOpen: () -> Unit) {
    CardSurface(Modifier.fillMaxSize()) {
        Column(
            Modifier
                .fillMaxSize()
                .clickable { onOpen() }
                .padding(12.dp),
            verticalArrangement = Arrangement.SpaceBetween,
        ) {
            Text("PORTAPAPELES", color = VexaColors.Muted, fontSize = 9.sp, letterSpacing = 0.8.sp)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Icon(Icons.Filled.ContentCopy, null, tint = VexaColors.Text2, modifier = Modifier.size(18.dp))
                Icon(Icons.Filled.ContentPaste, null, tint = VexaColors.Text2, modifier = Modifier.size(18.dp))
                Text("Abrir utilidades", color = VexaColors.Text2, fontSize = 12.sp)
            }
        }
    }
}

@Composable
private fun TimerWidget(widget: WidgetInstance) {
    val minutes = widget.config.int("minutes", 25).coerceIn(1, 180)
    var remaining by remember(widget.id) { mutableStateOf(minutes * 60) }
    var running by remember(widget.id) { mutableStateOf(false) }
    val accent = LocalAccent.current

    LaunchedEffect(running) {
        while (running && remaining > 0) {
            delay(1000)
            remaining -= 1
        }
        if (remaining <= 0) running = false
    }

    CardSurface(Modifier.fillMaxSize()) {
        Column(
            Modifier.fillMaxSize().padding(12.dp),
            verticalArrangement = Arrangement.SpaceBetween,
        ) {
            Text("TEMPORIZADOR", color = VexaColors.Muted, fontSize = 9.sp, letterSpacing = 0.8.sp)
            Text(
                text = "%02d:%02d".format(remaining / 60, remaining % 60),
                color = if (remaining == 0) accent else VexaColors.Text,
                fontSize = 30.sp,
                fontFamily = GeistMono,
            )
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                MiniButton(if (running) "Pausar" else "Iniciar", true) { running = !running }
                MiniButton("Reiniciar", true) { remaining = minutes * 60; running = false }
            }
        }
    }
}

private fun formatTime(ms: Long): String {
    val total = (ms / 1000).coerceAtLeast(0)
    val minutes = total / 60
    val seconds = total % 60
    return "%d:%02d".format(minutes, seconds)
}

@Suppress("unused")
private fun PreviewBackground() = Brush.verticalGradient(listOf(Color.Black, Color.Black))
