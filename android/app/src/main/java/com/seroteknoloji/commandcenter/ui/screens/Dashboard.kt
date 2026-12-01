package com.seroteknoloji.commandcenter.ui.screens

import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.protocol.AlertRule
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.protocol.TelemetryFrame
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.EmptyState
import com.seroteknoloji.commandcenter.ui.components.GaugeCard
import com.seroteknoloji.commandcenter.ui.components.InfoBanner
import com.seroteknoloji.commandcenter.ui.components.MetricCard
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import kotlin.math.roundToInt

/** Panel: panel ikonundaki gibi ibreli göstergeler (kullanım ya da sıcaklık), ağ kartı, uyarılar ve kurallar. */
@Composable
fun DashboardTab(graph: AppGraph, state: ConnState, onOpenPcs: () -> Unit) {
    val frame by graph.connections.telemetry.collectAsState()
    val history by graph.connections.history.collectAsState()
    val alerts by graph.connections.alerts.collectAsState()
    val rules by graph.connections.alertRules.collectAsState()
    val info by graph.connections.systemInfo.collectAsState()
    var tempMode by rememberSaveable { mutableStateOf(false) }
    val columns = when (widthLevel()) { 3 -> 4; 2 -> 3; else -> 2 }
    val full = GridItemSpan(columns)
    val connected = state as? ConnState.Connected

    LazyVerticalGrid(
        columns = GridCells.Fixed(columns),
        contentPadding = PaddingValues(16.dp),
        horizontalArrangement = GridSpacing, verticalArrangement = GridSpacing,
        modifier = Modifier.fillMaxSize(),
    ) {
        if (connected == null) item(span = { full }) { OfflineNotice(state, graph, onOpenPcs) }

        if (connected != null && Scopes.TELEMETRY_READ !in connected.scopes) {
            item(span = { full }) {
                EmptyState(BrandIconData.shield, "Telemetri izni yok", "PC'de Cihazlar → İzinler'den 'Telemetri ve uyarılar'ı açın.")
            }
            return@LazyVerticalGrid
        }

        item(span = { full }) { UpdateBanner(graph) }

        alerts.forEach { a ->
            item(span = { full }, key = "alert-${a.ruleId}") {
                InfoBanner(if (a.severity == "critical") "critical" else "warn",
                    "${Fmt.metricName(a.metric)}: ${Fmt.metric(a.metric, a.value)}",
                    "Sınır ${Fmt.metric(a.metric, a.threshold)} · ${Fmt.ago(a.since)} başladı")
            }
        }

        val f = frame
        if (f == null) {
            if (connected != null) item(span = { full }) { Text("Sensörler okunuyor…", style = MaterialTheme.typography.bodyMedium, modifier = Modifier.padding(8.dp)) }
        } else {
            item(span = { full }) {
                SingleChoiceSegmentedButtonRow(Modifier.fillMaxWidth()) {
                    SegmentedButton(selected = !tempMode, onClick = { tempMode = false }, shape = SegmentedButtonDefaults.itemShape(0, 2)) { Text("Kullanım") }
                    SegmentedButton(selected = tempMode, onClick = { tempMode = true }, shape = SegmentedButtonDefaults.itemShape(1, 2)) { Text("Sıcaklık") }
                }
            }
            gauges(f, rules, alerts.map { it.metric }.toSet(), tempMode).forEach { g ->
                item(key = g.key) {
                    GaugeCard(g.icon, g.title, g.value, g.max, g.threshold, g.valueText, g.unit, g.secondary, g.role, g.status, g.a11y)
                }
            }
            f.net?.takeIf { it.isNotEmpty() }?.let { n ->
                item(span = { full }, key = "net") {
                    val rx = n.sumOf { it.rxBps ?: 0.0 }; val tx = n.sumOf { it.txBps ?: 0.0 }
                    val (v, u) = Fmt.rate(rx)
                    MetricCard(BrandIconData.network, "Ağ", v, "$u ↓", "Yükleme ${Fmt.rate(tx).let { "${it.first} ${it.second}" }} ↑", "active", "Aktif",
                        history.map { fr -> fr.net?.sumOf { it.rxBps ?: 0.0 } }, max = 1.0)
                }
            }
            item(span = { full }) {
                Text(if (connected == null) "Son bilinen değerler" else "Canlı · ${Fmt.transport(connected.transport)}",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }

        if (connected != null && Scopes.CONFIG_ALERTS in connected.scopes) {
            item(span = { full }) { AlertRulesSection(graph) }
        }

        info?.let { i ->
            item(span = { full }) { SectionHeader("Sistem") }
            item(span = { full }) {
                Text(listOfNotNull(i.cpuName, i.gpus.firstOrNull(), i.ramTotalMb?.let { "${Fmt.mb(it)} RAM" }, "açık kalma ${i.uptimeS / 3600} sa").joinToString(" · "),
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
        }
    }
}

private data class GaugeItem(
    val key: String, val icon: BrandIconDef, val title: String, val value: Double?, val max: Double, val threshold: Double?,
    val valueText: String, val unit: String, val secondary: String, val role: String, val status: String, val a11y: String,
)

/** Etkin "üstünde" kurallar içinde en düşük eşik (uyarının başladığı nokta). */
private fun thresholdFor(rules: List<AlertRule>, vararg metrics: String): Double? =
    rules.filter { it.enabled && it.op.startsWith(">") && metrics.any { m -> it.metric == m || it.metric.startsWith(m.substringBefore('.') + "[") && it.metric.endsWith("." + m.substringAfter('.')) } }
        .minOfOrNull { it.value }

private fun gauges(f: TelemetryFrame, rules: List<AlertRule>, alerted: Set<String>, tempMode: Boolean): List<GaugeItem> {
    fun pct(v: Double?) = v?.roundToInt()?.toString() ?: "—"
    fun item(key: String, icon: BrandIconDef, title: String, metric: String, value: Double?, unit: String, secondary: String, kind: String): GaugeItem {
        val threshold = thresholdFor(rules, metric)
        val over = value != null && threshold != null && value >= threshold
        val (role, status) = when {
            metric in alerted || over -> "warn" to "Eşik aşıldı"
            value == null -> "neutral" to "Veri yok"
            else -> "ok" to "Normal"
        }
        val spoken = if (value == null) "veri yok" else if (unit == "°C") "${value.roundToInt()} derece" else "yüzde ${value.roundToInt()}"
        val limit = threshold?.let { if (unit == "°C") ", sınır ${it.roundToInt()} derece" else ", sınır yüzde ${it.roundToInt()}" } ?: ""
        return GaugeItem(key, icon, title, value, 100.0, threshold, pct(value), if (unit == "%") "%" else unit, secondary, role, status,
            "$title $kind $spoken$limit, $status. $secondary")
    }

    val list = mutableListOf<GaugeItem>()
    val c = f.cpu
    val g = f.gpu?.firstOrNull()
    val r = f.ram
    val d = f.disk?.firstOrNull()
    val clock = c?.clockMhz?.let { " · ${String.format(java.util.Locale.forLanguageTag("tr-TR"), "%.2f", it / 1000)} GHz" } ?: ""

    if (!tempMode) {
        if (c != null) list += item("cpu", BrandIconData.cpu, "CPU", "cpu.load", c.load, "%", (listOfNotNull(c.temp?.let { Fmt.temp(it) }).joinToString() + clock).removePrefix(" · ").ifBlank { "—" }, "kullanımı")
        if (g != null) list += item("gpu", BrandIconData.gpu, "GPU", "gpu.load", g.load, "%",
            listOfNotNull(g.temp?.let { Fmt.temp(it) }, g.vramUsedMb?.let { "VRAM ${Fmt.mb(it)}" }).joinToString(" · ").ifBlank { g.name ?: "" }, "kullanımı")
        if (r != null) list += item("ram", BrandIconData.ram, "RAM", "ram.used_pct", r.usedPct, "%", "${Fmt.mb(r.usedMb)} / ${Fmt.mb(r.totalMb)}", "kullanımı")
        if (d != null) list += item("disk", BrandIconData.disk, "Disk ${d.id}", "disk.used_pct", d.usedPct, "%", listOfNotNull("dolu", d.temp?.let { Fmt.temp(it) }).joinToString(" · "), "doluluğu")
    } else {
        if (c != null) list += item("cpu", BrandIconData.temperature, "CPU", "cpu.temp", c.temp, "°C", "Yük %${pct(c.load)}$clock", "sıcaklığı")
        if (g != null) list += item("gpu", BrandIconData.temperature, "GPU", "gpu.temp", g.temp, "°C",
            listOfNotNull("Yük %${pct(g.load)}", g.fanPct?.let { "Fan %${it.roundToInt()}" }).joinToString(" · "), "sıcaklığı")
        if (d != null) list += item("disk", BrandIconData.temperature, "Disk ${d.id}", "disk.temp", d.temp, "°C", "Doluluk %${pct(d.usedPct)}", "sıcaklığı")
        if (r != null) list += item("ram", BrandIconData.ram, "RAM", "ram.used_pct", r.usedPct, "%", "${Fmt.mb(r.usedMb)} / ${Fmt.mb(r.totalMb)}", "kullanımı")
    }
    return list
}
