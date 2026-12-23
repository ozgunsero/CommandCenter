package com.seroteknoloji.commandcenter.ui.widgets

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import com.seroteknoloji.commandcenter.data.Weather
import com.seroteknoloji.commandcenter.data.WeatherDay
import com.seroteknoloji.commandcenter.data.WeatherFeed
import com.seroteknoloji.commandcenter.data.WeatherHour
import com.seroteknoloji.commandcenter.data.WeatherPlace
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import java.time.Instant
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.time.temporal.ChronoUnit
import java.util.Locale
import kotlin.math.roundToInt

/** Hava durumu. Veriyi telefon internetten kendisi alır; yer PC'de seçilir. */
val WeatherWidgets: List<WidgetDef> = listOf(
    WidgetDef("weather", "Hava durumu", "Seçilen yerin havası ve tahmini. Telefon internetten alır, PC kapalıyken de çalışır.", BrandIconData.weather,
        WidgetCategory.Clock, CellSize(2, 2), needsConnection = false,
        options = listOf(WidgetOption("place", "Yer", ""), WidgetOption("look", "Görünüm", "now", listOf(
            "now" to "Sade", "details" to "Ayrıntılı", "hourly" to "Saatlik", "daily" to "Günlük",
        )))) { WeatherWidget() },
)

private val Turkish = Locale.forLanguageTag("tr-TR")
private val HourText = DateTimeFormatter.ofPattern("HH:mm", Turkish)
private val DayShort = DateTimeFormatter.ofPattern("EEE", Turkish)
private val DayLong = DateTimeFormatter.ofPattern("EEEE", Turkish)

/** Bu kadar eski veri "son bilinen" sayılır. */
private const val StaleMs = 3 * 3_600_000L
private const val Source = "Open-Meteo"

/** WMO hava kodunun simgesi ve adı. */
internal fun weatherFace(code: Int, day: Boolean): Pair<BrandIconDef, String> = when (code) {
    0 -> (if (day) BrandIconData.wxClear else BrandIconData.wxClearNight) to "Açık"
    1 -> (if (day) BrandIconData.wxClear else BrandIconData.wxClearNight) to "Az bulutlu"
    2 -> (if (day) BrandIconData.wxPartly else BrandIconData.wxPartlyNight) to "Parçalı bulutlu"
    3 -> BrandIconData.wxCloudy to "Bulutlu"
    45, 48 -> BrandIconData.wxFog to "Sis"
    51, 53, 55 -> BrandIconData.wxDrizzle to "Çisenti"
    56, 57 -> BrandIconData.wxSleet to "Donan çisenti"
    61 -> BrandIconData.wxDrizzle to "Hafif yağmur"
    63 -> BrandIconData.wxRain to "Yağmur"
    65 -> BrandIconData.wxRain to "Kuvvetli yağmur"
    66, 67 -> BrandIconData.wxSleet to "Donan yağmur"
    68, 69, 83, 84 -> BrandIconData.wxSleet to "Karla karışık yağmur"
    71 -> BrandIconData.wxSnow to "Hafif kar"
    73, 77 -> BrandIconData.wxSnow to "Kar"
    75 -> BrandIconData.wxSnow to "Yoğun kar"
    80 -> BrandIconData.wxDrizzle to "Hafif sağanak"
    81 -> BrandIconData.wxRain to "Sağanak"
    82 -> BrandIconData.wxRain to "Kuvvetli sağanak"
    85, 86 -> BrandIconData.wxSnow to "Kar sağanağı"
    95 -> BrandIconData.wxStorm to "Gök gürültülü fırtına"
    96, 99 -> BrandIconData.wxStorm to "Dolulu fırtına"
    else -> BrandIconData.wxCloudy to "Bilinmiyor"
}

internal fun degrees(t: Double) = "${t.roundToInt()}°"

