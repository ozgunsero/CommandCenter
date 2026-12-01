package com.seroteknoloji.commandcenter.ui.theme

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.ExperimentalTextApi
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontVariation
import com.seroteknoloji.commandcenter.R
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.sp

/** design-system/commandcenter/MASTER.md → "Proje geçersiz kılmaları". Dinamik renk kapalı. */
@Immutable
data class StatusColors(
    val ok: Color, val active: Color, val warn: Color, val critical: Color, val neutral: Color,
    val warnContainer: Color, val okContainer: Color,
    val brandPrimary: Color, val brandAccent: Color,
    val chartLine: Color, val chartGrid: Color,
) {
    fun forRole(role: String) = when (role) {
        "ok" -> ok; "active" -> active; "warn" -> warn; "critical" -> critical; else -> neutral
    }
}

private val LightStatus = StatusColors(
    ok = Color(0xFF1E8E3E), active = Color(0xFF1A66D2), warn = Color(0xFFD9650B), critical = Color(0xFFB54708), neutral = Color(0xFF5B616B),
    warnContainer = Color(0xFFFFF3E8), okContainer = Color(0xFFE9F6EC),
    brandPrimary = Color(0xFF1570DB), brandAccent = Color(0xFFD9650B),
    chartLine = Color(0xFF1A66D2), chartGrid = Color(0xFFD9DCE1),
)

private val DarkStatus = StatusColors(
    ok = Color(0xFF4CC26B), active = Color(0xFF5B9BFF), warn = Color(0xFFFF9A3D), critical = Color(0xFFFFB066), neutral = Color(0xFF9AA0A8),
    warnContainer = Color(0xFF33200E), okContainer = Color(0xFF11281A),
    brandPrimary = Color(0xFF2E9BFF), brandAccent = Color(0xFFFF8A1F),
    chartLine = Color(0xFF5B9BFF), chartGrid = Color(0xFF2C3036),
)

private val LightColors = lightColorScheme(
    primary = Color(0xFF1A66D2), onPrimary = Color.White,
    primaryContainer = Color(0xFFDCE8FB), onPrimaryContainer = Color(0xFF0C3570),
    secondary = Color(0xFFD9650B), onSecondary = Color.White,
    // Tonal yüzeyler nötr-mavi; turuncu yalnızca vurgu/seçili eylem ve uyarı için.
    secondaryContainer = Color(0xFFE3E9F2), onSecondaryContainer = Color(0xFF16345E),
    tertiary = Color(0xFF1E8E3E), onTertiary = Color.White,
    background = Color(0xFFF4F5F7), onBackground = Color(0xFF1B1D21),
    surface = Color(0xFFF4F5F7), onSurface = Color(0xFF1B1D21),
    surfaceVariant = Color(0xFFE6E8EC), onSurfaceVariant = Color(0xFF4F555E),
    surfaceContainerLowest = Color.White, surfaceContainerLow = Color.White, surfaceContainer = Color(0xFFFFFFFF),
    surfaceContainerHigh = Color(0xFFEEF0F3), surfaceContainerHighest = Color(0xFFE6E8EC),
    outline = Color(0xFFB9BEC6), outlineVariant = Color(0xFFD9DCE1),
    error = Color(0xFFB54708), onError = Color.White,
)

private val DarkColors = darkColorScheme(
    primary = Color(0xFF5B9BFF), onPrimary = Color(0xFF041B3D),
    primaryContainer = Color(0xFF173A6B), onPrimaryContainer = Color(0xFFD6E5FF),
    secondary = Color(0xFFFF9A3D), onSecondary = Color(0xFF3A1A00),
    secondaryContainer = Color(0xFF253042), onSecondaryContainer = Color(0xFFD6E5FF),
    tertiary = Color(0xFF4CC26B), onTertiary = Color(0xFF00210B),
    background = Color(0xFF0F1114), onBackground = Color(0xFFE8EAED),
    surface = Color(0xFF0F1114), onSurface = Color(0xFFE8EAED),
    surfaceVariant = Color(0xFF22262B), onSurfaceVariant = Color(0xFFA9AFB7),
    surfaceContainerLowest = Color(0xFF0B0D10), surfaceContainerLow = Color(0xFF16181C), surfaceContainer = Color(0xFF16181C),
    surfaceContainerHigh = Color(0xFF1E2126), surfaceContainerHighest = Color(0xFF262A30),
    outline = Color(0xFF4A5059), outlineVariant = Color(0xFF2C3036),
    error = Color(0xFFFFB066), onError = Color(0xFF3A1A00),
)

val LocalStatus = staticCompositionLocalOf { LightStatus }

/** Sayılar için sabit genişlikli rakamlar (tabular). */
val NumberStyle = TextStyle(fontFeatureSettings = "tnum", fontWeight = FontWeight.SemiBold)

/** Inter (değişken yazı tipi, SIL OFL 1.1 — assets/licenses/Inter-OFL.txt). */
@OptIn(ExperimentalTextApi::class)
val Inter = FontFamily(
    listOf(FontWeight.Normal, FontWeight.Medium, FontWeight.SemiBold, FontWeight.Bold).map { w ->
        Font(R.font.inter, weight = w, variationSettings = FontVariation.Settings(FontVariation.weight(w.weight)))
    },
)

private val AppTypography = Typography().let { base ->
    fun TextStyle.inter() = copy(fontFamily = Inter)
    val t = base.copy(
        displayLarge = base.displayLarge.inter(), displayMedium = base.displayMedium.inter(), displaySmall = base.displaySmall.inter(),
        headlineLarge = base.headlineLarge.inter(), headlineMedium = base.headlineMedium.inter(), headlineSmall = base.headlineSmall.inter(),
        titleLarge = base.titleLarge.inter(), titleMedium = base.titleMedium.inter(), titleSmall = base.titleSmall.inter(),
        bodyLarge = base.bodyLarge.inter(), bodyMedium = base.bodyMedium.inter(), bodySmall = base.bodySmall.inter(),
        labelLarge = base.labelLarge.inter(), labelMedium = base.labelMedium.inter(), labelSmall = base.labelSmall.inter(),
    )
    t.copy(
        headlineSmall = t.headlineSmall.copy(fontWeight = FontWeight.SemiBold),
        titleLarge = t.titleLarge.copy(fontWeight = FontWeight.SemiBold),
        titleMedium = t.titleMedium.copy(fontWeight = FontWeight.SemiBold),
        labelLarge = t.labelLarge.copy(fontWeight = FontWeight.SemiBold),
        bodySmall = t.bodySmall.copy(fontSize = 13.sp, lineHeight = 18.sp),
    )
}

@Composable
fun CommandCenterTheme(theme: String = "system", content: @Composable () -> Unit) {
    val dark = when (theme) { "light" -> false; "dark" -> true; else -> isSystemInDarkTheme() }
    CompositionLocalProvider(LocalStatus provides if (dark) DarkStatus else LightStatus) {
        MaterialTheme(colorScheme = if (dark) DarkColors else LightColors, typography = AppTypography, content = content)
    }
}
