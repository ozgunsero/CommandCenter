package com.seroteknoloji.commandcenter.ui.widgets

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.SwapVert
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.ProcessEndReq
import com.seroteknoloji.commandcenter.protocol.ProcessEnded
import com.seroteknoloji.commandcenter.protocol.ProcessItem
import com.seroteknoloji.commandcenter.protocol.ProcessList
import com.seroteknoloji.commandcenter.protocol.ProcessListReq
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.Sparkline
import com.seroteknoloji.commandcenter.ui.components.StatusPill
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import java.util.Locale

internal val TileMetrics = listOf(
    "cpu.load", "cpu.temp", "cpu.clock_mhz", "cpu.power_w", "gpu.load", "gpu.temp", "gpu.vram_used_pct", "gpu.power_w", "gpu.fan_pct",
    "ram.used_pct", "disk.used_pct", "disk.temp", "disk.read_bps", "disk.write_bps", "net.rx_bps", "net.tx_bps",
)
private val SortChoices = listOf("cpu" to "İşlemci", "mem" to "Bellek")

/** Tek ölçüm kutucuğu ve çalışan işlemler. */
val ProcessWidgets: List<WidgetDef> = listOf(
    WidgetDef("metric", "Metrik kutucuğu", "Tek ölçümü büyük rakamla gösterir.", BrandIconData.activity, WidgetCategory.Telemetry,
        CellSize(2, 2), scope = Scopes.TELEMETRY_READ, needsConnection = false,
        options = listOf(WidgetOption("metric", "Ölçüm", "cpu.load", TileMetrics.map { it to Fmt.metricName(it) }))) { MetricWidget() },
    WidgetDef("topprocs", "En çok kaynak kullananlar", "İşlemciyi ya da belleği en çok kullanan işlemler.", BrandIconData.cpu, WidgetCategory.Telemetry,
        CellSize(3, 2), scope = Scopes.TELEMETRY_READ, cap = "processes", options = listOf(WidgetOption("sort", "Neye göre", "cpu", SortChoices))) { TopProcessesWidget() },
    WidgetDef("processes", "İşlemler", "Çalışan bütün işlemler. İzin varsa telefondan sonlandırılır.", BrandIconData.ram, WidgetCategory.Telemetry,
        CellSize(4, 3), scope = Scopes.TELEMETRY_READ, cap = "processes", options = listOf(WidgetOption("sort", "Açılışta sıralama", "cpu", SortChoices))) { ProcessesWidget() },
)

// ── Metrik kutucuğu ───────────────────────────────────────────────────
private fun iconFor(metric: String) = when {
    metric.endsWith(".temp") -> BrandIconData.temperature
    metric.startsWith("cpu") -> BrandIconData.cpu
    metric.startsWith("gpu") -> BrandIconData.gpu
    metric.startsWith("ram") -> BrandIconData.ram
    metric.startsWith("disk") -> BrandIconData.disk
    else -> BrandIconData.network
}

