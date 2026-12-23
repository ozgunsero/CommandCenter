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
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.notify.MonitorService
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.ListRow
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.shell.MenuSheetHeader
import kotlinx.coroutines.launch

/** "Tümü" ekranındaki ayar düğmeleri; her biri Güç gibi alttan açılan bir menüdür. */
enum class SettingsSection(val title: String, val icon: BrandIconDef) {
    Pc("PC ayarları", BrandIconData.settings),
    Look("Görünüm", BrandIconData.palette),
    Notify("Bildirimler", BrandIconData.bell),
    Update("Güncelleme", BrandIconData.update),
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun SettingsSheet(graph: AppGraph, actions: PcActions, section: SettingsSection?, profile: PcProfile?, state: ConnState, snackbar: SnackbarHostState, onClose: () -> Unit) {
    val sheet = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    var shown by remember { mutableStateOf<SettingsSection?>(null) }
    LaunchedEffect(section) {
        if (section != null) { val again = shown != null; shown = section; if (again) sheet.show() }
        else { if (shown != null) sheet.hide(); shown = null }
    }
    val s = shown ?: return
    ModalBottomSheet(onDismissRequest = onClose, sheetState = sheet, sheetMaxWidth = 640.dp, dragHandle = null) {
        MenuSheetHeader(if (s == SettingsSection.Pc && profile != null) "${s.title} · ${profile.pcName}" else s.title, "${s.title} penceresini kapat", onClose)
        Box {
            Column(Modifier.imePadding().verticalScroll(rememberScrollState()).padding(start = 16.dp, end = 16.dp, bottom = 16.dp)) {
                when (s) {
                    SettingsSection.Pc -> if (profile != null) key(profile.pcId) { PcDetail(graph, actions, profile, state, snackbar, onRemoved = onClose) }
                    SettingsSection.Look -> LookSettings(graph)
                    SettingsSection.Notify -> NotifySettings(graph)
                    SettingsSection.Update -> UpdateCard(graph)
                }
            }
            SnackbarHost(snackbar, Modifier.align(Alignment.BottomCenter).imePadding())   // kabuktaki ileti menünün arkasında kalır
        }
    }
}

@Composable
private fun PcDetail(graph: AppGraph, actions: PcActions, p: PcProfile, state: ConnState, snackbar: SnackbarHostState, onRemoved: () -> Unit) {
    val scope = rememberCoroutineScope()
    var manual by rememberSaveable(p.pcId) { mutableStateOf(p.manualHost.orEmpty()) }
    var confirmRemove by remember { mutableStateOf(false) }
    val c = (state as? ConnState.Connected)?.takeIf { it.profile.pcId == p.pcId }
    val why = when (state) {
        is ConnState.Offline -> state.reason.takeIf { state.profile.pcId == p.pcId }
        is ConnState.Rejected -> state.reason.takeIf { state.profile.pcId == p.pcId }
        is ConnState.Connecting -> state.detail.takeIf { state.profile.pcId == p.pcId }
        else -> null
    }

    SectionHeader("Bağlantı")
    FlatCard(Modifier.fillMaxWidth()) {
        ListRow(BrandIconData.network, "Durum", c?.let { "${Fmt.transport(it.transport)} · ${it.conn.endpoint.host}:${p.port}" } ?: why ?: "Bağlı değil")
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
    WakeSettingsCard(graph, actions, p, snackbar)
    if (confirmRemove) AlertDialog(
        onDismissRequest = { confirmRemove = false },
        title = { Text("${p.pcName} kaldırılsın mı?") },
        text = { Text("Bu telefon PC'yi unutur. Tekrar kullanmak için yeniden QR ile eşleştirmeniz gerekir. PC tarafındaki kaydı PC'de Cihazlar'dan kaldırabilirsiniz.") },
        confirmButton = { Button(onClick = { confirmRemove = false; onRemoved(); graph.scope.launch { graph.profiles.remove(p.pcId); graph.layouts.forget(p.pcId) } }) { Text("Kaldır") } },
        dismissButton = { TextButton(onClick = { confirmRemove = false }) { Text("Vazgeç") } },
    )
}

@Composable
private fun LookSettings(graph: AppGraph) {
    val scope = rememberCoroutineScope()
    val theme by graph.settings.theme.collectAsState(initial = "system")
    val palette by graph.settings.palette.collectAsState(initial = "brand")

    Column(Modifier.fillMaxWidth()) {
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
    }
}

@Composable
private fun NotifySettings(graph: AppGraph) {
    val scope = rememberCoroutineScope()
    val context = LocalContext.current
    val monitor by graph.settings.monitor.collectAsState(initial = false)
    val mediaPanel by graph.settings.mediaPanel.collectAsState(initial = false)
    val notifPerm = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { }

    Column(Modifier.fillMaxWidth()) {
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
    }
}
