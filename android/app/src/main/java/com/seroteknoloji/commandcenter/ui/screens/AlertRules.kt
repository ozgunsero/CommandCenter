package com.seroteknoloji.commandcenter.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material3.AlertDialogDefaults
import androidx.compose.material3.BasicAlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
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
import androidx.compose.runtime.saveable.Saver
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.AlertDelete
import com.seroteknoloji.commandcenter.protocol.AlertRule
import com.seroteknoloji.commandcenter.protocol.AlertRules
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.ProtocolJson
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.ListRow
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.launch

// ── Eşik kuralları ────────────────────────────────────────────────────
private val Metrics = listOf("cpu.temp", "cpu.load", "gpu.temp", "gpu.load", "gpu.vram_used_pct", "ram.used_pct", "disk.temp")

/** Kural yalnız bu ekranda değişir ama göstergeler de kullanır: tek kaynak ConnectionManager.alertRules. */
@Composable
fun AlertRulesSection(graph: AppGraph) {
    val scope = rememberCoroutineScope()
    val rules by graph.connections.alertRules.collectAsState()
    var editing by rememberSaveable(stateSaver = RuleSaver) { mutableStateOf<AlertRule?>(null) }
    var error by remember { mutableStateOf<String?>(null) }

    suspend fun apply(request: suspend () -> AlertRules) {
        runCatching { request() }
            .onSuccess { graph.connections.setAlertRules(it.rules); error = null }
            .onFailure { if (it is CancellationException) throw it; error = it.message ?: "İşlem başarısız" }
    }
    fun save(rule: AlertRule) { scope.launch { apply { graph.connections.call(Ops.ALERTS_SET, rule) } } }
    LaunchedEffect(Unit) { apply { graph.connections.call(Ops.ALERTS_LIST, Empty) } }

    Column {
        SectionHeader("Eşik uyarıları") {
            TextButton(onClick = { editing = AlertRule("r${System.currentTimeMillis() % 1_000_000}", "cpu.temp", ">", 85.0, 10_000, 80.0) }) { Text("Kural ekle") }
        }
        FlatCard(Modifier.fillMaxWidth()) {
            error?.let { Text(it, color = MaterialTheme.colorScheme.error, style = MaterialTheme.typography.bodySmall) }
            if (rules.isEmpty() && error == null) Text("Kural yok", style = MaterialTheme.typography.bodySmall)
            rules.forEachIndexed { i, r ->
                if (i > 0) HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                ListRow(if (r.severity == "critical") BrandIconData.alert else BrandIconData.temperature,
                    "${Fmt.metricName(r.metric)} ${r.op} ${Fmt.metric(r.metric, r.value)}",
                    "${if (r.severity == "critical") "Kritik" else "Uyarı"} · ${r.forMs / 1000} sn" + (r.clearBelow?.let { " · ${Fmt.metric(r.metric, it)} altında kapanır" } ?: ""),
                    titleLines = 2) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Switch(r.enabled, onCheckedChange = { on -> save(r.copy(enabled = on)) },
                            modifier = Modifier.semantics { contentDescription = "${Fmt.metricName(r.metric)} kuralı" })
                        IconButton(onClick = { editing = r }) { Icon(Icons.Filled.Edit, "Kuralı düzenle") }
                    }
                }
            }
            Text("Kurallar PC'de değerlendirilir; uygulama kapalıyken uyarı almak için Tümü → Bildirimler'den 'Arka planda uyarı al'ı açın.",
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 8.dp))
        }
    }

    editing?.let { r ->
        RuleDialog(r, exists = rules.any { it.ruleId == r.ruleId }, onDismiss = { editing = null },
            onDelete = { editing = null; scope.launch { apply { graph.connections.call(Ops.ALERTS_DELETE, AlertDelete(r.ruleId)) } } },
            onSave = { editing = null; save(it) })
    }
}

/** Döndürünce açık düzenleme penceresi kapanmasın. */
private val RuleSaver = Saver<AlertRule?, String>(
    save = { r -> r?.let { ProtocolJson.encodeToString(AlertRule.serializer(), it) } },
    restore = { ProtocolJson.decodeFromString(AlertRule.serializer(), it) },
)

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun RuleDialog(r: AlertRule, exists: Boolean, onDismiss: () -> Unit, onDelete: () -> Unit, onSave: (AlertRule) -> Unit) {
    var metric by rememberSaveable { mutableStateOf(r.metric) }
    var above by rememberSaveable { mutableStateOf(r.op.startsWith(">")) }
    var value by rememberSaveable { mutableStateOf(r.value.toInt().toString()) }
    var clear by rememberSaveable { mutableStateOf(r.clearBelow?.toInt()?.toString().orEmpty()) }
    var seconds by rememberSaveable { mutableStateOf((r.forMs / 1000).toString()) }
    var critical by rememberSaveable { mutableStateOf(r.severity == "critical") }
    val v = value.toDoubleOrNull(); val cl = clear.toDoubleOrNull(); val sec = seconds.toIntOrNull()
    val problem = when {
        v == null -> "Sınır değeri girin"
        sec == null || sec !in 0..3600 -> "Süre 0–3600 sn olmalı"
        cl != null && (if (above) cl > v else cl < v) -> if (above) "Kapanma değeri sınırdan küçük olmalı" else "Kapanma değeri sınırdan büyük olmalı"
        else -> null
    }
    BasicAlertDialog(onDismissRequest = onDismiss) {
        Surface(shape = AlertDialogDefaults.shape, color = AlertDialogDefaults.containerColor) {
            // AlertDialog'da başlık ve düğmeler sabittir; yatayda klavye açılınca alanlara yer kalmaz. Burada hepsi birlikte kayar.
            Column(Modifier.verticalScroll(rememberScrollState()).padding(24.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Row(horizontalArrangement = Arrangement.spacedBy(12.dp), verticalAlignment = Alignment.CenterVertically) {
                    BrandIcon(BrandIconData.alert, size = 28.dp)
                    Text(if (exists) "Kuralı düzenle" else "Yeni kural", style = MaterialTheme.typography.headlineSmall, modifier = Modifier.semantics { heading() })
                }
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Metrics.forEach { m -> FilterChip(metric == m, { metric = m }, label = { Text(Fmt.metricName(m).replace(" sıcaklığı", " °C").replace(" yükü", " %")) }) }
                }
                FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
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
                FlowRow(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                    if (exists) TextButton(onClick = onDelete) { Text("Sil") }
                    TextButton(onClick = onDismiss) { Text("Vazgeç") }
                    Button(enabled = problem == null, onClick = {
                        onSave(r.copy(metric = metric, op = if (above) ">" else "<", value = v!!, clearBelow = cl, forMs = sec!! * 1000, severity = if (critical) "critical" else "warn"))
                    }) { Text("Kaydet") }
                }
            }
        }
    }
}
