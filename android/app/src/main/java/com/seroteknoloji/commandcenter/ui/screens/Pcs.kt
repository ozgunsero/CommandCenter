package com.seroteknoloji.commandcenter.ui.screens

import android.Manifest
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.VerticalDivider
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.toggleable
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.notify.MonitorService
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.ListRow
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.components.StatusPill
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import kotlinx.coroutines.launch

// ── PC'ler ve ayarlar ─────────────────────────────────────────────────
@Composable
fun PcsTab(graph: AppGraph, state: ConnState, snackbar: SnackbarHostState, onAddPc: () -> Unit) {
    val profiles by graph.profiles.profiles.collectAsState(initial = emptyList())
    val active by graph.profiles.activePcId.collectAsState(initial = null)
    var selected by remember { mutableStateOf<String?>(null) }
    val wide = widthLevel() == 3
    val current = profiles.firstOrNull { it.pcId == (selected ?: active) } ?: profiles.firstOrNull()

    if (wide) {
        // Tablet: liste + detay iki bölme.
        Row(Modifier.fillMaxSize()) {
            Column(Modifier.width(360.dp).fillMaxHeight().verticalScroll(rememberScrollState()).padding(16.dp)) {
                PcList(graph, profiles, active, state, current?.pcId, onSelect = { selected = it }, onAddPc = onAddPc)
                SettingsSection(graph)
            }
            VerticalDivider(color = MaterialTheme.colorScheme.outlineVariant)
            Column(Modifier.weight(1f).fillMaxHeight().verticalScroll(rememberScrollState()).padding(16.dp)) {
                current?.let { PcDetail(graph, it, state, snackbar) }
            }
        }
    } else {
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp)) {
            PcList(graph, profiles, active, state, null, onSelect = { selected = if (selected == it) null else it }, onAddPc = onAddPc)
            profiles.firstOrNull { it.pcId == selected }?.let { PcDetail(graph, it, state, snackbar) }
            SettingsSection(graph)
        }
    }
}

@Composable
private fun PcList(graph: AppGraph, profiles: List<PcProfile>, active: String?, state: ConnState, highlighted: String?, onSelect: (String) -> Unit, onAddPc: () -> Unit) {
    val scope = rememberCoroutineScope()
    SectionHeader("Eşleşmiş PC'ler") { TextButton(onClick = onAddPc) { Text("PC ekle") } }
    FlatCard(Modifier.fillMaxWidth()) {
        profiles.forEachIndexed { i, p ->
            if (i > 0) HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
            val isActive = p.pcId == (active ?: profiles.first().pcId)
            val (role, label) = if (isActive) stateLabel(state) else "neutral" to "Etkin değil"
            Row(Modifier.fillMaxWidth().selectable(selected = isActive, role = Role.RadioButton) {
                scope.launch { graph.profiles.setActive(p.pcId) }; onSelect(p.pcId)
            }.heightIn(min = 64.dp), verticalAlignment = Alignment.CenterVertically) {
                RadioButton(selected = isActive, onClick = null)
                Spacer(Modifier.width(8.dp))
                Column(Modifier.weight(1f)) {
                    Text(p.pcName, style = MaterialTheme.typography.bodyLarge)
                    StatusPill(role, label)
                }
                TextButton(onClick = { onSelect(p.pcId) }) { Text(if (highlighted == p.pcId) "Ayrıntılar ›" else "Ayrıntılar") }
            }
        }
    }
}

@Composable
private fun PcDetail(graph: AppGraph, p: PcProfile, state: ConnState, snackbar: SnackbarHostState) {
    val scope = rememberCoroutineScope()
    var manual by remember(p.pcId) { mutableStateOf(p.manualHost.orEmpty()) }
    var confirmRemove by remember { mutableStateOf(false) }
    val c = (state as? ConnState.Connected)?.takeIf { it.profile.pcId == p.pcId }

    SectionHeader(p.pcName)
    FlatCard(Modifier.fillMaxWidth()) {
        ListRow(BrandIconData.network, "Bağlantı", c?.let { "${Fmt.transport(it.transport)} · ${it.conn.endpoint.host}:${p.port}" } ?: "Bağlı değil")
        ListRow(BrandIconData.wifiLink, "Bilinen adresler", p.hosts.joinToString(" · ") { it.addr }.ifBlank { "—" })
        ListRow(BrandIconData.shield, "İzinler", (c?.scopes ?: p.scopes).joinToString { Fmt.scope(it) })
        ListRow(BrandIconData.usb, "USB ile bağlanma", "Kabloyu takın; PC'de adb yüklüyse otomatik olarak USB'ye geçer.")
        OutlinedTextField(manual, { manual = it }, label = { Text("Elle adres (VPN / Tailscale)") }, placeholder = { Text("örn. 100.92.14.7") },
            singleLine = true, modifier = Modifier.fillMaxWidth().padding(top = 8.dp))
        Row(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(onClick = { scope.launch { graph.profiles.setManualHost(p.pcId, manual); snackbar.showSnackbar("Adres kaydedildi") } }, Modifier.heightIn(min = 48.dp)) { Text("Kaydet") }
            OutlinedButton(onClick = { graph.connections.retryNow() }, Modifier.heightIn(min = 48.dp)) { Text("Yeniden bağlan") }
        }
        Text("PC'nin IP'si değişirse uygulama onu ağda kimliğinden bulur. Bulamazsa PC'de 'Yalnızca adres güncelleme QR'ı'nı tarayın.",
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 8.dp))
        TextButton(onClick = { confirmRemove = true }, modifier = Modifier.padding(top = 8.dp).heightIn(min = 48.dp)) { Text("Bu PC'yi kaldır") }
    }
    WakeSettingsCard(graph, p, snackbar)
    if (confirmRemove) AlertDialog(
        onDismissRequest = { confirmRemove = false },
        title = { Text("${p.pcName} kaldırılsın mı?") },
        text = { Text("Bu telefon PC'yi unutur. Tekrar kullanmak için yeniden QR ile eşleştirmeniz gerekir. PC tarafındaki kaydı PC'de Cihazlar'dan kaldırabilirsiniz.") },
        confirmButton = { Button(onClick = { confirmRemove = false; scope.launch { graph.profiles.remove(p.pcId) } }) { Text("Kaldır") } },
        dismissButton = { TextButton(onClick = { confirmRemove = false }) { Text("Vazgeç") } },
    )
}

