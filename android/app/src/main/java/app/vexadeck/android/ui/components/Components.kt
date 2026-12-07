package app.vexadeck.android.ui.components

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import android.graphics.BitmapFactory
import android.util.Base64
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Album
import androidx.compose.material.icons.filled.ArrowBack
import androidx.compose.material.icons.filled.Bolt
import androidx.compose.material.icons.filled.Build
import androidx.compose.material.icons.filled.CallSplit
import androidx.compose.material.icons.filled.CameraAlt
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.ContentPaste
import androidx.compose.material.icons.filled.Monitor
import androidx.compose.material.icons.filled.ExpandMore
import androidx.compose.material.icons.filled.Folder
import androidx.compose.material.icons.filled.GridView
import androidx.compose.material.icons.filled.Lock
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.MusicNote
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PhotoCamera
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.PowerSettingsNew
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Repeat
import androidx.compose.material.icons.filled.Save
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Shuffle
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.material.icons.filled.SkipPrevious
import androidx.compose.material.icons.filled.SportsEsports
import androidx.compose.material.icons.filled.Terminal
import androidx.compose.material.icons.filled.Timer
import androidx.compose.material.icons.filled.VolumeOff
import androidx.compose.material.icons.filled.VolumeUp
import androidx.compose.material.icons.filled.Wifi
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import coil.compose.AsyncImage
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.vexadeck.android.data.Metrics
import app.vexadeck.android.data.Mode
import app.vexadeck.android.ui.theme.GeistMono
import app.vexadeck.android.ui.theme.LocalAccent
import app.vexadeck.android.ui.theme.VexaColors

/**
 * The 160 line icons shipped in `assets/icons/buttons` (design/buttons). They
 * win over the vector fallback so a button looks the same in Studio and here.
 */
private val iconBankCache = mutableMapOf<String, ImageBitmap?>()
private val dataUrlIconCache = mutableMapOf<String, ImageBitmap?>()

@Composable
private fun dataUrlIcon(value: String): ImageBitmap? {
    if (!value.startsWith("data:", ignoreCase = true)) return null
    return remember(value) {
        dataUrlIconCache.getOrPut(value) {
            if (dataUrlIconCache.size > 128) dataUrlIconCache.clear()
            runCatching {
                val comma = value.indexOf(',')
                if (comma < 0) return@runCatching null
                val bytes = Base64.decode(value.substring(comma + 1), Base64.DEFAULT)
                BitmapFactory.decodeByteArray(bytes, 0, bytes.size)?.asImageBitmap()
            }.getOrNull()
        }
    }
}

@Composable
private fun bankIcon(value: String): ImageBitmap? {
    val context = LocalContext.current
    val key = value.removePrefix("lucide:").lowercase()
    return remember(key) {
        iconBankCache.getOrPut(key) {
            runCatching {
                context.assets.open("icons/buttons/$key.png").use { stream ->
                    BitmapFactory.decodeStream(stream)?.asImageBitmap()
                }
            }.getOrNull()
        }
    }
}

fun iconFor(value: String): ImageVector = when (value.lowercase()) {
    "power", "power-settings", "shutdown", "apagar" -> Icons.Filled.PowerSettingsNew
    "mic", "microphone", "microfono", "micrófono" -> Icons.Filled.Mic
    "lock", "bloquear" -> Icons.Filled.Lock
    "camera", "captura", "screenshot" -> Icons.Filled.PhotoCamera
    "camera-2" -> Icons.Filled.CameraAlt
    "album", "disc", "spotify" -> Icons.Filled.Album
    "music", "musica", "música", "nowplaying" -> Icons.Filled.MusicNote
    "terminal" -> Icons.Filled.Terminal
    "git", "branch", "git-branch" -> Icons.Filled.CallSplit
    "build", "hammer" -> Icons.Filled.Build
    "paste", "pegar" -> Icons.Filled.ContentPaste
    "copy", "copiar" -> Icons.Filled.ContentCopy
    "volume", "audio", "altavoz" -> Icons.Filled.VolumeUp
    "mute", "silencio" -> Icons.Filled.VolumeOff
    "settings", "configuracion", "configuración", "ajustes" -> Icons.Filled.Settings
    "folder", "archivos", "carpeta" -> Icons.Filled.Folder
    "game", "gamepad", "jugar", "gaming" -> Icons.Filled.SportsEsports
    "bolt", "flash", "quick" -> Icons.Filled.Bolt
    "save" -> Icons.Filled.Save
    "wifi", "lan" -> Icons.Filled.Wifi
    "refresh" -> Icons.Filled.Refresh
    "timer" -> Icons.Filled.Timer
    "grid", "dashboard" -> Icons.Filled.GridView
    "monitor", "pc", "desktop" -> Icons.Filled.Monitor
    "back", "volver" -> Icons.Filled.ArrowBack
    else -> Icons.Filled.GridView
}

