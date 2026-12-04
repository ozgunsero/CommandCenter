package com.seroteknoloji.commandcenter.ui.screens

import android.Manifest
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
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
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.toggleable
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.notify.MonitorService
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.transfer.TransferItem
import com.seroteknoloji.commandcenter.transfer.TransferStatus
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.EmptyState
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.InfoBanner
import com.seroteknoloji.commandcenter.ui.components.ListRow
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.components.StatusPill
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import kotlinx.coroutines.launch

// ── Gönder ────────────────────────────────────────────────────────────
@Composable
fun SendTab(graph: AppGraph, state: ConnState, snackbar: SnackbarHostState) {
    val scope = rememberCoroutineScope()
    val items by graph.transfers.items.collectAsState(initial = emptyList())
    val profiles by graph.profiles.profiles.collectAsState(initial = emptyList())
    val active by graph.profiles.activePcId.collectAsState(initial = null)
    val target = profiles.firstOrNull { it.pcId == active } ?: profiles.firstOrNull()
    val connected = state as? ConnState.Connected

    fun enqueue(uris: List<android.net.Uri>, source: String) {
        val pc = target ?: return
        if (uris.isEmpty()) return
        scope.launch {
            val n = graph.transfers.enqueue(uris, pc.pcId, source)
            snackbar.showSnackbar("$n dosya kuyruğa eklendi")
        }
    }
    val media = rememberLauncherForActivityResult(ActivityResultContracts.PickMultipleVisualMedia(50)) { enqueue(it, "gallery") }
    val docs = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { enqueue(it, "other") }

    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        item {
            if (connected != null && Scopes.FILES_WRITE !in connected.scopes)
                InfoBanner("warn", "Dosya gönderme izni yok", "PC'de Cihazlar → İzinler'den 'PC'ye dosya gönderme'yi açın.")
            else if (connected == null)
                InfoBanner("active", "Kuyruğa ekleyebilirsiniz", "PC'ye bağlanınca gönderim otomatik başlar ve kesilirse kaldığı yerden devam eder.")
        }
        item {
            Row(Modifier.fillMaxWidth().padding(top = 4.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                Button(onClick = { media.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageAndVideo)) },
                    modifier = Modifier.weight(1f).heightIn(min = 56.dp), enabled = target != null) {
                    BrandIcon(BrandIconData.photo, size = 20.dp, tint = MaterialTheme.colorScheme.onPrimary); Spacer(Modifier.width(8.dp)); Text("Fotoğraf / video")
                }
                FilledTonalButton(onClick = { docs.launch(arrayOf("*/*")) }, modifier = Modifier.weight(1f).heightIn(min = 56.dp), enabled = target != null) {
                    BrandIcon(BrandIconData.folder, size = 20.dp); Spacer(Modifier.width(8.dp)); Text("Dosya")
                }
            }
        }
        item {
            Text("Hedef: ${target?.pcName ?: "—"} · fotoğraflar ve videolar PC'de çekim tarihine göre klasörlenir. Galeriden 'Paylaş → PC'ye gönder' de kullanılabilir.",
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        item { ClipboardCard(graph, connected, snackbar) }
        item {
            SectionHeader("Kuyruk") {
                if (items.any { it.status == TransferStatus.DONE || it.status == TransferStatus.CANCELLED })
                    TextButton(onClick = { scope.launch { graph.transfers.clearFinished() } }) { Text("Bitenleri temizle") }
            }
        }
        if (items.isEmpty()) item { EmptyState(BrandIconData.transfer, "Kuyruk boş", "Seçtiğiniz dosyalar burada ilerlemesiyle görünür.") }
        items(items.sortedByDescending { it.createdAt }, key = { it.id }) { t -> TransferRow(t, profiles,
            onRetry = { scope.launch { graph.transfers.retry(t.id) } },
            onCancel = { scope.launch { graph.transfers.cancel(t.id) } }) }
    }
}

@Composable
private fun TransferRow(t: TransferItem, profiles: List<PcProfile>, onRetry: () -> Unit, onCancel: () -> Unit) {
    val pc = profiles.firstOrNull { it.pcId == t.pcId }?.pcName ?: "?"
    val (role, label) = when (t.status) {
        TransferStatus.QUEUED -> "neutral" to "Bekliyor"
        TransferStatus.SENDING -> "active" to "%${(t.progress * 100).toInt()}"
        TransferStatus.DONE -> "ok" to "Gönderildi"
        TransferStatus.FAILED -> "warn" to "Hata"
        TransferStatus.CANCELLED -> "neutral" to "İptal"
    }
    FlatCard(Modifier.fillMaxWidth()) {
        ListRow(if (t.category == "image" || t.category == "video") BrandIconData.photo else BrandIconData.folder, t.name,
            when (t.status) {
                TransferStatus.DONE -> "$pc · ${t.savedName ?: ""}"
                else -> "$pc · ${Fmt.bytes(t.sent)} / ${Fmt.bytes(t.size)}" + (t.error?.let { " · $it" } ?: "")
            }) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                StatusPill(role, label)
                when (t.status) {
                    TransferStatus.FAILED, TransferStatus.CANCELLED -> IconButton(onClick = onRetry) { Icon(Icons.Filled.Refresh, "Yeniden dene: ${t.name}") }
                    TransferStatus.QUEUED, TransferStatus.SENDING -> IconButton(onClick = onCancel) { Icon(Icons.Filled.Close, "İptal: ${t.name}") }
                    else -> {}
                }
            }
        }
        if (t.status == TransferStatus.SENDING) LinearProgressIndicator(progress = { t.progress }, modifier = Modifier.fillMaxWidth())
    }
}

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