/** Widget'ın o an gösterdiği: geçmiş saat ve günler atılmış, yerin kendi saatine göre. */
internal class WeatherView(val place: String, val w: Weather, nowMs: Long, phone: ZoneId = ZoneId.systemDefault()) {
    val local: LocalDateTime = w.localTime(nowMs)
    val today: LocalDate = local.toLocalDate()
    /** Verinin alındığı saat, telefonun saatiyle. */
    val updated: String = HourText.format(Instant.ofEpochMilli(w.at).atZone(phone))
    val stale: String? = if (nowMs - w.at >= StaleMs) "Son bilinen: $updated" else null
    /** Yerin saati, telefonunkinden farklıysa. */
    val localTime: String? = if (phone.rules.getOffset(Instant.ofEpochMilli(nowMs)) != w.offset) HourText.format(local) else null
    /** İlk saat içinde bulunulandır; güncel havayla aynı şeyi söyler. */
    val hours: List<WeatherHour> = local.truncatedTo(ChronoUnit.HOURS).let { h -> w.hours.filter { it.time >= h } }
        .mapIndexed { i, h -> if (i == 0 && stale == null) h.copy(temp = w.now.temp, code = w.now.code, day = w.now.day) else h }
    val days: List<WeatherDay> = w.days.filter { it.date >= today }
    val face = weatherFace(w.now.code, w.now.day)
    val range = days.firstOrNull()?.takeIf { it.date == today }?.let { "↑${degrees(it.max)} ↓${degrees(it.min)}" }

    /** Ekran okuyucunun duyduğu metin. */
    fun spoken(look: String): String = buildList {
        add("$place: ${face.second}, ${w.now.temp.roundToInt()} derece, hissedilen ${w.now.feels.roundToInt()}")
        days.firstOrNull()?.takeIf { it.date == today }?.let { add("en yüksek ${it.max.roundToInt()}, en düşük ${it.min.roundToInt()}") }
        if (look == "details") add("nem yüzde ${w.now.humidity}, rüzgâr saatte ${w.now.wind.roundToInt()} kilometre")
        if (look == "hourly") hours.drop(1).take(6).forEach { add("${HourText.format(it.time)} ${weatherFace(it.code, it.day).second}, ${it.temp.roundToInt()}") }
        if (look == "daily") days.drop(1).forEach { add("${DayLong.format(it.date)} ${weatherFace(it.code, true).second}, ${it.min.roundToInt()} ile ${it.max.roundToInt()} arası") }
        stale?.let { add(it) }
    }.joinToString(". ")
}

@Composable
private fun WidgetScope.WeatherWidget() {
    val value = option("place")
    val place = remember(value) { WeatherPlace.parse(value) }
        ?: return WidgetMessage(def.icon, def.title, "PC'de bu widget'ı seçip şehri yazın.")
    val feed = remember(place) { graph.shared("weather:${place.key}") { WeatherFeed(it.scope, it.context.cacheDir, place) } }
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    LaunchedEffect(feed, lifecycle) { lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) { feed.updates.collect { } } }
    val state by feed.state.collectAsState()
    val now = rememberNow()
    val weather = state.value
        ?: return WidgetMessage(def.icon, place.name, if (state.failed && !state.loading) "Alınamadı. Yeniden denemek için dokunun." else "Yükleniyor…", onClick = feed::refresh)
    val view = remember(weather, now, place) { WeatherView(place.name, weather, System.currentTimeMillis()) }
    val look = option("look")
    var open by rememberSaveable { mutableStateOf(false) }
    if (open) WeatherSheet(view, state, onRefresh = feed::refresh, onClose = { open = false })
    BoxWithConstraints(Modifier.clearAndSetSemantics { contentDescription = view.spoken(look); onClick("Ayrıntıları aç") { open = true; true } }) {
        val pad = 12.dp
        val width = maxWidth - pad * 2
        val height = maxHeight - pad * 2
        val text = LocalDensity.current.fontScale
        WidgetCard(onClick = { open = true }, padding = pad) {
            when (look) {
                "details" -> Details(view, width, height, text)
                "hourly" -> Hourly(view, width, height, text)
                "daily" -> Daily(view, width, height, text)
                else -> Now(view, width, height, text)
            }
        }
    }
}

// ── Görünümler. Yer daraldıkça önce ek bilgiler, sonra başlık düşer; sıcaklık ve simge hep kalır. ──

@Composable
private fun ColumnScope.Now(v: WeatherView, width: Dp, height: Dp, text: Float) {
    val line = 18.dp * text
    val lines = if (height - line * 2 >= 36.dp) 2 else 1
    val room = height - line * lines
    val size = minOf(room, width / 2.6f, 88.dp)
    Column(Modifier.fillMaxSize(), Arrangement.Center) {
        if (lines == 2) Line(v.place, strong = true)
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            BrandIcon(v.face.first, size = size)
            Temperature(v.w.now.temp, minOf(size * 0.8f, (width - size - 8.dp) / 2f))
        }
        Line(v.stale ?: listOfNotNull(v.face.second, v.range.takeIf { width >= 170.dp * text }).joinToString("  "))
    }
}

