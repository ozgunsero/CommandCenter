package com.seroteknoloji.commandcenter.ui.widgets

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.BoxWithConstraintsScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDownward
import androidx.compose.material.icons.filled.ArrowUpward
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.SheetValue
import androidx.compose.material3.Text
import androidx.compose.material3.rememberBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import com.seroteknoloji.commandcenter.protocol.AlertRaised
import com.seroteknoloji.commandcenter.protocol.AlertRule
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.protocol.SystemInfo
import com.seroteknoloji.commandcenter.protocol.TelemetryFrame
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.Gauge
import com.seroteknoloji.commandcenter.ui.components.InfoBanner
import com.seroteknoloji.commandcenter.ui.components.Sparkline
import com.seroteknoloji.commandcenter.ui.components.StatusPill
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.screens.AlertRulesSection
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import kotlinx.coroutines.delay
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.Locale
import kotlin.math.roundToInt

private val Sources = listOf("cpu" to "CPU", "gpu" to "GPU", "ram" to "RAM", "disk" to "Disk")
private val ChartMetrics = listOf("cpu.load", "cpu.temp", "gpu.load", "gpu.temp", "ram.used_pct", "disk.temp")

/** Donanım: gösterge, ağ, grafik, uyarılar, sistem bilgisi, saat. */
val TelemetryWidgets: List<WidgetDef> = listOf(
    WidgetDef("gauge", "Gösterge", "İbreli kullanım ya da sıcaklık göstergesi. Dokununca ikisi arasında geçer.",
        BrandIconData.dashboard, WidgetCategory.Telemetry, CellSize(2, 2), scope = Scopes.TELEMETRY_READ, needsConnection = false,
        options = listOf(
            WidgetOption("source", "Kaynak", "cpu", Sources),
            WidgetOption("mode", "Açılışta gösterilen", "load", listOf("load" to "Kullanım", "temp" to "Sıcaklık")),
        )) { GaugeWidget() },
    WidgetDef("network", "Ağ", "İndirme ve yükleme hızı.",
        BrandIconData.network, WidgetCategory.Telemetry, CellSize(3, 2), scope = Scopes.TELEMETRY_READ, needsConnection = false) { NetworkWidget() },
    WidgetDef("chart", "Grafik", "Tek ölçümün son 60 örneği ve varsa eşik çizgisi.",
        BrandIconData.activity, WidgetCategory.Telemetry, CellSize(3, 2), scope = Scopes.TELEMETRY_READ, needsConnection = false,
        options = listOf(WidgetOption("metric", "Ölçüm", "cpu.load", ChartMetrics.map { it to Fmt.metricName(it) }))) { ChartWidget() },
    WidgetDef("alerts", "Uyarılar", "Etkin eşik uyarıları. İzin varsa dokununca kurallar düzenlenir.",
        BrandIconData.alert, WidgetCategory.Telemetry, CellSize(3, 2), scope = Scopes.TELEMETRY_READ, needsConnection = false) { AlertsWidget() },
    WidgetDef("system", "Sistem", "İşlemci, ekran kartı, RAM, açık kalma süresi ve Windows sürümü.",
        BrandIconData.devices, WidgetCategory.Telemetry, CellSize(3, 2), scope = Scopes.TELEMETRY_READ, needsConnection = false) { SystemWidget() },
    WidgetDef("clock", "Saat", "Telefonun saati ve tarihi.",
        BrandIconData.history, WidgetCategory.Other, CellSize(2, 2), needsConnection = false) { ClockWidget() },
)

// ── Ortak ─────────────────────────────────────────────────────────────
private const val StaleText = "Son bilinen"
private const val StaleAlpha = 0.6f   // birincil metin iki temada da 4.5:1 kalır; ikincil metin soluklaştırılmaz

private fun BoxWithConstraintsScope.cardPadding() = if (maxWidth < 180.dp || maxHeight < 110.dp) 8.dp else 12.dp

