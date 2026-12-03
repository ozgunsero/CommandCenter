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
import androidx.compose.ui.graphics.lerp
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

/**
 * Renk teması: her biri açık (gündüz) ve koyu (gece) çeşitli. Açık/koyu seçimi ("Sistem/Açık/Koyu") bundan ayrıdır.
 * Birincil renkler kendi yüzeylerinde en az 4.5:1 kontrast verir. Durum renkleri (iyi/uyarı/kritik) anlamı korumak için
 * temadan bağımsızdır; "etkin" ve grafik çizgisi temanın birincil rengini alır. PC'deki ThemePalettes.cs ile aynı değerler.
 */
@Immutable
data class Palette(
    val id: String, val name: String,
    val lightPrimary: Color, val lightAccent: Color,
    val darkPrimary: Color, val darkAccent: Color,
)

object Palettes {
    val all = listOf(
        Palette("brand", "CommandCenter", Color(0xFF1A66D2), Color(0xFFD9650B), Color(0xFF5B9BFF), Color(0xFFFF9A3D)),
        Palette("ocean", "Okyanus", Color(0xFF0B7285), Color(0xFFB45309), Color(0xFF3BC9DB), Color(0xFFFBBF24)),
        Palette("forest", "Orman", Color(0xFF2B7A3D), Color(0xFF9A5B00), Color(0xFF6FCF7F), Color(0xFFF2B24C)),
        Palette("sunset", "Gün batımı", Color(0xFFB83250), Color(0xFFC05A00), Color(0xFFFF7A93), Color(0xFFFDBA74)),
        Palette("lavender", "Lavanta", Color(0xFF6D3FD0), Color(0xFFC0267A), Color(0xFFB39DFF), Color(0xFFF48FC1)),
        Palette("graphite", "Grafit", Color(0xFF3A4656), Color(0xFF0A6FA8), Color(0xFFC3CCD8), Color(0xFF4FC3F7)),
    )
    fun of(id: String?) = all.firstOrNull { it.id == id } ?: all[0]
}

private val LightBase = Color(0xFFF4F5F7)
private val DarkBase = Color(0xFF0F1114)

private fun lightScheme(p: Palette) = lightColorScheme(
    primary = p.lightPrimary, onPrimary = Color.White,
    primaryContainer = lerp(Color.White, p.lightPrimary, 0.16f), onPrimaryContainer = lerp(p.lightPrimary, Color.Black, 0.45f),
    secondary = p.lightAccent, onSecondary = Color.White,
    // Tonal yüzeyler birincil renge hafifçe çalar; vurgu rengi yalnızca vurgu/seçili eylem için.
    secondaryContainer = lerp(Color(0xFFE6E8EC), p.lightPrimary, 0.10f), onSecondaryContainer = lerp(p.lightPrimary, Color.Black, 0.5f),
    tertiary = Color(0xFF1E8E3E), onTertiary = Color.White,
    background = lerp(LightBase, p.lightPrimary, 0.03f), onBackground = Color(0xFF1B1D21),
    surface = lerp(LightBase, p.lightPrimary, 0.03f), onSurface = Color(0xFF1B1D21),
    surfaceVariant = lerp(Color(0xFFE6E8EC), p.lightPrimary, 0.05f), onSurfaceVariant = Color(0xFF4F555E),
    surfaceContainerLowest = Color.White, surfaceContainerLow = Color.White, surfaceContainer = Color.White,
    surfaceContainerHigh = lerp(Color(0xFFEEF0F3), p.lightPrimary, 0.04f), surfaceContainerHighest = lerp(Color(0xFFE6E8EC), p.lightPrimary, 0.05f),
    outline = Color(0xFFB9BEC6), outlineVariant = Color(0xFFD9DCE1),
    error = Color(0xFFB54708), onError = Color.White,
)

private fun darkScheme(p: Palette) = darkColorScheme(
    primary = p.darkPrimary, onPrimary = lerp(p.darkPrimary, Color.Black, 0.85f),
    primaryContainer = lerp(DarkBase, p.darkPrimary, 0.28f), onPrimaryContainer = lerp(p.darkPrimary, Color.White, 0.7f),
    secondary = p.darkAccent, onSecondary = lerp(p.darkAccent, Color.Black, 0.85f),
    secondaryContainer = lerp(Color(0xFF22262B), p.darkPrimary, 0.14f), onSecondaryContainer = lerp(p.darkPrimary, Color.White, 0.7f),
    tertiary = Color(0xFF4CC26B), onTertiary = Color(0xFF00210B),
    background = lerp(DarkBase, p.darkPrimary, 0.04f), onBackground = Color(0xFFE8EAED),
    surface = lerp(DarkBase, p.darkPrimary, 0.04f), onSurface = Color(0xFFE8EAED),
    surfaceVariant = lerp(Color(0xFF22262B), p.darkPrimary, 0.05f), onSurfaceVariant = Color(0xFFA9AFB7),
    surfaceContainerLowest = Color(0xFF0B0D10), surfaceContainerLow = lerp(Color(0xFF16181C), p.darkPrimary, 0.04f),
    surfaceContainer = lerp(Color(0xFF16181C), p.darkPrimary, 0.04f),
    surfaceContainerHigh = lerp(Color(0xFF1E2126), p.darkPrimary, 0.05f), surfaceContainerHighest = lerp(Color(0xFF262A30), p.darkPrimary, 0.06f),
    outline = Color(0xFF4A5059), outlineVariant = Color(0xFF2C3036),
    error = Color(0xFFFFB066), onError = Color(0xFF3A1A00),
)

private fun status(p: Palette, dark: Boolean): StatusColors {
    val base = if (dark) DarkStatus else LightStatus
    val primary = if (dark) p.darkPrimary else p.lightPrimary
    val accent = if (dark) p.darkAccent else p.lightAccent
    return base.copy(active = primary, brandPrimary = primary, brandAccent = accent, chartLine = primary)
}

/**
 * Makro kartı renkleri: temadan bağımsız sabit tonlar ("Mavi" her temada mavi kalsın). Değerler PC ile aynı rol adları.
 */
object MacroColors {
    val roles = listOf("neutral", "active", "ok", "warn", "critical", "purple")
    fun of(role: String, dark: Boolean): Color? = when (role) {
        "active" -> if (dark) Color(0xFF5B9BFF) else Color(0xFF1A66D2)
        "ok" -> if (dark) Color(0xFF4CC26B) else Color(0xFF1E8E3E)
        "warn" -> if (dark) Color(0xFFFF9A3D) else Color(0xFFD9650B)
        "critical" -> if (dark) Color(0xFFFF6B6B) else Color(0xFFC62828)
        "purple" -> if (dark) Color(0xFFB39DFF) else Color(0xFF6D3FD0)
        else -> null
    }
}

val LocalDark = staticCompositionLocalOf { false }

@Composable
fun CommandCenterTheme(theme: String = "system", palette: String = "brand", content: @Composable () -> Unit) {
    val dark = when (theme) { "light" -> false; "dark" -> true; else -> isSystemInDarkTheme() }
    val p = Palettes.of(palette)
    CompositionLocalProvider(LocalStatus provides status(p, dark), LocalDark provides dark) {
        MaterialTheme(colorScheme = if (dark) darkScheme(p) else lightScheme(p), typography = AppTypography, content = content)
    }
}
