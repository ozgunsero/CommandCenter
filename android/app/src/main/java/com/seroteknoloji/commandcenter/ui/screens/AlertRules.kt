package com.seroteknoloji.commandcenter.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.AlertDelete
import com.seroteknoloji.commandcenter.protocol.AlertRule
import com.seroteknoloji.commandcenter.protocol.AlertRules
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.ListRow
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import kotlinx.coroutines.launch

// ── Eşik kuralları ────────────────────────────────────────────────────
private val Metrics = listOf("cpu.temp", "cpu.load", "gpu.temp", "gpu.load", "gpu.vram_used_pct", "ram.used_pct", "disk.temp")

@Composable
fun AlertRulesSection(graph: AppGraph) {
    val scope = rememberCoroutineScope()
    val sharedRules by graph.connections.alertRules.collectAsState()
    var rules by remember { mutableStateOf<List<AlertRule>?>(null) }
    LaunchedEffect(sharedRules) { if (sharedRules.isNotEmpty()) rules = sharedRules }
    // Kural değişince panel göstergeleri de güncellensin.
    LaunchedEffect(rules) { rules?.let { graph.connections.setAlertRules(it) } }
    var editing by remember { mutableStateOf<AlertRule?>(null) }
    var error by remember { mutableStateOf<String?>(null) }

    suspend fun load() { runCatching { rules = graph.connections.call<Empty, AlertRules>(Ops.ALERTS_LIST, Empty).rules }.onFailure { error = it.message } }
    LaunchedEffect(Unit) { load() }

    Column {
        SectionHeader("Eşik uyarıları") {
            TextButton(onClick = { editing = AlertRule("r${System.currentTimeMillis() % 1_000_000}", "cpu.temp", ">", 85.0, 10_000, 80.0) }) { Text("Kural ekle") }
        }
        FlatCard(Modifier.fillMaxWidth()) {
            val list = rules.orEmpty()
            if (list.isEmpty()) Text(error ?: "Kural yok", style = MaterialTheme.typography.bodySmall)
            list.forEachIndexed { i, r ->
                if (i > 0) HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                ListRow(if (r.severity == "critical") BrandIconData.alert else BrandIconData.temperature,
                    "${Fmt.metricName(r.metric)} ${r.op} ${Fmt.metric(r.metric, r.value)}",
                    "${if (r.severity == "critical") "Kritik" else "Uyarı"} · ${r.forMs / 1000} sn" + (r.clearBelow?.let { " · ${Fmt.metric(r.metric, it)} altında kapanır" } ?: ""),
                    titleLines = 2) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Switch(r.enabled, onCheckedChange = { on ->
                            scope.launch { runCatching { rules = graph.connections.call<AlertRule, AlertRules>(Ops.ALERTS_SET, r.copy(enabled = on)).rules } }
                        })
                        IconButton(onClick = { editing = r }) { Icon(Icons.Filled.Edit, "Kuralı düzenle") }
                    }
                }
            }
            Text("Kurallar PC'de değerlendirilir; uygulama kapalıyken uyarı almak için PC'ler → 'Arka planda uyarı al'ı açın.",
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 8.dp))
        }
    }

    editing?.let { r ->
        var metric by remember(r) { mutableStateOf(r.metric) }
        var above by remember(r) { mutableStateOf(r.op.startsWith(">")) }
        var value by remember(r) { mutableStateOf(r.value.toInt().toString()) }
        var clear by remember(r) { mutableStateOf(r.clearBelow?.toInt()?.toString().orEmpty()) }
        var seconds by remember(r) { mutableStateOf((r.forMs / 1000).toString()) }
        var critical by remember(r) { mutableStateOf(r.severity == "critical") }
        val v = value.toDoubleOrNull(); val cl = clear.toDoubleOrNull(); val sec = seconds.toIntOrNull()
        val problem = when {
            v == null -> "Sınır değeri girin"
            sec == null || sec !in 0..3600 -> "Süre 0–3600 sn olmalı"
            cl != null && (if (above) cl > v else cl < v) -> if (above) "Kapanma değeri sınırdan küçük olmalı" else "Kapanma değeri sınırdan büyük olmalı"
            else -> null
        }
        val exists = rules.orEmpty().any { it.ruleId == r.ruleId }
        AlertDialog(
            onDismissRequest = { editing = null },
            icon = { BrandIcon(BrandIconData.alert, size = 28.dp) },
            title = { Text(if (exists) "Kuralı düzenle" else "Yeni kural") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        Metrics.take(4).forEach { m -> FilterChip(metric == m, { metric = m }, label = { Text(Fmt.metricName(m).replace(" sıcaklığı", " °C").replace(" yükü", " %")) }) }
                    }
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        Metrics.drop(4).forEach { m -> FilterChip(metric == m, { metric = m }, label = { Text(Fmt.metricName(m)) }) }
                    }
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        FilterChip(above, { above = true }, label = { Text("üstünde") })
                        FilterChip(!above, { above = false }, label = { Text("altında") })
                        FilterChip(!critical, { critical = false }, label = { Text("Uyarı") })
                        FilterChip(critical, { critical = true }, label = { Text("Kritik") })
                    }
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        OutlinedTextField(value, { value = it }, label = { Text("Sınır") }, singleLine = true, modifier = Modifier.weight(1f), keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number))
                        OutlinedTextField(clear, { clear = it }, label = { Text("Kapanma") }, singleLine = true, modifier = Modifier.weight(1f), keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number))
                        OutlinedTextField(seconds, { seconds = it }, label = { Text("Süre sn") }, singleLine = true, modifier = Modifier.weight(1f), keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number))
                    }
                    problem?.let { Text(it, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall) }
                }
            },
            confirmButton = {
                Button(enabled = problem == null, onClick = {
                    val rule = r.copy(metric = metric, op = if (above) ">" else "<", value = v!!, clearBelow = cl, forMs = sec!! * 1000, severity = if (critical) "critical" else "warn")
                    editing = null
                    scope.launch { runCatching { rules = graph.connections.call<AlertRule, AlertRules>(Ops.ALERTS_SET, rule).rules }.onFailure { error = it.message } }
                }) { Text("Kaydet") }
            },
            dismissButton = {
                Row {
                    if (exists) TextButton(onClick = {
                        editing = null
                        scope.launch { runCatching { rules = graph.connections.call<AlertDelete, AlertRules>(Ops.ALERTS_DELETE, AlertDelete(r.ruleId)).rules } }
                    }) { Text("Sil") }
                    TextButton(onClick = { editing = null }) { Text("Vazgeç") }
                }
            },
        )
    }
}