@Composable
private fun SettingsSection(graph: AppGraph) {
    val scope = rememberCoroutineScope()
    val context = LocalContext.current
    val theme by graph.settings.theme.collectAsState(initial = "system")
    val palette by graph.settings.palette.collectAsState(initial = "brand")
    val monitor by graph.settings.monitor.collectAsState(initial = false)
    val mediaPanel by graph.settings.mediaPanel.collectAsState(initial = false)
    val notifPerm = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { }

    UpdateCard(graph)
    SectionHeader("Ayarlar")
    FlatCard(Modifier.fillMaxWidth()) {
        Text("Renk teması", style = MaterialTheme.typography.titleSmall)
        Text("Her tema gündüz (açık) ve gece (koyu) görünümüne uyar.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        Box(Modifier.padding(top = 8.dp)) { PalettePicker(palette) { scope.launch { graph.settings.setPalette(it) } } }
        HorizontalDivider(Modifier.padding(vertical = 8.dp), color = MaterialTheme.colorScheme.outlineVariant)
        Text("Gündüz / gece", style = MaterialTheme.typography.titleSmall)
        listOf("system" to "Sistem", "light" to "Açık", "dark" to "Koyu").forEach { (k, label) ->
            Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).selectable(theme == k, role = Role.RadioButton) { scope.launch { graph.settings.setTheme(k) } },
                verticalAlignment = Alignment.CenterVertically) {
                RadioButton(theme == k, onClick = null); Spacer(Modifier.width(8.dp)); Text(label)
            }
        }
        HorizontalDivider(Modifier.padding(vertical = 8.dp), color = MaterialTheme.colorScheme.outlineVariant)
        Row(Modifier.fillMaxWidth().heightIn(min = 56.dp).toggleable(monitor, role = Role.Switch) { on ->
            scope.launch {
                graph.settings.setMonitor(on)
                if (on) {
                    if (Build.VERSION.SDK_INT >= 33) notifPerm.launch(Manifest.permission.POST_NOTIFICATIONS)
                    MonitorService.start(context)
                } else MonitorService.stop(context)
            }
        }, verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("Arka planda uyarı al", style = MaterialTheme.typography.bodyLarge)
                Text("Uygulama kapalıyken de PC'deki sıcaklık/yük uyarıları bildirim olarak gelir. Kalıcı bir bildirim gösterir.",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            Switch(monitor, onCheckedChange = null)
        }
        HorizontalDivider(Modifier.padding(vertical = 8.dp), color = MaterialTheme.colorScheme.outlineVariant)
        Row(Modifier.fillMaxWidth().heightIn(min = 56.dp).toggleable(mediaPanel, role = Role.Switch) { on ->
            scope.launch {
                graph.settings.setMediaPanel(on)
                if (on) {
                    if (Build.VERSION.SDK_INT >= 33) notifPerm.launch(Manifest.permission.POST_NOTIFICATIONS)
                    com.seroteknoloji.commandcenter.notify.PcMediaService.start(context)
                } else com.seroteknoloji.commandcenter.notify.PcMediaService.stop(context)
            }
        }, verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text("Medya kontrolü bildirim panelinde", style = MaterialTheme.typography.bodyLarge)
                Text("PC'de çalan, bildirim panelindeki medya oynatıcısında görünür. Telefonun ses tuşları PC'nin sesini değiştirir. Bağlantı açık kalır, bu yüzden pil kullanımı biraz artar.",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            Switch(mediaPanel, onCheckedChange = null)
        }
        HorizontalDivider(Modifier.padding(vertical = 8.dp), color = MaterialTheme.colorScheme.outlineVariant)
        Text("Bu cihaz: ${graph.deviceName} · sürüm ${graph.updater.currentVersion} · protokol v1", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}
