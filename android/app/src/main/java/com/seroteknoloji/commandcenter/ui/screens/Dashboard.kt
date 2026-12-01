package com.seroteknoloji.commandcenter.ui.screens

import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.protocol.TelemetryFrame
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.EmptyState
import com.seroteknoloji.commandcenter.ui.components.InfoBanner
import com.seroteknoloji.commandcenter.ui.components.MetricCard
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import kotlinx.coroutines.delay

@Composable
fun DashboardTab(graph: AppGraph, state: ConnState, onOpenPcs: () -> Unit) {
    val frame by graph.connections.telemetry.collectAsState()
    val history by graph.connections.history.collectAsState()
    val alerts by graph.connections.alerts.collectAsState()
    val info by graph.connections.systemInfo.collectAsState()
    val now = remember { mutableLongStateOf(System.currentTimeMillis()) }
    LaunchedEffect(Unit) { while (true) { delay(1000); now.longValue = System.currentTimeMillis() } }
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
            metricItems(f, history, alerts.map { it.metric }.toSet()).forEach { m ->
                item(key = m.key) {
                    MetricCard(m.icon, m.title, m.value, m.unit, m.secondary, m.role, m.status, m.history, max = m.max, threshold = m.threshold)
                }
            }
            item(span = { full }) {
                val stale = connected == null
                Text(if (stale) "Son bilinen değerler" else "Canlı · ${Fmt.transport(connected?.transport)}",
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

private data class MetricItem(
    val key: String, val icon: com.seroteknoloji.commandcenter.ui.icons.BrandIconDef, val title: String, val value: String, val unit: String,
    val secondary: String, val role: String, val status: String, val history: List<Double?>, val max: Double = 100.0, val threshold: Double? = null,
)

private fun metricItems(f: TelemetryFrame, h: List<TelemetryFrame>, alerted: Set<String>): List<MetricItem> {
    fun state(metric: String, v: Double?, warnAbove: Double? = null): Pair<String, String> = when {
        metric in alerted -> "warn" to "Eşik aşıldı"
        v == null -> "neutral" to "Veri yok"
        warnAbove != null && v > warnAbove -> "warn" to "Yüksek"
        else -> "ok" to "Normal"
    }
    val items = mutableListOf<MetricItem>()
    f.cpu?.let { c ->
        val (r, s) = state("cpu.temp", c.temp ?: c.load)
        items += MetricItem("cpu", BrandIconData.cpu, "CPU", Fmt.pct(c.load), "%",
            "Sıcaklık ${Fmt.temp(c.temp)}" + (c.clockMhz?.let { " · ${"%.2f".format(it / 1000)} GHz" } ?: ""), r, s, h.map { it.cpu?.load })
    }
    f.gpu?.firstOrNull()?.let { g ->
        val (r, s) = state("gpu.temp", g.temp ?: g.load)
        items += MetricItem("gpu", BrandIconData.gpu, "GPU", Fmt.pct(g.load), "%",
            listOfNotNull(g.temp?.let { Fmt.temp(it) }, g.vramUsedMb?.let { "VRAM ${Fmt.mb(it)}" }).joinToString(" · ").ifBlank { g.name ?: "" }, r, s, h.map { it.gpu?.firstOrNull()?.load })
    }
    f.ram?.let { m ->
        val (r, s) = state("ram.used_pct", m.usedPct)
        items += MetricItem("ram", BrandIconData.ram, "RAM", Fmt.pct(m.usedPct), "%", "${Fmt.mb(m.usedMb)} / ${Fmt.mb(m.totalMb)}", r, s, h.map { it.ram?.usedPct }, threshold = 92.0)
    }
    f.net?.takeIf { it.isNotEmpty() }?.let { n ->
        val rx = n.sumOf { it.rxBps ?: 0.0 }; val tx = n.sumOf { it.txBps ?: 0.0 }
        val (v, u) = Fmt.rate(rx)
        items += MetricItem("net", BrandIconData.network, "Ağ", v, "$u ↓", "Yükleme ${Fmt.rate(tx).let { "${it.first} ${it.second}" }}", "active", "Aktif",
            h.map { fr -> fr.net?.sumOf { it.rxBps ?: 0.0 } }, max = 1.0)
    }
    f.disk?.firstOrNull()?.let { d ->
        val (r, s) = state("disk.temp", d.usedPct, warnAbove = 90.0)
        items += MetricItem("disk", BrandIconData.disk, "Disk ${d.id}", Fmt.pct(d.usedPct), "% dolu",
            listOfNotNull(d.temp?.let { Fmt.temp(it) }, "yazma ${Fmt.rate(d.writeBps).let { "${it.first} ${it.second}" }}").joinToString(" · "), r, s,
            h.map { fr -> fr.disk?.firstOrNull { it.id == d.id }?.writeBps?.let { w -> minOf(100.0, w / 1e6) } })
    }
    return items
}