/** Kart ekran okuyucuda tek öğedir: içindeki parçalar yerine [text] okunur. */
private fun Modifier.spoken(text: String, actionLabel: String? = null, action: (() -> Unit)? = null) = clearAndSetSemantics {
    contentDescription = text
    if (action != null) { role = Role.Button; onClick(actionLabel) { action(); true } }
}

@Composable
private fun WidgetScope.NoData(title: String, hasFrame: Boolean) = WidgetMessage(def.icon, title, when {
    hasFrame -> "PC bu ölçümü vermiyor."
    connected != null -> "Sensörler okunuyor…"
    else -> "PC'ye bağlanınca görünür."
})

/** Dakika başında yenilenen telefon saati; uygulama görünmüyorken durur. */
@Composable
private fun rememberMinute(): LocalDateTime {
    var now by remember { mutableStateOf(LocalDateTime.now()) }
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    LaunchedEffect(lifecycle) {
        lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            while (true) { now = LocalDateTime.now(); delay(60_000 - System.currentTimeMillis() % 60_000) }
        }
    }
    return now
}

internal fun metricValue(f: TelemetryFrame, metric: String): Double? = when (metric) {
    "cpu.load" -> f.cpu?.load
    "cpu.temp" -> f.cpu?.temp
    "gpu.load" -> f.gpu?.firstOrNull()?.load
    "gpu.temp" -> f.gpu?.firstOrNull()?.temp
    "ram.used_pct" -> f.ram?.usedPct
    "disk.used_pct" -> f.disk?.firstOrNull()?.usedPct
    "disk.temp" -> f.disk?.firstOrNull()?.temp
    else -> null
}

/** Etkin "üstünde" kurallar içinde en düşük eşik (uyarının başladığı nokta). */
internal fun thresholdFor(rules: List<AlertRule>, metric: String): Double? =
    rules.filter { it.enabled && it.op.startsWith(">") && (it.metric == metric || it.metric.startsWith(metric.substringBefore('.') + "[") && it.metric.endsWith("." + metric.substringAfter('.'))) }
        .minOfOrNull { it.value }

private fun isOver(metric: String, value: Double?, threshold: Double?, alerted: Set<String>) =
    metric in alerted || value != null && threshold != null && value >= threshold

// ── Gösterge ──────────────────────────────────────────────────────────
internal data class GaugeReading(
    val icon: BrandIconDef, val title: String, val value: Double?, val threshold: Double?,
    val valueText: String, val unit: String, val secondary: String, val role: String, val status: String, val a11y: String,
)