/**
 * A physical-looking key: matte surface, hairline border, top sheen and an
 * underglow that lights up only while pressed (or for an active toggle).
 */
@Composable
fun Keycap(
    label: String,
    icon: String,
    modifier: Modifier = Modifier,
    iconKind: String = "lucide",
    accent: Color = LocalAccent.current,
    active: Boolean = false,
    compact: Boolean = false,
    onTap: () -> Unit = {},
    onLongPress: (() -> Unit)? = null,
) {
    var pressed by remember { mutableStateOf(false) }
    val glow by animateFloatAsState(
        targetValue = if (pressed) 1f else if (active) 0.3f else 0f,
        animationSpec = spring(dampingRatio = 0.8f, stiffness = Spring.StiffnessMediumLow),
        label = "glow",
    )
    val scale by animateFloatAsState(
        targetValue = if (pressed) 0.97f else 1f,
        animationSpec = spring(dampingRatio = 0.8f, stiffness = Spring.StiffnessMedium),
        label = "scale",
    )
    val borderColor = if (active) accent.copy(alpha = 0.85f) else VexaColors.Hairline
    val iconColor = if (active) accent else VexaColors.Text
    val shape = RoundedCornerShape(20.dp)

    val isCustomImage = iconKind.equals("exe", ignoreCase = true) ||
        iconKind.equals("image", ignoreCase = true) ||
        icon.startsWith("data:", ignoreCase = true)
    val customBitmap = if (isCustomImage) dataUrlIcon(icon) else null
    val bank = if (!isCustomImage) bankIcon(icon) else null
    val glyphSize = if (compact) 20.dp else 26.dp

    Box(
        modifier = modifier
            .graphicsLayer {
                scaleX = scale
                scaleY = scale
            }
            .clip(shape)
            .background(VexaColors.Surface2)
            .border(1.dp, borderColor, shape)
            .drawBehind {
                if (glow > 0f) {
                    drawRect(
                        brush = Brush.verticalGradient(
                            listOf(accent.copy(alpha = 0.30f * glow), Color.Transparent)
                        )
                    )
                }
                // Subtle anodized top reflection.
                drawRect(
                    brush = Brush.verticalGradient(
                        0f to Color.White.copy(alpha = 0.06f),
                        0.35f to Color.Transparent,
                    )
                )
            }
            .pointerInput(Unit) {
                detectTapGestures(
                    onPress = { pressed = true; tryAwaitRelease(); pressed = false },
                    onTap = { onTap() },
                    onLongPress = { onLongPress?.invoke() },
                )
            },
        contentAlignment = Alignment.Center,
    ) {
        Column(horizontalAlignment = Alignment.CenterHorizontally) {
            if (customBitmap != null) {
                Image(
                    bitmap = customBitmap,
                    contentDescription = label,
                    contentScale = ContentScale.Fit,
                    modifier = Modifier
                        .size(glyphSize)
                        .clip(RoundedCornerShape(6.dp)),
                )
            } else if (isCustomImage && (icon.startsWith("http://", ignoreCase = true) || icon.startsWith("https://", ignoreCase = true))) {
                AsyncImage(
                    model = icon,
                    contentDescription = label,
                    contentScale = ContentScale.Fit,
                    modifier = Modifier
                        .size(glyphSize)
                        .clip(RoundedCornerShape(6.dp)),
                )
            } else if (bank != null) {
                Image(
                    bitmap = bank,
                    contentDescription = label,
                    colorFilter = ColorFilter.tint(iconColor),
                    modifier = Modifier.size(glyphSize),
                )
            } else {
                Icon(
                    imageVector = iconFor(icon),
                    contentDescription = label,
                    tint = iconColor,
                    modifier = Modifier.size(glyphSize),
                )
            }
            if (label.isNotBlank() && !compact) {
                Text(
                    text = label,
                    color = VexaColors.Text2,
                    fontSize = 11.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(top = 6.dp, start = 4.dp, end = 4.dp),
                )
            }
        }
    }
}

