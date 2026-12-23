package com.seroteknoloji.commandcenter.ui.widgets

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.data.WeatherDay
import com.seroteknoloji.commandcenter.data.WeatherState
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.InfoBanner
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.shell.MenuSheetHeader
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import kotlinx.coroutines.launch
import java.time.Duration
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.Locale
import kotlin.math.roundToInt

private val Tr = Locale.forLanguageTag("tr-TR")
private val Clock = DateTimeFormatter.ofPattern("HH:mm", Tr)
private val FullDay = DateTimeFormatter.ofPattern("EEEE", Tr)
private val ShortDay = DateTimeFormatter.ofPattern("EEE", Tr)

/** Rüzgârın estiği yön (derece, 0 = kuzey). */
internal fun windFrom(degrees: Int) =
    listOf("Kuzey", "Kuzeydoğu", "Doğu", "Güneydoğu", "Güney", "Güneybatı", "Batı", "Kuzeybatı")[((degrees % 360 + 360) % 360 / 45.0).roundToInt() % 8]

/** Görüş mesafesi ve yorumu. */
internal fun visibilityText(meters: Double): Pair<String, String> = when {
    meters < 1_000 -> "${(meters / 10).roundToInt() * 10} m" to "Çok zayıf"
    meters < 4_000 -> "${"%.1f".format(Tr, meters / 1000)} km" to "Zayıf"
    meters < 10_000 -> "${"%.1f".format(Tr, meters / 1000)} km" to "Orta"
    else -> "${(meters / 1000).roundToInt()} km" to "İyi"
}

/** UV dizininin Dünya Sağlık Örgütü basamağı. */
internal fun uvLevel(uv: Double) = when (uv.roundToInt()) { in 0..2 -> "Düşük"; in 3..5 -> "Orta"; in 6..7 -> "Yüksek"; in 8..10 -> "Çok yüksek"; else -> "Aşırı" }

internal fun rainText(mm: Double) = if (mm < 0.05) "0 mm" else "${"%.1f".format(Tr, mm)} mm"

private class Tile(val icon: BrandIconDef, val label: String, val value: String, val note: String?)

private fun tiles(v: WeatherView): List<Tile> {
    val n = v.w.now
    val today = v.days.firstOrNull()?.takeIf { it.date == v.today }
    return listOfNotNull(
        Tile(BrandIconData.wind, "Rüzgâr", "${n.wind.roundToInt()} km/sa", listOfNotNull(n.windDirection?.let(::windFrom), n.gust?.let { "hamle\u00A0${it.roundToInt()}" }).joinToString(", ").ifEmpty { null }),
        Tile(BrandIconData.humidity, "Nem", "%${n.humidity}", n.dewPoint?.let { "Çiy noktası ${degrees(it)}" }),
        today?.rain?.let { Tile(BrandIconData.rainChance, "Yağış olasılığı", "%$it", today.rainMm?.let { mm -> "Bugün ${rainText(mm)}" }) },
        n.uv?.let { Tile(BrandIconData.wxClear, "UV", "${it.roundToInt()} · ${uvLevel(it)}", today?.uv?.let { max -> "Bugün en çok ${max.roundToInt()}" }) },
        n.visibility?.let { visibilityText(it) }?.let { (value, note) -> Tile(BrandIconData.wxFog, "Görüş", value, note) },
        n.cloud?.let { Tile(BrandIconData.wxCloudy, "Bulut", "%$it", n.pressure?.let { p -> "Basınç ${p.roundToInt()} hPa" }) },
    )
}

