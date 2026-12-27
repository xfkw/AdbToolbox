package com.xfkw.adbtoolbox.ui.theme

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color

@Immutable
data class AppleColors(
    val bg: Color,
    val surface: Color,
    val subBar: Color,
    val card: Color,
    val border: Color,
    val accent: Color,
    val green: Color,
    val orange: Color,
    val purple: Color,
    val red: Color,
    val textPrimary: Color,
    val textSecondary: Color,
    val textMuted: Color,
    val trackOff: Color,
    val consoleBg: Color = Color(0xFF12141A),
    val consoleFg: Color = Color(0xFFE2E8F0)
)

val DarkAppleColors = AppleColors(
    bg = Color(0xFF141416),
    surface = Color(0xFF1D1D20),
    subBar = Color(0xFF19191D),
    card = Color(0xFF242428),
    border = Color(0xFF323238),
    accent = Color(0xFF0A84FF),
    green = Color(0xFF30D158),
    orange = Color(0xFFFF9F0A),
    purple = Color(0xFFBF5AF2),
    red = Color(0xFFFF453A),
    textPrimary = Color(0xFFF5F5F7),
    textSecondary = Color(0xFF98989D),
    textMuted = Color(0xFF636366),
    trackOff = Color(0xFF3A3A40)
)

val LightAppleColors = AppleColors(
    bg = Color(0xFFF2F2F7),
    surface = Color(0xFFFAFAFC),
    subBar = Color(0xFFEBEBF0),
    card = Color(0xFFFFFFFF),
    border = Color(0xFFDCDCE2),
    accent = Color(0xFF007AFF),
    green = Color(0xFF34C759),
    orange = Color(0xFFFF9500),
    purple = Color(0xFFAF52DE),
    red = Color(0xFFFF3B30),
    textPrimary = Color(0xFF1D1D1F),
    textSecondary = Color(0xFF6E6E73),
    textMuted = Color(0xFF8E8E93),
    trackOff = Color(0xFFE5E5EA)
)

val LocalAppleColors = staticCompositionLocalOf { DarkAppleColors }

@Composable
fun AdbToolboxTheme(
    themeMode: String,
    content: @Composable () -> Unit
) {
    val isDark = when (themeMode) {
        "Light" -> false
        "Auto" -> isSystemInDarkTheme()
        else -> true
    }
    val apple = if (isDark) DarkAppleColors else LightAppleColors
    val m3 = if (isDark) {
        darkColorScheme(
            primary = apple.accent,
            background = apple.bg,
            surface = apple.card,
            onPrimary = Color.White,
            onBackground = apple.textPrimary,
            onSurface = apple.textPrimary,
            error = apple.red
        )
    } else {
        lightColorScheme(
            primary = apple.accent,
            background = apple.bg,
            surface = apple.card,
            onPrimary = Color.White,
            onBackground = apple.textPrimary,
            onSurface = apple.textPrimary,
            error = apple.red
        )
    }

    CompositionLocalProvider(LocalAppleColors provides apple) {
        MaterialTheme(
            colorScheme = m3,
            content = content
        )
    }
}
