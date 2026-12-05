package app.vexadeck.android.ui.theme

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.sp
import app.vexadeck.android.R

val Geist = FontFamily(
    Font(R.font.geist, FontWeight.Normal),
    Font(R.font.geist, FontWeight.Medium),
    Font(R.font.geist, FontWeight.SemiBold),
    Font(R.font.geist, FontWeight.Bold),
)

val GeistMono = FontFamily(
    Font(R.font.geist_mono, FontWeight.Normal),
    Font(R.font.geist_mono, FontWeight.Medium),
)

/**
 * The accent changes with the active Mode (Normal = Brasa, Gaming = Violeta
 * Ion, Creation = Turquesa). Everything else stays in the Obsidiana palette.
 */
val LocalAccent = staticCompositionLocalOf { VexaColors.Accent }
val LocalOled = staticCompositionLocalOf { false }

private val VexaTypography = Typography(
    displaySmall = TextStyle(fontFamily = GeistMono, fontWeight = FontWeight.Medium, fontSize = 34.sp, letterSpacing = (-0.5).sp),
    headlineMedium = TextStyle(fontFamily = GeistMono, fontWeight = FontWeight.Medium, fontSize = 26.sp),
    headlineSmall = TextStyle(fontFamily = Geist, fontWeight = FontWeight.SemiBold, fontSize = 18.sp),
    titleMedium = TextStyle(fontFamily = Geist, fontWeight = FontWeight.SemiBold, fontSize = 15.sp),
    titleSmall = TextStyle(fontFamily = Geist, fontWeight = FontWeight.Medium, fontSize = 13.sp),
    bodyMedium = TextStyle(fontFamily = Geist, fontWeight = FontWeight.Normal, fontSize = 14.sp),
    bodySmall = TextStyle(fontFamily = Geist, fontWeight = FontWeight.Normal, fontSize = 12.sp),
    labelMedium = TextStyle(fontFamily = Geist, fontWeight = FontWeight.Medium, fontSize = 11.sp, letterSpacing = 0.8.sp),
    labelSmall = TextStyle(fontFamily = Geist, fontWeight = FontWeight.Normal, fontSize = 10.sp, letterSpacing = 0.6.sp),
)

@Composable
fun VexaTheme(
    accent: Color = VexaColors.Accent,
    oled: Boolean = false,
    content: @Composable () -> Unit,
) {
    val background = if (oled) Color.Black else VexaColors.Bg
    val scheme = darkColorScheme(
        primary = accent,
        onPrimary = VexaColors.OnAccent,
        secondary = VexaColors.Ok,
        background = background,
        onBackground = VexaColors.Text,
        surface = VexaColors.Surface1,
        onSurface = VexaColors.Text,
        surfaceVariant = VexaColors.Surface2,
        onSurfaceVariant = VexaColors.Text2,
        outline = VexaColors.Hairline,
        error = VexaColors.Danger,
    )
    CompositionLocalProvider(LocalAccent provides accent, LocalOled provides oled) {
        MaterialTheme(colorScheme = scheme, typography = VexaTypography, content = content)
    }
}

fun parseColor(value: String?, fallback: Color = VexaColors.Accent): Color {
    if (value.isNullOrBlank()) return fallback
    return runCatching {
        val clean = value.removePrefix("#")
        val argb = when (clean.length) {
            6 -> 0xFF000000L or clean.toLong(16)
            8 -> clean.toLong(16)
            else -> return fallback
        }
        Color(argb.toInt())
    }.getOrDefault(fallback)
}

@Suppress("unused")
@Composable
private fun SystemDark(): Boolean = isSystemInDarkTheme()