@Composable
private fun ColumnScope.Details(v: WeatherView, width: Dp, height: Dp, text: Float) {
    val beside = width >= 250.dp * text && height >= 72.dp
    val stacked = !beside && width >= 100.dp * text && height >= 170.dp * text
    if (!beside && !stacked) return Now(v, width, height, text)
    Header(v, width, text)
    val room = height - 26.dp * text
    if (beside) {
        val half = (width - 12.dp) / 2
        Row(Modifier.fillMaxWidth().weight(1f), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) { Current(v, half, room, text) }
            Column(Modifier.weight(1f), Arrangement.spacedBy(4.dp)) { Facts(v, half, room, text) }
        }
    } else Column(Modifier.fillMaxWidth().weight(1f), Arrangement.SpaceEvenly) {
        val facts = 88.dp * text
        Column { Current(v, width, room - facts, text) }
        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) { Facts(v, width, facts, text) }
    }
}

@Composable
private fun Current(v: WeatherView, width: Dp, height: Dp, text: Float) {
    val line = 18.dp * text
    val lines = ((height - 40.dp) / line).toInt().coerceIn(0, 2)
    val size = minOf(height - line * lines, width / 2.4f, 64.dp)
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        BrandIcon(v.face.first, size = size)
        Temperature(v.w.now.temp, minOf(size * 0.75f, (width - size - 8.dp) / 2f))
    }
    if (lines > 0) Line(v.face.second, strong = true)
    if (lines > 1) Line("Hissedilen ${degrees(v.w.now.feels)}")
}

@Composable
private fun Facts(v: WeatherView, width: Dp, height: Dp, text: Float) {
    val named = width >= 145.dp * text     // dar yerde simge ve değer yeter
    Fact(BrandIconData.humidity, "Nem", "%${v.w.now.humidity}", named)
    Fact(BrandIconData.wind, "Rüzgâr", "${v.w.now.wind.roundToInt()} km/sa", named)
    v.days.firstOrNull()?.rain?.takeIf { height >= 80.dp }?.let { Fact(BrandIconData.rainChance, "Yağış", "%$it", named) }
}

@Composable
private fun Fact(icon: BrandIconDef, label: String, value: String, named: Boolean) = Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
    BrandIcon(icon, size = 24.dp)
    if (named) Text(label, Modifier.weight(1f), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
    Text(value, style = MaterialTheme.typography.titleSmall.merge(NumberStyle), maxLines = 1, softWrap = false)
}

@Composable
private fun ColumnScope.Hourly(v: WeatherView, width: Dp, height: Dp, text: Float) {
    val line = 18.dp * text
    val header = height >= 24.dp * text + line * 2 + 28.dp
    if (header) Header(v, width, text, withNow = true)
    val room = height - if (header) 30.dp * text else 0.dp
    val count = (width / (50.dp * text)).toInt().coerceIn(1, 12)
    // Az yerde ardışık saatler yerine iki saatte bir: günün gidişi görünsün.
    val step = if (count >= 9) 1 else 2
    val hours = v.hours.filterIndexed { i, _ -> i % step == 0 }.take(count)
    val rain = room >= line * 3 + 28.dp && hours.any { (it.rain ?: 0) > 0 }
    val icon = (room - line * if (rain) 3 else 2).coerceIn(20.dp, 40.dp)
    Row(Modifier.fillMaxWidth().weight(1f), verticalAlignment = Alignment.CenterVertically) {
        hours.forEachIndexed { i, h ->
            Column(Modifier.weight(1f), horizontalAlignment = Alignment.CenterHorizontally) {
                Line(if (i == 0) "Şimdi" else HourText.format(h.time), center = true)
                BrandIcon(weatherFace(h.code, h.day).first, size = icon)
                Line(degrees(h.temp), strong = true, center = true)
                if (rain) Line(h.rain?.takeIf { it > 0 }?.let { "%$it" }.orEmpty(), center = true)
            }
        }
    }
}

