package app.vexadeck.android.ui

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.vexadeck.android.ui.components.iconFor
import app.vexadeck.android.ui.theme.GeistMono
import app.vexadeck.android.ui.theme.LocalAccent
import app.vexadeck.android.ui.theme.VexaColors

/** How long the app keeps trying before offering to power the PC on. */
const val WakeDelayMs = 12_000L

/**
 * Covers the whole app when the PC has been unreachable for a while: the screen
 * fades to black and then a single big power button shows up. It only goes away
 * when the connection comes back, reversing the animation.
 */
@Composable
fun WakeOverlay(
    online: Boolean,
    hostName: String,
    canWake: Boolean,
    onWake: () -> Unit,
) {
    val currentOnline by rememberUpdatedState(online)
    var armed by remember { mutableStateOf(false) }
    var black by remember { mutableStateOf(false) }

    LaunchedEffect(online) {
        if (online) {
            // Let the fade-out animation play before dropping the state.
            armed = false
            black = false
            return@LaunchedEffect
        }
        kotlinx.coroutines.delay(WakeDelayMs)
        if (currentOnline) return@LaunchedEffect
        armed = true
        kotlinx.coroutines.delay(600)
        if (currentOnline) return@LaunchedEffect
        black = true
    }

    val backdrop by animateFloatAsState(
        targetValue = if (armed) 1f else 0f,
        animationSpec = tween(durationMillis = if (armed) 900 else 550),
        label = "wake-backdrop",
    )
    val button by animateFloatAsState(
        targetValue = if (black) 1f else 0f,
        animationSpec = tween(durationMillis = if (black) 420 else 260),
        label = "wake-button",
    )

    // Nothing is drawn (and no touches are caught) while the overlay is idle.
    if (backdrop <= 0.01f) return

    val accent = LocalAccent.current
    Box(
        modifier = Modifier
            .fillMaxSize()
            .graphicsLayer { alpha = backdrop }
            .background(
                Brush.verticalGradient(
                    listOf(Color.Black, Color.Black, Color(0xFF07080A))
                )
            ),
        contentAlignment = Alignment.Center,
    ) {
        Column(
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(18.dp),
            modifier = Modifier.padding(32.dp),
        ) {
            Box(
                modifier = Modifier
                    .size(168.dp)
                    .alpha(button)
                    .scale(0.88f + 0.12f * button)
                    .clip(CircleShape)
                    .background(Color(0xFF12151B))
                    .border(2.dp, accent.copy(alpha = 0.55f * button), CircleShape)
                    .pointerInput(canWake, button) {
                        if (!canWake || button < 0.9f) return@pointerInput
                        detectTapGestures { onWake() }
                    },
                contentAlignment = Alignment.Center,
            ) {
                Icon(
                    imageVector = iconFor("power"),
                    contentDescription = "Encender la PC",
                    tint = accent,
                    modifier = Modifier.size(66.dp),
                )
            }

            Text(
                text = "Encender $hostName",
                color = Color.White,
                fontSize = 18.sp,
                modifier = Modifier.alpha(button),
            )
            Text(
                text = if (canWake) {
                    "La PC no responde. Tocá el botón para mandarle el paquete de encendido."
                } else {
                    "No tengo la MAC de esta PC. Emparejala de nuevo por WiFi para poder encenderla desde acá."
                },
                color = VexaColors.Muted,
                fontSize = 11.sp,
                textAlign = TextAlign.Center,
                fontFamily = GeistMono,
                modifier = Modifier.alpha(button),
            )
        }
    }
}