/** [source] karede yoksa (örn. ekran kartı olmayan PC) null. RAM'in sıcaklığı yoktur, [temp] onda etkisizdir. */
internal fun gaugeFor(f: TelemetryFrame, rules: List<AlertRule>, alerted: Set<String>, source: String, temp: Boolean): GaugeReading? {
    fun item(icon: BrandIconDef, title: String, metric: String, secondary: String, kind: String): GaugeReading {
        val value = metricValue(f, metric)
        val isTemp = metric.endsWith(".temp")
        val threshold = thresholdFor(rules, metric)
        val (role, status) = when {
            isOver(metric, value, threshold, alerted) -> "warn" to "Eşik aşıldı"
            value == null -> "neutral" to "Veri yok"
            else -> "ok" to "Normal"
        }
        val spoken = if (value == null) "veri yok" else if (isTemp) "${value.roundToInt()} derece" else "yüzde ${value.roundToInt()}"
        val limit = threshold?.let { if (isTemp) ", sınır ${it.roundToInt()} derece" else ", sınır yüzde ${it.roundToInt()}" } ?: ""
        return GaugeReading(icon, title, value, threshold, Fmt.pct(value), if (isTemp) "°C" else "%", secondary, role, status,
            "$title $kind $spoken$limit, $status. $secondary")
    }

    return when (source) {
        "cpu" -> f.cpu?.let { c ->
            val clock = c.clockMhz?.let { " · ${String.format(Locale.forLanguageTag("tr-TR"), "%.2f", it / 1000)} GHz" } ?: ""
            if (temp) item(BrandIconData.temperature, "CPU", "cpu.temp", "Yük %${Fmt.pct(c.load)}$clock", "sıcaklığı")
            else item(BrandIconData.cpu, "CPU", "cpu.load", (c.temp?.let { Fmt.temp(it) }.orEmpty() + clock).removePrefix(" · ").ifBlank { "—" }, "kullanımı")
        }
        "gpu" -> f.gpu?.firstOrNull()?.let { g ->
            if (temp) item(BrandIconData.temperature, "GPU", "gpu.temp", listOfNotNull("Yük %${Fmt.pct(g.load)}", g.fanPct?.let { "Fan %${it.roundToInt()}" }).joinToString(" · "), "sıcaklığı")
            else item(BrandIconData.gpu, "GPU", "gpu.load",
                listOfNotNull(g.temp?.let { Fmt.temp(it) }, g.vramUsedMb?.let { "VRAM ${Fmt.mb(it)}" }).joinToString(" · ").ifBlank { g.name ?: "" }, "kullanımı")
        }
        "disk" -> f.disk?.firstOrNull()?.let { d ->
            if (temp) item(BrandIconData.temperature, "Disk ${d.id}", "disk.temp", "Doluluk %${Fmt.pct(d.usedPct)}", "sıcaklığı")
            else item(BrandIconData.disk, "Disk ${d.id}", "disk.used_pct", listOfNotNull("dolu", d.temp?.let { Fmt.temp(it) }).joinToString(" · "), "doluluğu")
        }
        "ram" -> f.ram?.let { r -> item(BrandIconData.ram, "RAM", "ram.used_pct", "${Fmt.mb(r.usedMb)} / ${Fmt.mb(r.totalMb)}", "kullanımı") }
        else -> null
    }
}

@Composable
private fun WidgetScope.GaugeWidget() {
    val frame by graph.connections.telemetry.collectAsState()
    val rules by graph.connections.alertRules.collectAsState()
    val alerts by graph.connections.alerts.collectAsState()
    var flipped by rememberSaveable { mutableStateOf(false) }
    val source = option("source")
    val temp = (option("mode") == "temp") != flipped
    val g = frame?.let { gaugeFor(it, rules, alerts.mapTo(mutableSetOf()) { a -> a.metric }, source, temp) }
    if (g == null) { NoData(Sources.toMap()[source] ?: def.title, frame != null); return }

    val stale = connected == null
    val status = if (stale) StaleText else g.status
    val toggle = if (source == "ram") null else ({ flipped = !flipped })
    BoxWithConstraints {
        val pad = cardPadding()
        val tall = maxHeight >= 130.dp
        val room = (maxWidth - pad * 2) / LocalDensity.current.fontScale   // büyük yazıda metne kalan yer küçülür
        val showStatus = room >= 105.dp
        // 2×2'de yalnız ad, gösterge ve değer. Uzun durum metni (Eşik aşıldı, Son bilinen) dar hücrede ikonun yerini alır.
        val showIcon = room >= 165.dp || room >= 130.dp && status.length < 8
        WidgetCard(Modifier.spoken(if (stale) "$StaleText: ${g.a11y}" else g.a11y, if (temp) "Kullanımı göster" else "Sıcaklığı göster", toggle),
            onClick = toggle, padding = pad) {
            Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(6.dp), Alignment.CenterVertically) {
                if (showIcon) BrandIcon(g.icon, size = 18.dp)
                Text(if (stale && !showStatus) "${g.title} · son" else g.title, style = MaterialTheme.typography.titleSmall,
                    maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
                if (showStatus) StatusPill(if (stale) "neutral" else g.role, status)
            }
            Gauge(g.value, 100.0, g.threshold, Modifier.weight(1f).fillMaxWidth().padding(top = if (tall) 4.dp else 0.dp).alpha(if (stale) StaleAlpha else 1f), g.valueText, g.unit)
            if (tall)
                Text(g.secondary, style = MaterialTheme.typography.bodySmall.merge(NumberStyle).copy(fontWeight = null),
                    color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.align(Alignment.CenterHorizontally))
        }
    }
}