/** Hava widget'ına dokununca alttan açılan ayrıntılar. Açılınca hava yeniden alınır; o sırada son bilinen gösterilir. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
internal fun WeatherSheet(v: WeatherView, state: WeatherState, onRefresh: () -> Unit, onClose: () -> Unit) {
    val sheet = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val scope = rememberCoroutineScope()
    LaunchedEffect(Unit) { onRefresh() }
    ModalBottomSheet(onDismissRequest = onClose, sheetState = sheet, sheetMaxWidth = 720.dp, dragHandle = null) {
        MenuSheetHeader(v.place, "Hava durumu penceresini kapat", onClose = { scope.launch { sheet.hide(); onClose() } }) {
            Text(if (state.loading) "Güncelleniyor…" else "Güncellendi ${v.updated}", Modifier.semantics { liveRegion = LiveRegionMode.Polite },
                style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
        }
        BoxWithConstraints {
            val width = maxWidth - 32.dp
            Column(Modifier.verticalScroll(rememberScrollState()).padding(start = 16.dp, end = 16.dp, bottom = 8.dp), Arrangement.spacedBy(8.dp)) {
                if (state.failed && !state.loading) InfoBanner("warn", "Güncellenemedi", "Saat ${v.updated} havası gösteriliyor. İnternet bağlantısını denetleyin.") {
                    TextButton(onRefresh, Modifier.heightIn(min = 48.dp)) { Text("Yeniden dene") }
                }
                Hero(v)
                tiles(v).chunked(if (width < 450.dp) 2 else 3).let { rows ->
                    rows.forEach { row ->
                        Row(Modifier.fillMaxWidth().height(IntrinsicSize.Min), Arrangement.spacedBy(8.dp)) {
                            row.forEach { TileCard(it, Modifier.weight(1f).fillMaxHeight()) }
                            repeat(rows[0].size - row.size) { Spacer(Modifier.weight(1f)) }
                        }
                    }
                }
                if (v.hours.isNotEmpty()) { SectionHeader("Saatlik"); Hours(v) }
                if (v.days.isNotEmpty()) { SectionHeader("Günlük"); Days(v, width - 32.dp) }
                v.days.firstOrNull()?.let { d ->
                    val rise = d.sunrise; val set = d.sunset
                    if (d.date == v.today && rise != null && set != null && set > rise) { SectionHeader("Gün ışığı"); Sun(rise, set, v.local) }
                }
                val links = LocalUriHandler.current
                TextButton({ runCatching { links.openUri("https://open-meteo.com/") } }, Modifier.heightIn(min = 48.dp)) { Text("Veri: Open-Meteo.com") }
            }
        }
    }
}

@Composable
private fun Hero(v: WeatherView) = Row(
    Modifier.fillMaxWidth().padding(vertical = 8.dp).semantics(mergeDescendants = true) {}, Arrangement.spacedBy(16.dp), Alignment.CenterVertically) {
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    BrandIcon(v.face.first, size = 96.dp)
    Column {
        Text(degrees(v.w.now.temp), style = MaterialTheme.typography.displayMedium.merge(NumberStyle), maxLines = 1)
        Text(v.face.second, style = MaterialTheme.typography.titleMedium)
        Text(listOfNotNull("Hissedilen ${degrees(v.w.now.feels)}", v.range?.replace(' ', '\u00A0')).joinToString("  "), style = MaterialTheme.typography.bodyMedium, color = muted)
        v.localTime?.let { Text("Yerel saat $it", style = MaterialTheme.typography.bodyMedium, color = muted) }
    }
}

@Composable
private fun TileCard(t: Tile, modifier: Modifier) = FlatCard(modifier.semantics(mergeDescendants = true) {}) {
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        BrandIcon(t.icon, size = 28.dp)
        Text(t.label, style = MaterialTheme.typography.bodyMedium, color = muted)
    }
    Text(t.value, Modifier.padding(top = 4.dp), style = MaterialTheme.typography.titleLarge.merge(NumberStyle))
    if (t.note != null) Text(t.note, style = MaterialTheme.typography.bodySmall, color = muted)
}

/** 24 saat; yana kayar. */
@Composable
private fun Hours(v: WeatherView) = FlatCard(Modifier.fillMaxWidth()) {
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    val rain = v.hours.any { (it.rain ?: 0) > 0 }
    Row(Modifier.horizontalScroll(rememberScrollState())) {
        v.hours.forEachIndexed { i, h ->
            val (icon, name) = weatherFace(h.code, h.day)
            val time = if (i == 0) "Şimdi" else Clock.format(h.time)
            val chance = h.rain?.takeIf { it > 0 }
            Column(Modifier.width(56.dp * LocalDensity.current.fontScale).clearAndSetSemantics {
                contentDescription = "$time: $name, ${h.temp.roundToInt()} derece" + (chance?.let { ", yağış olasılığı yüzde $it" } ?: "")
            }, Arrangement.spacedBy(4.dp), Alignment.CenterHorizontally) {
                Text(time, style = MaterialTheme.typography.bodySmall, color = muted, maxLines = 1)
                BrandIcon(icon, size = 32.dp)
                Text(degrees(h.temp), style = MaterialTheme.typography.titleSmall.merge(NumberStyle), maxLines = 1)
                if (rain) Text(chance?.let { "%$it" }.orEmpty(), style = MaterialTheme.typography.bodySmall, color = muted, maxLines = 1)
            }
        }
    }
}