@Composable
private fun ColumnScope.Daily(v: WeatherView, width: Dp, height: Dp, text: Float) {
    val row = maxOf(26.dp, 22.dp * text)
    val header = height >= 30.dp * text + row * 2
    if (header) Header(v, width, text, withNow = true)
    val count = ((height - if (header) 30.dp * text else 0.dp) / row).toInt().coerceAtLeast(1)
    val days = v.days.take(count)
    val low = days.minOfOrNull { it.min } ?: 0.0
    val high = days.maxOfOrNull { it.max } ?: 0.0
    val tiny = width < 150.dp * text       // yalnızca gün, simge ve en yüksek sıcaklık
    Column(Modifier.fillMaxWidth().weight(1f), Arrangement.SpaceEvenly) {
        for (d in days) Row(Modifier.fillMaxWidth().height(row), verticalAlignment = Alignment.CenterVertically) {
            Cell(if (d.date == v.today && !tiny) "Bugün" else DayShort.format(d.date), if (tiny) 35.dp * text else 52.dp * text, TextAlign.Start)
            if (!tiny || width >= 83.dp * text) BrandIcon(weatherFace(d.code, true).first, size = if (tiny) 20.dp else 22.dp)
            if (tiny) { Spacer(Modifier.weight(1f)); return@Row Cell(degrees(d.max), 28.dp * text, TextAlign.End) }
            if (width >= 260.dp * text) Cell(d.rain?.takeIf { it > 0 }?.let { "%$it" }.orEmpty(), 46.dp * text, TextAlign.End, MaterialTheme.colorScheme.onSurfaceVariant)
            Cell(degrees(d.min), 40.dp * text, TextAlign.End, MaterialTheme.colorScheme.onSurfaceVariant)
            if (width < 210.dp * text) Spacer(Modifier.weight(1f))
            else RangeBar(d, low, high, Modifier.weight(1f).padding(horizontal = 10.dp))
            Cell(degrees(d.max), 32.dp * text, TextAlign.End)
        }
    }
}

/** Günün en düşük ve en yüksek sıcaklığı, gösterilen günlerin [low]–[high] aralığında. */
@Composable
internal fun RangeBar(d: WeatherDay, low: Double, high: Double, modifier: Modifier = Modifier) {
    val brand = LocalStatus.current.brandPrimary
    val track = MaterialTheme.colorScheme.surfaceContainerHighest
    Canvas(modifier.height(4.dp)) {
        fun x(t: Double) = if (high > low) ((t - low) / (high - low) * size.width).toFloat() else 0f
        val y = size.height / 2
        drawLine(track, Offset(0f, y), Offset(size.width, y), size.height, StrokeCap.Round)
        drawLine(brand, Offset(x(d.min), y), Offset(x(d.max), y), size.height, StrokeCap.Round)
    }
}

/** Yer adı; sağda kaynak ya da verinin yaşı. [withNow]: şimdiki hava da bu satırdadır. */
@Composable
private fun Header(v: WeatherView, width: Dp, text: Float, withNow: Boolean = false) {
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    Row(Modifier.fillMaxWidth().padding(bottom = 2.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
        if (withNow) BrandIcon(v.face.first, size = 26.dp)
        Text(if (withNow) "${v.place} ${degrees(v.w.now.temp)}" else v.place, Modifier.weight(1f), style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
        v.range?.takeIf { width >= 230.dp * text && v.stale == null }?.let { Text(it, style = MaterialTheme.typography.bodySmall.merge(NumberStyle).copy(fontWeight = null), color = muted, maxLines = 1) }
        if (v.stale != null || width >= 270.dp * text) Text(v.stale ?: Source, style = MaterialTheme.typography.labelSmall, color = muted, maxLines = 1)
    }
}

@Composable
private fun Cell(text: String, width: Dp, align: TextAlign, color: Color = Color.Unspecified) =
    Text(text, Modifier.width(width), style = MaterialTheme.typography.titleSmall.merge(NumberStyle).copy(fontWeight = FontWeight.Medium), color = color, textAlign = align, maxLines = 1, softWrap = false)

@Composable
private fun Line(text: String, strong: Boolean = false, center: Boolean = false) = Text(
    text, maxLines = 1, softWrap = !center, overflow = if (center) TextOverflow.Visible else TextOverflow.Ellipsis,
    style = if (strong) MaterialTheme.typography.titleSmall else MaterialTheme.typography.bodySmall,
    color = if (strong) MaterialTheme.colorScheme.onSurface else MaterialTheme.colorScheme.onSurfaceVariant,
)

/** Boyu hücreden gelir; yazı ölçeği büyüyünce de hücreden taşmaz. */
@Composable
private fun Temperature(value: Double, size: Dp) = Text(
    degrees(value), maxLines = 1, softWrap = false,
    style = MaterialTheme.typography.displaySmall.merge(NumberStyle).copy(fontSize = with(LocalDensity.current) { size.toSp() }, lineHeight = 1.1.em),
)