// ── Ağ ────────────────────────────────────────────────────────────────
private fun rateText(bps: Double) = Fmt.rate(bps).let { (value, unit) -> "$value $unit" }

@Composable
private fun WidgetScope.NetworkWidget() {
    val frame by graph.connections.telemetry.collectAsState()
    val history by graph.connections.history.collectAsState()
    val n = frame?.net?.takeIf { it.isNotEmpty() }
    if (n == null) { NoData(def.title, frame != null); return }

    val stale = connected == null
    val down = rateText(n.sumOf { it.rxBps ?: 0.0 }); val up = rateText(n.sumOf { it.txBps ?: 0.0 })
    val line = history.map { f -> f.net?.sumOf { it.rxBps ?: 0.0 } }
    val fade = Modifier.alpha(if (stale) StaleAlpha else 1f)
    BoxWithConstraints(Modifier.spoken("Ağ: indirme $down, yükleme $up" + if (stale) ", $StaleText" else "")) {
        val pad = cardPadding()
        val scale = LocalDensity.current.fontScale
        val side = maxWidth >= 260.dp && maxHeight < 150.dp   // kısa ve geniş: çizgi değerlerin yanında
        val big = (maxHeight - pad * 2) / scale >= if (side) 68.dp else 100.dp
        val titled = !side || (maxHeight - pad * 2) / scale >= 60.dp   // büyük yazıda başlık değil hızlar kalsın
        val values: @Composable () -> Unit = {
            if (titled || stale) Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
                BrandIcon(def.icon, size = 18.dp)
                Text(def.title, style = MaterialTheme.typography.titleSmall, maxLines = 1, modifier = Modifier.weight(1f))
                if (stale) StatusPill("neutral", StaleText)
            }
            Rate(Icons.Filled.ArrowDownward, down, big, fade)
            Rate(Icons.Filled.ArrowUpward, up, big, fade)
        }
        WidgetCard(padding = pad) {
            if (side) Row(Modifier.fillMaxSize(), Arrangement.spacedBy(12.dp)) {
                Column(Modifier.width(140.dp * scale)) { values() }   // sabit en: değer değiştikçe çizgi oynamasın
                Column(Modifier.weight(1f)) {
                    line.filterNotNull().maxOrNull()?.let {
                        Text("En yüksek ↓ ${rateText(it)}", style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant,
                            maxLines = 1, overflow = TextOverflow.Ellipsis)
                    }
                    Sparkline(line, fade.weight(1f).fillMaxWidth().padding(top = 4.dp), max = 1.0)
                }
            } else {
                values()
                Sparkline(line, fade.weight(1f).fillMaxWidth().padding(top = 4.dp), max = 1.0)
            }
        }
    }
}