@Composable
private fun Days(v: WeatherView, width: Dp) = FlatCard(Modifier.fillMaxWidth()) {
    val text = LocalDensity.current.fontScale
    val full = width >= 295.dp * text
    val low = v.days.minOf { it.min }
    val high = v.days.maxOf { it.max }
    v.days.forEach { d -> DayRow(d, if (d.date == v.today) "Bugün" else (if (full) FullDay else ShortDay).format(d.date), low, high, width, text) }
}

@Composable
private fun DayRow(d: WeatherDay, name: String, low: Double, high: Double, width: Dp, text: Float) {
    val (icon, sky) = weatherFace(d.code, true)
    val chance = d.rain?.takeIf { it > 0 }
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    val style = MaterialTheme.typography.titleSmall
    val label = if (width >= 295.dp * text) 86.dp * text else 52.dp * text
    Row(Modifier.fillMaxWidth().heightIn(min = 40.dp).clearAndSetSemantics {
        contentDescription = "$name: $sky, en düşük ${d.min.roundToInt()}, en yüksek ${d.max.roundToInt()}" +
            (chance?.let { ", yağış olasılığı yüzde $it" } ?: "")
    }, verticalAlignment = Alignment.CenterVertically) {
        Text(name, Modifier.width(label), style = style, maxLines = 1, overflow = TextOverflow.Ellipsis)
        BrandIcon(icon, size = 28.dp)
        Text(chance?.let { "%$it" }.orEmpty(), Modifier.width(48.dp * text), style = style.merge(NumberStyle), color = muted, textAlign = TextAlign.End, maxLines = 1)
        Text(degrees(d.min), Modifier.width(40.dp * text), style = style.merge(NumberStyle), color = muted, textAlign = TextAlign.End, maxLines = 1)
        // Çubuk ancak okunur bir boy kalırsa çizilir.
        if (width - label - 28.dp - 124.dp * text >= 50.dp) RangeBar(d, low, high, Modifier.weight(1f).padding(horizontal = 10.dp)) else Spacer(Modifier.weight(1f))
        Text(degrees(d.max), Modifier.width(36.dp * text), style = style.merge(NumberStyle), textAlign = TextAlign.End, maxLines = 1)
    }
}

/** Gün doğumundan batımına; dolu kısım geçen gündür. */
@Composable
private fun Sun(rise: LocalDateTime, set: LocalDateTime, now: LocalDateTime) = FlatCard(Modifier.fillMaxWidth().semantics(mergeDescendants = true) {}) {
    val type = MaterialTheme.typography
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    val length = Duration.between(rise, set)
    val passed = (Duration.between(rise, now).toMinutes().toFloat() / length.toMinutes()).coerceIn(0f, 1f)
    Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
        BrandIcon(BrandIconData.wxClear, size = 28.dp)
        Column(Modifier.weight(1f)) {
            Text("Gün doğumu", style = type.bodySmall, color = muted)
            Text(Clock.format(rise), style = type.titleMedium.merge(NumberStyle))
        }
        Column(Modifier.weight(1f), horizontalAlignment = Alignment.End) {
            Text("Gün batımı", style = type.bodySmall, color = muted)
            Text(Clock.format(set), style = type.titleMedium.merge(NumberStyle))
        }
        BrandIcon(BrandIconData.wxClearNight, size = 28.dp)
    }
    val track = MaterialTheme.colorScheme.surfaceContainerHighest
    val sun = LocalStatus.current.brandAccent
    Canvas(Modifier.fillMaxWidth().padding(vertical = 8.dp, horizontal = 6.dp).height(12.dp)) {
        val y = size.height / 2
        drawLine(track, Offset(0f, y), Offset(size.width, y), 4.dp.toPx(), StrokeCap.Round)
        if (passed > 0f) drawLine(sun, Offset(0f, y), Offset(size.width * passed, y), 4.dp.toPx(), StrokeCap.Round)
        if (passed > 0f && passed < 1f) drawCircle(sun, size.height / 2, Offset(size.width * passed, y))
    }
    Text("${length.toHours()} sa ${length.toMinutes() % 60} dk gün ışığı", style = type.bodySmall, color = muted)
}