@Composable
private fun WidgetScope.MetricWidget() {
    val frame by graph.connections.telemetry.collectAsState()
    val history by graph.connections.history.collectAsState()
    val rules by graph.connections.alertRules.collectAsState()
    val alerts by graph.connections.alerts.collectAsState()
    val metric = option("metric")
    val name = Fmt.metricName(metric)
    val value = frame?.let { metricValue(it, metric) }
    if (value == null) { NoData(name, frame != null); return }

    val stale = connected == null
    val over = isOver(metric, value, thresholdFor(rules, metric), alerts.mapTo(mutableSetOf()) { it.metric })
    val (number, unit) = Fmt.metricParts(metric, value)
    val status = if (stale) StaleText else if (over) "Eşik aşıldı" else null
    BoxWithConstraints(Modifier.spoken(listOfNotNull("$name $number $unit", status).joinToString(", "))) {
        val pad = cardPadding()
        val scale = LocalDensity.current.fontScale
        val space = (maxHeight - pad * 2) / scale
        val showIcon = maxWidth / scale >= 130.dp
        val type = MaterialTheme.typography
        // Rakam kutunun yarısını doldurur; uzun değer ("1.234,5") dar kutuda küçülür.
        val big = when { space >= 110.dp && (maxWidth - pad * 2) / scale >= 26.dp * number.length + 40.dp -> type.displaySmall; space >= 70.dp -> type.headlineMedium; else -> type.titleLarge }
        // Dar kutuda birim ("Mb/sn") rakamın yanına sığmaz, altına iner.
        val under = (maxWidth - pad * 2) / scale < 17.dp * number.length + 9.dp * unit.length + 4.dp
        WidgetCard(padding = pad) {
            Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(6.dp), Alignment.CenterVertically) {
                if (showIcon) BrandIcon(iconFor(metric), size = 20.dp)
                Text(name, style = type.titleSmall, maxLines = if (space >= 90.dp) 2 else 1, overflow = TextOverflow.Ellipsis)
            }
            Column(Modifier.weight(1f).fillMaxWidth().alpha(if (stale) StaleAlpha else 1f), Arrangement.Center) {
                Row(verticalAlignment = Alignment.Bottom) {
                    Text(number, Modifier.alignByBaseline(), style = big.merge(NumberStyle), maxLines = 1)
                    if (!under) Text(unit, Modifier.alignByBaseline().padding(start = 4.dp), style = type.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
                }
                if (under) Text(unit, style = type.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
                if (status != null) StatusPill(if (stale) "neutral" else "warn", status)
            }
            if (space >= 130.dp) Sparkline(history.map { metricValue(it, metric) }, Modifier.fillMaxWidth().height(32.dp),
                max = if (metric.endsWith("_pct") || metric.endsWith(".load") || metric.endsWith(".temp")) 100.0 else 1.0)
        }
    }
}

// ── İşlemler ──────────────────────────────────────────────────────────
private fun processFeed(graph: AppGraph, sort: String, max: Int): PcFeed<ProcessList> =
    graph.shared("processes:$sort:$max") { PcFeed(it, 2_500) { c -> c.conn.request<ProcessListReq, ProcessList>(Ops.PROCESSES_LIST, ProcessListReq(max, sort)) } }

internal fun cpuText(v: Double) = "%" + if (v < 9.95) String.format(Locale.forLanguageTag("tr-TR"), "%.1f", v) else "${Math.round(v)}"
private fun ProcessItem.amount(sort: String) = if (sort == "mem") Fmt.mb(memMb) else cpuText(cpu)

@Composable
private fun WidgetScope.TopProcessesWidget() {
    val sort = option("sort")
    FeedContent(processFeed(graph, sort, 12)) { list ->
        BoxWithConstraints(Modifier.fillMaxSize()) {
            val scale = LocalDensity.current.fontScale.coerceAtLeast(1f)
            val row = 30.dp * scale
            val rows = ((maxHeight - 52.dp) / row).toInt().coerceAtLeast(1)
            val shown = list.processes.take(rows)
            // İşlemcide çubuk bütün işlemciye, bellekte listenin en büyüğüne göredir.
            val full = if (sort == "mem") shown.maxOfOrNull { it.memMb } ?: 1.0 else 100.0
            WidgetCard(title = if (sort == "mem") "En çok bellek" else "En çok işlemci", icon = if (sort == "mem") BrandIconData.ram else def.icon) {
                Column(Modifier.fillMaxSize().padding(top = 4.dp), Arrangement.SpaceEvenly) {
                    shown.forEach { p ->
                        val part = ((if (sort == "mem") p.memMb else p.cpu) / full).toFloat().coerceIn(0f, 1f)
                        Column(Modifier.fillMaxWidth().spoken("${p.title}, ${p.amount(sort)}")) {
                            Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(8.dp)) {
                                Text(p.title, Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                Text(p.amount(sort), style = MaterialTheme.typography.bodyMedium.merge(NumberStyle), maxLines = 1)
                            }
                            LinearProgressIndicator({ part }, Modifier.fillMaxWidth().padding(top = 2.dp).height(4.dp), drawStopIndicator = {})
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun WidgetScope.ProcessesWidget() {
    var sort by rememberSaveable { mutableStateOf(option("sort")) }
    var ending by rememberSaveable { mutableStateOf<String?>(null) }
    val feed = processFeed(graph, sort, 200)
    val canEnd = connected?.scopes?.contains(Scopes.PC_MANAGE) == true
    FeedContent(feed) { list ->
        BoxWithConstraints(Modifier.fillMaxSize()) {
            val wide = maxWidth / LocalDensity.current.fontScale >= 330.dp
            WidgetCard {
                Row(Modifier.fillMaxWidth().heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically) {
                    BrandIcon(def.icon, size = 22.dp)
                    Spacer(Modifier.width(8.dp))
                    Text(if (wide) "${def.title} · ${list.total}" else def.title, Modifier.weight(1f), style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    val next = if (sort == "cpu") "mem" else "cpu"
                    TextButton({ sort = next }, Modifier.heightIn(min = 48.dp).semantics { contentDescription = "Sıralama ${SortChoices.toMap()[sort]}. ${SortChoices.toMap()[next]} sırasına geç" }) {
                        Icon(Icons.Filled.SwapVert, null, Modifier.size(18.dp)); Spacer(Modifier.width(4.dp)); Text(SortChoices.toMap()[sort].orEmpty())
                    }
                }
                val state = rememberLazyListState()
                SideEffect { if (!state.canScrollBackward) state.requestScrollToItem(0) }
                LazyColumn(Modifier.fillMaxWidth().weight(1f).scrollThumb(state), state) {
                    itemsIndexed(list.processes, key = { _, p -> p.name }) { i, p ->
                        Column {
                            if (i > 0) HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                            ProcessRow(p, sort, wide, if (p.canEnd && canEnd) ({ ending = p.name }) else null)
                        }
                    }
                }
                if (!canEnd) Text("Sonlandırmak için PC'de bu telefona “${Fmt.scope(Scopes.PC_MANAGE)}” izni verin.", Modifier.padding(top = 4.dp),
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
        }
        list.processes.firstOrNull { it.name == ending }?.let { p ->
            AlertDialog(
                onDismissRequest = { ending = null },
                title = { Text("İşlem sonlandırılsın mı?") },
                text = { Text("“${p.title}” (${p.name}) hemen kapanacak" + (if (p.count > 1) "; ${p.count} işlemi birden sonlanacak" else "") + ". Kaydedilmemiş çalışma kaybolur.") },
                confirmButton = {
                    Button(colors = ButtonDefaults.buttonColors(MaterialTheme.colorScheme.error, MaterialTheme.colorScheme.onError), onClick = {
                        ending = null
                        connected?.conn?.let { conn ->
                            act {
                                val done = try { conn.request<ProcessEndReq, ProcessEnded>(Ops.PROCESSES_END, ProcessEndReq(p.name, true)) } finally { feed.refresh() }
                                toast(if (done.failed == 0) "${p.title} sonlandırıldı" else "${p.title}: ${done.failed} işlem sonlandırılamadı")
                            }
                        }
                    }) { Text("Sonlandır") }
                },
                dismissButton = { TextButton({ ending = null }) { Text("Vazgeç") } },
            )
        }
    }
}

@Composable
private fun ProcessRow(p: ProcessItem, sort: String, wide: Boolean, onEnd: (() -> Unit)?) {
    val type = MaterialTheme.typography
    val number = type.bodyMedium.merge(NumberStyle)
    Row(Modifier.fillMaxWidth().heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f).padding(vertical = 4.dp)) {
            Text(p.title, style = type.bodyMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
            val detail = if (p.count > 1) "${p.name} · ${p.count}" else p.name
            if (detail != p.title) Text(detail, style = type.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        Spacer(Modifier.width(8.dp))
        if (wide || sort == "cpu") Text(cpuText(p.cpu), Modifier.width(52.dp), style = number, textAlign = TextAlign.End, maxLines = 1)
        if (wide || sort == "mem") Text(Fmt.mb(p.memMb), Modifier.width(72.dp), style = number, textAlign = TextAlign.End, maxLines = 1)
        // Sonlandırılamayan satırda yer boş kalır: sayılar aynı sütunda dursun.
        if (onEnd != null) IconButton(onEnd) { Icon(Icons.Filled.Close, "${p.title}: sonlandır") } else Box(Modifier.size(48.dp))
    }
}