@Composable
fun SegmentedModes(
    modes: List<Mode>,
    activeId: String?,
    accent: Color,
    onSelect: (String) -> Unit,
    modifier: Modifier = Modifier,
) {
    Row(
        modifier = modifier
            .clip(RoundedCornerShape(999.dp))
            .background(VexaColors.Surface1)
            .border(1.dp, VexaColors.Hairline, RoundedCornerShape(999.dp))
            .padding(3.dp),
        horizontalArrangement = Arrangement.spacedBy(2.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        modes.take(4).forEach { mode ->
            val selected = mode.id == activeId
            Box(
                modifier = Modifier
                    .clip(RoundedCornerShape(999.dp))
                    .background(if (selected) accent else Color.Transparent)
                    .pointerInput(mode.id) { detectTapGestures { onSelect(mode.id) } }
                    .padding(horizontal = 14.dp, vertical = 5.dp),
            ) {
                Text(
                    text = mode.name,
                    color = if (selected) VexaColors.OnAccent else VexaColors.Text2,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Medium,
                    maxLines = 1,
                )
            }
        }
    }
}

@Composable
fun PcChip(name: String, color: Color, online: Boolean, modifier: Modifier = Modifier) {
    Row(
        modifier = modifier
            .clip(RoundedCornerShape(999.dp))
            .background(VexaColors.Surface1)
            .border(1.dp, VexaColors.Hairline, RoundedCornerShape(999.dp))
            .padding(horizontal = 10.dp, vertical = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Box(
            Modifier
                .size(7.dp)
                .clip(CircleShape)
                .background(if (online) color else VexaColors.Muted)
        )
        Text(
            text = name.uppercase(),
            color = VexaColors.Text2,
            fontSize = 11.sp,
            letterSpacing = 0.8.sp,
            maxLines = 1,
        )
    }
}

@Composable
fun Label(text: String, modifier: Modifier = Modifier, color: Color = VexaColors.Muted) {
    Text(
        text = text.uppercase(),
        color = color,
        fontSize = 10.sp,
        letterSpacing = 0.9.sp,
        fontWeight = FontWeight.Medium,
        modifier = modifier,
    )
}

@Composable
fun TelemetryStrip(
    metrics: List<String>,
    values: Map<String, Double>,
    accent: Color,
    alertedMetric: String?,
    modifier: Modifier = Modifier,
) {
    if (metrics.isEmpty()) return
    Row(
        modifier = modifier
            .fillMaxWidth()
            .background(VexaColors.Bg.copy(alpha = 0.97f))
            .padding(horizontal = 12.dp, vertical = 3.dp),
        horizontalArrangement = Arrangement.spacedBy(16.dp, Alignment.CenterHorizontally),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        metrics.take(6).forEach { key ->
            val value = values[key]
            val info = Metrics.of(key)
            val fraction = if (value == null) 0f else (value / info.max).coerceIn(0.0, 1.0).toFloat()
            val color by animateColorAsState(
                targetValue = when {
                    fraction >= 0.9 -> VexaColors.Danger
                    fraction >= 0.7 -> VexaColors.Warn
                    else -> accent
                },
                label = "metricColor",
            )
            Column(modifier = Modifier.width(76.dp)) {
                Text(
                    text = if (value == null) "${info.label} —" else "${info.label} ${Metrics.format(key, value)}",
                    color = if (alertedMetric == key) VexaColors.Danger else VexaColors.Text2,
                    fontSize = 10.sp,
                    fontFamily = GeistMono,
                    maxLines = 1,
                )
                Box(
                    Modifier
                        .fillMaxWidth()
                        .padding(top = 2.dp)
                        .height(3.dp)
                        .clip(RoundedCornerShape(2.dp))
                        .background(VexaColors.Surface3)
                ) {
                    Box(
                        Modifier
                            .fillMaxWidth(fraction)
                            .height(3.dp)
                            .background(color)
                    )
                }
            }
        }
    }
}

/** Very subtle 24 dp dot grid, drawn once per composition. */
@Composable
fun DotGrid(modifier: Modifier = Modifier) {
    Canvas(modifier.fillMaxSize()) {
        val step = 24.dp.toPx()
        val radius = 1.dp.toPx() / 2f
        val color = Color.White.copy(alpha = 0.04f)
        var y = 0f
        while (y < size.height) {
            var x = 0f
            while (x < size.width) {
                drawCircle(color, radius, Offset(x, y))
                x += step
            }
            y += step
        }
    }
}

@Composable
fun CardSurface(
    modifier: Modifier = Modifier,
    accentBorder: Boolean = false,
    accent: Color = LocalAccent.current,
    content: @Composable androidx.compose.foundation.layout.BoxScope.() -> Unit,
) {
    val shape = RoundedCornerShape(24.dp)
    Box(
        modifier = modifier
            .clip(shape)
            .background(VexaColors.Surface1)
            .border(1.dp, if (accentBorder) accent.copy(alpha = 0.6f) else VexaColors.Hairline, shape)
            .drawBehind {
                drawRect(
                    brush = Brush.verticalGradient(
                        0f to Color.White.copy(alpha = 0.05f),
                        0.3f to Color.Transparent,
                    )
                )
            },
        content = content,
    )
}
