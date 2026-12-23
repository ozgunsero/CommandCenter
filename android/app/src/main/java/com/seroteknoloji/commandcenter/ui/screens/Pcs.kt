package com.seroteknoloji.commandcenter.ui.screens

import android.Manifest
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.ScrollState
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.toggleable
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
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.movableContentOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalWindowInfo
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.coerceIn
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.notify.MonitorService
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.CardShape
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.ListRow
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.components.StatusPill
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import kotlinx.coroutines.launch

/** Yan yana iki bölme: yatay telefon, tablet. */
fun twoPanes(windowWidthDp: Float) = windowWidthDp >= 560f

/** İki bölmeli görünümde PC'lerin altında listelenen bölümler. */
private enum class Section(val title: String, val hint: String, val icon: BrandIconDef) {
    Look("Görünüm", "Renk teması, gündüz / gece", BrandIconData.settings),
    Notify("Bildirimler", "Uyarılar ve medya denetimi", BrandIconData.alert),
    Update("Güncelleme", "Sürüm ve kurulum", BrandIconData.history),
}

/**
 * PC'ler ve ayarlar. Dikeyde her şey tek sütunda; yatayda ve tablette solda liste, sağda seçilenin içeriği. PC ayrıntısı
 * iki yerleşim arasında taşınır (movableContentOf): döndürünce yazılmış ama kaydedilmemiş metin kaybolmaz.
 */
@Composable
fun PcsTab(graph: AppGraph, actions: PcActions, state: ConnState, snackbar: SnackbarHostState, onAddPc: () -> Unit) {
    val profiles by graph.profiles.profiles.collectAsState(initial = emptyList())
    val active by graph.profiles.activePcId.collectAsState(initial = null)
    var selected by rememberSaveable { mutableStateOf<String?>(null) }   // pcId ya da Section adı
    val detail = remember(graph, actions) {
        movableContentOf<PcProfile, ConnState> { p, s -> key(p.pcId) { PcDetail(graph, actions, p, s, snackbar) } }
    }

    // Pencereye bakılır, sayfanın kendi enine değil: o, klavye açılıp ray gizlenince değişir ve yazarken yerleşim değişirdi.
    val window = with(LocalDensity.current) { LocalWindowInfo.current.containerSize.width.toDp() }
    if (twoPanes(window.value)) {
        val section = Section.entries.firstOrNull { it.name == selected }
        val pc = if (section != null) null else profiles.firstOrNull { it.pcId == selected } ?: profiles.firstOrNull { it.pcId == active } ?: profiles.firstOrNull()
        // Seçim açıkça saklanır: dikeye dönünce aynı PC'nin ayrıntısı açık kalır.
        LaunchedEffect(pc?.pcId) { pc?.let { selected = it.pcId } }
        Row(Modifier.fillMaxSize().imePadding()) {
            Column(Modifier.width((window * 0.36f).coerceIn(240.dp, 360.dp)).fillMaxHeight().verticalScroll(rememberScrollState()).padding(horizontal = 12.dp, vertical = 8.dp)) {
                PcList(graph, profiles, active, state, pc?.pcId, onSelect = { selected = it }, onAddPc = onAddPc)
                Spacer(Modifier.height(8.dp))
                Section.entries.forEach { s ->
                    ListRow(s.icon, s.title, s.hint, Modifier.clip(CardShape)
                        .background(if (s == section) MaterialTheme.colorScheme.secondaryContainer else Color.Transparent)
                        .selectable(s == section, role = Role.Tab) { selected = s.name }.padding(horizontal = 12.dp))
                }
            }
            VerticalDivider(color = MaterialTheme.colorScheme.outlineVariant)
            val scroll = remember(section, pc?.pcId) { ScrollState(0) }
            Column(Modifier.weight(1f).fillMaxHeight().verticalScroll(scroll).padding(horizontal = 16.dp, vertical = 8.dp).widthIn(max = 640.dp)) {
                when (section) {
                    Section.Look -> LookSettings(graph)
                    Section.Notify -> NotifySettings(graph)
                    Section.Update -> UpdateCard(graph)
                    null -> pc?.let { detail(it, state) }
                }
            }
        }
    } else Column(Modifier.fillMaxSize().imePadding().verticalScroll(rememberScrollState()).padding(horizontal = 16.dp, vertical = 8.dp)) {
        PcList(graph, profiles, active, state, null, onSelect = { selected = if (selected == it) null else it }, onAddPc = onAddPc)
        profiles.firstOrNull { it.pcId == selected }?.let { detail(it, state) }
        LookSettings(graph)
        NotifySettings(graph)
        UpdateCard(graph)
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
                    Text(p.pcName, style = MaterialTheme.typography.bodyLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    StatusPill(role, label)
                }
                TextButton(onClick = { onSelect(p.pcId) }) { Text(if (highlighted == p.pcId) "Ayrıntılar ›" else "Ayrıntılar") }
            }
        }
    }
}

@Composable
private fun PcDetail(graph: AppGraph, actions: PcActions, p: PcProfile, state: ConnState, snackbar: SnackbarHostState) {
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

    SectionHeader(p.pcName)
    FlatCard(Modifier.fillMaxWidth()) {
        ListRow(BrandIconData.network, "Bağlantı", c?.let { "${Fmt.transport(it.transport)} · ${it.conn.endpoint.host}:${p.port}" } ?: why ?: "Bağlı değil")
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
        confirmButton = { Button(onClick = { confirmRemove = false; scope.launch { graph.profiles.remove(p.pcId) } }) { Text("Kaldır") } },
        dismissButton = { TextButton(onClick = { confirmRemove = false }) { Text("Vazgeç") } },
    )
}

@Composable
private fun LookSettings(graph: AppGraph) {
    val scope = rememberCoroutineScope()
    val theme by graph.settings.theme.collectAsState(initial = "system")
    val palette by graph.settings.palette.collectAsState(initial = "brand")

    SectionHeader("Görünüm")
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
    }
}

@Composable
private fun NotifySettings(graph: AppGraph) {
    val scope = rememberCoroutineScope()
    val context = LocalContext.current
    val monitor by graph.settings.monitor.collectAsState(initial = false)
    val mediaPanel by graph.settings.mediaPanel.collectAsState(initial = false)
    val notifPerm = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { }

    SectionHeader("Bildirimler")
    FlatCard(Modifier.fillMaxWidth()) {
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