@Composable
private fun Rate(arrow: ImageVector, text: String, big: Boolean, modifier: Modifier) =
    Row(modifier, Arrangement.spacedBy(6.dp), Alignment.CenterVertically) {
        Icon(arrow, null, Modifier.size(16.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant)
        Text(text, style = (if (big) MaterialTheme.typography.titleMedium else MaterialTheme.typography.bodySmall).merge(NumberStyle),
            maxLines = 1, overflow = TextOverflow.Ellipsis)
    }

// ── Grafik ────────────────────────────────────────────────────────────
@Composable
private fun WidgetScope.ChartWidget() {
    val history by graph.connections.history.collectAsState()
    val rules by graph.connections.alertRules.collectAsState()
    val alerts by graph.connections.alerts.collectAsState()
    val metric = option("metric")
    val title = Fmt.metricName(metric)
    val values = history.map { metricValue(it, metric) }
    if (values.all { it == null }) { NoData(title, values.isNotEmpty()); return }

    val stale = connected == null
    val value = values.last()
    val valueText = value?.let { Fmt.metric(metric, it) } ?: "—"
    val threshold = thresholdFor(rules, metric)
    val over = isOver(metric, value, threshold, alerts.mapTo(mutableSetOf()) { it.metric })
    val note = listOfNotNull(StaleText.takeIf { stale }, "Eşik aşıldı".takeIf { over && !stale }, threshold?.let { "Sınır ${Fmt.metric(metric, it)}" }).joinToString(" · ")
    BoxWithConstraints(Modifier.spoken(listOf("$title $valueText", note).filter { it.isNotEmpty() }.joinToString(", "))) {
        val icon = when {
            maxWidth < 190.dp -> null
            metric.endsWith(".temp") -> BrandIconData.temperature
            metric.startsWith("cpu") -> BrandIconData.cpu
            metric.startsWith("gpu") -> BrandIconData.gpu
            else -> BrandIconData.ram
        }
        WidgetCard(title = title, icon = icon, padding = cardPadding(), trailing = {
            Text(valueText, style = (if (icon == null) MaterialTheme.typography.titleSmall else MaterialTheme.typography.titleMedium).merge(NumberStyle), maxLines = 1,
                modifier = Modifier.padding(start = 6.dp).alpha(if (stale) StaleAlpha else 1f))
        }) {
            Sparkline(values, Modifier.weight(1f).fillMaxWidth().padding(vertical = 4.dp).alpha(if (stale) StaleAlpha else 1f), threshold = threshold)
            if (note.isNotEmpty())
                Text(note, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

// ── Uyarılar ──────────────────────────────────────────────────────────
/** Önce kritikler, aynı önemde en yeni başlayan. */
internal fun byImportance(alerts: List<AlertRaised>): List<AlertRaised> =
    alerts.sortedWith(compareByDescending<AlertRaised> { it.severity == "critical" }.thenByDescending { it.since })

private fun alertDetail(a: AlertRaised) =
    (if (a.severity == "critical") "Kritik · " else "") + "Sınır ${Fmt.metric(a.metric, a.threshold)} · ${Fmt.ago(a.since)} başladı"

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun WidgetScope.AlertsWidget() {
    val active by graph.connections.alerts.collectAsState()
    val rules by graph.connections.alertRules.collectAsState()
    val frame = graph.connections.telemetry.collectAsState()
    val hasFrame by remember { derivedStateOf { frame.value != null } }   // her karede yeniden çizilmesin
    // null kapalı, true kurallarla, false yalnız uyarılar. Açılırken belirlenir: bağlantı kopunca düzenleme yarıda kapanmaz.
    var sheet by rememberSaveable { mutableStateOf<Boolean?>(null) }
    val stale = connected == null
    if (stale && !hasFrame && active.isEmpty() && sheet == null) { NoData(def.title, false); return }

    val now = rememberMinute()
    val items = remember(active, now) { byImportance(active).map { it to alertDetail(it) } }   // "3 dk önce" dakikada bir yenilenir
    val enabled = rules.count { it.enabled }
    val none = if (enabled == 0) "Etkin kural yok" else "$enabled etkin kural"
    BoxWithConstraints {
        val pad = cardPadding()
        val scale = LocalDensity.current.fontScale
        val room = maxHeight - pad * 2 - 24.dp * maxOf(scale, 1f)
        val rowHeight = 4.dp + 38.dp * scale
        val fit = (room / rowHeight).toInt().coerceAtLeast(1)
        val hidden = (items.size - fit).coerceAtLeast(0)
        val canEdit = connected?.scopes?.contains(Scopes.CONFIG_ALERTS) == true
        val open = if (canEdit || hidden > 0) ({ sheet = canEdit }) else null
        val spoken = (if (items.isEmpty()) "Uyarı yok, $none" else items.joinToString("; ", "Uyarılar: ") { (a, detail) -> "${Fmt.metricName(a.metric)} ${Fmt.metric(a.metric, a.value)}, $detail" }) +
            if (stale) ". $StaleText" else ""
        WidgetCard(Modifier.spoken(spoken, if (canEdit) "Eşik kurallarını düzenle" else "Tüm uyarıları göster", open),
            title = def.title, icon = def.icon.takeIf { maxWidth >= 190.dp }, onClick = open, padding = pad, trailing = {
                if (stale) StatusPill("neutral", StaleText, Modifier.padding(start = 8.dp))
                if (hidden > 0) Text("+$hidden", style = MaterialTheme.typography.labelLarge.merge(NumberStyle), modifier = Modifier.padding(start = 8.dp))
                if (canEdit) Icon(Icons.Filled.Edit, null, Modifier.padding(start = 8.dp).size(18.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant)
            }) {
            if (items.isEmpty()) {
                StatusPill("ok", "Uyarı yok")
                if (room >= 36.dp * scale) Text(none, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
            } else items.take(fit).forEach { (a, detail) -> AlertRow(a, detail.takeIf { room >= rowHeight }, Modifier.alpha(if (stale) StaleAlpha else 1f)) }
        }
        sheet?.let { withRules ->
            ModalBottomSheet(onDismissRequest = { sheet = null }, sheetState = rememberBottomSheetState(SheetValue.Hidden, setOf(SheetValue.Hidden, SheetValue.Expanded))) {
                Column(Modifier.verticalScroll(rememberScrollState()).padding(start = 16.dp, end = 16.dp, bottom = 16.dp), Arrangement.spacedBy(8.dp)) {
                    items.forEach { (a, detail) ->
                        InfoBanner(if (a.severity == "critical") "critical" else "warn", "${Fmt.metricName(a.metric)}: ${Fmt.metric(a.metric, a.value)}", detail)
                    }
                    if (withRules) AlertRulesSection(graph)
                }
            }
        }
    }
}

/** [detail] sığmıyorsa null: ölçüm ve değer her zaman kalır. */
@Composable
private fun AlertRow(a: AlertRaised, detail: String?, modifier: Modifier) {
    val type = MaterialTheme.typography
    Row(modifier.fillMaxWidth().padding(top = 4.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
        Box(Modifier.width(3.dp).height(if (detail != null) 32.dp else 16.dp).background(LocalStatus.current.forRole(if (a.severity == "critical") "critical" else "warn")))
        Column(Modifier.weight(1f)) {
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                Text(Fmt.metricName(a.metric), style = type.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
                Text(Fmt.metric(a.metric, a.value), style = type.titleSmall.merge(NumberStyle), maxLines = 1)
            }
            if (detail != null) Text(detail, style = type.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

// ── Sistem ────────────────────────────────────────────────────────────
/** "Microsoft Windows NT 10.0.26300.0" → "Windows 11" ve "26300". Windows 11'in de ana sürümü 10.0'dır; derlemesi 22000'den başlar. */
internal fun windowsVersion(os: String): Pair<String, String?> {
    val build = Regex("""10\.0\.(\d+)""").find(os)?.groupValues?.get(1) ?: return os to null
    return (if (build.toInt() >= 22000) "Windows 11" else "Windows 10") to build
}

/** Donanım adındaki model dışı kalabalığı atar; dar satırda model görünür kalsın. */
internal fun modelName(name: String) = name
    .replace(Regex("""\((R|TM)\)|NVIDIA GeForce |\d+th Gen |\d+-Core|Processor|\bCPU\b|@.*""", RegexOption.IGNORE_CASE), "")
    .replace(Regex("""\s+"""), " ").trim().ifEmpty { name }

internal fun uptimeText(seconds: Long) = when {
    seconds < 3600 -> "${seconds / 60} dk"
    seconds < 48 * 3600 -> "${seconds / 3600} sa"
    else -> "${seconds / 86400} gün"
}

@Composable
private fun WidgetScope.SystemWidget() {
    val known by graph.connections.systemInfo.collectAsState()
    // Bağlanırken alınan bilgi açık kalma süresini dondurur; ekrandayken dakikada bir yenilenir.
    val fresh = remember(graph) {
        graph.shared("system.info") { PcFeed(it, 60_000) { c -> c.conn.request<Empty, SystemInfo>(Ops.SYSTEM_INFO, Empty) } }
    }.observe().value
    // known PC değişince hemen silinir, fresh ise yeni PC'ye bağlanınca: önceki PC'nin bilgisi görünmesin.
    val info = known?.let { fresh ?: it }
    if (info == null) { NoData(def.title, false); return }

    val stale = connected == null
    val (windows, build) = windowsVersion(info.osVersion)
    val hardware = listOfNotNull(info.cpuName?.let { "CPU" to modelName(it) }, info.gpus.firstOrNull()?.let { "GPU" to modelName(it) })
    val rest = listOfNotNull(info.ramTotalMb?.let { "RAM" to Fmt.mb(it) }, "Açık kalma" to uptimeText(info.uptimeS))
    val fade = Modifier.alpha(if (stale) StaleAlpha else 1f)
    BoxWithConstraints(Modifier.semantics(mergeDescendants = true) {}) {
        val wide = maxWidth >= 260.dp
        val columns = wide && maxHeight < 130.dp
        WidgetCard(title = if (wide && build != null) "$windows ($build)" else windows, icon = def.icon.takeIf { wide }, padding = cardPadding(),
            trailing = { if (stale) StatusPill("neutral", StaleText, Modifier.padding(start = 8.dp)) }) {
            if (columns) Row(Modifier.padding(top = 4.dp), Arrangement.spacedBy(12.dp)) {
                Column(Modifier.weight(1.5f)) { hardware.forEach { Fact(it, fade) } }
                Column(Modifier.weight(1f)) { rest.forEach { Fact(it, fade) } }
            } else Column(Modifier.fillMaxHeight().verticalScroll(rememberScrollState()).padding(top = 4.dp)) { (hardware + rest).forEach { Fact(it, fade) } }
        }
    }
}

@Composable
private fun Fact(fact: Pair<String, String>, modifier: Modifier) = Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
    val style = MaterialTheme.typography.bodySmall
    Text(fact.first, style = style, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
    Text(fact.second, style = style, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = modifier.weight(1f))
}

// ── Saat ──────────────────────────────────────────────────────────────
private val Turkish = Locale.forLanguageTag("tr-TR")
private val ClockTime = DateTimeFormatter.ofPattern("HH:mm", Turkish)
private val ClockDate = DateTimeFormatter.ofPattern("d MMMM EEEE", Turkish)
private val ClockDateShort = DateTimeFormatter.ofPattern("d MMM EEE", Turkish)

@Composable
private fun ClockWidget() {
    val now = rememberMinute()
    BoxWithConstraints(Modifier.semantics(mergeDescendants = true) {}) {
        val pad = 8.dp
        val density = LocalDensity.current
        val width = maxWidth - pad * 2
        // Saat hücreye göre büyür: "23:59" yaklaşık üç harf boyu genişliktedir, altına bir satır tarih kalır.
        val size = minOf(width / 3, (maxHeight - pad * 2 - 20.dp * density.fontScale) / 1.2f, 96.dp)
        WidgetCard(padding = pad) {
            Column(Modifier.fillMaxSize(), Arrangement.Center, Alignment.CenterHorizontally) {
                Text(ClockTime.format(now), maxLines = 1,
                    style = MaterialTheme.typography.displaySmall.merge(NumberStyle).copy(fontSize = with(density) { size.toSp() }, lineHeight = 1.2.em))
                Text((if (width >= 150.dp * density.fontScale) ClockDate else ClockDateShort).format(now), style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}
