package com.seroteknoloji.commandcenter.ui.widgets

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.VolumeUp
import androidx.compose.material.icons.filled.CallEnd
import androidx.compose.material.icons.filled.ClearAll
import androidx.compose.material.icons.filled.ExpandLess
import androidx.compose.material.icons.filled.ExpandMore
import androidx.compose.material.icons.filled.Group
import androidx.compose.material.icons.filled.Headset
import androidx.compose.material.icons.filled.HeadsetOff
import androidx.compose.material.icons.filled.Menu
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.MicOff
import androidx.compose.material.icons.filled.Notifications
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.material.icons.filled.Tag
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.protocol.BluetoothSet
import com.seroteknoloji.commandcenter.protocol.BluetoothState
import com.seroteknoloji.commandcenter.protocol.DiscordAct
import com.seroteknoloji.commandcenter.protocol.DiscordChannel
import com.seroteknoloji.commandcenter.protocol.DiscordChat
import com.seroteknoloji.commandcenter.protocol.DiscordGet
import com.seroteknoloji.commandcenter.protocol.DiscordMessage
import com.seroteknoloji.commandcenter.protocol.DiscordNote
import com.seroteknoloji.commandcenter.protocol.DiscordServer
import com.seroteknoloji.commandcenter.protocol.DiscordState
import com.seroteknoloji.commandcenter.protocol.DiscordVoice
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.QuotaGet
import com.seroteknoloji.commandcenter.protocol.QuotaLimit
import com.seroteknoloji.commandcenter.protocol.QuotaProvider
import com.seroteknoloji.commandcenter.protocol.QuotaState
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.shell.MenuSheetHeader
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale
import kotlin.math.roundToInt
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** Bluetooth, Discord ve AI kotaları. */
val ServiceWidgets: List<WidgetDef> = listOf(
    WidgetDef("bluetooth", "Bluetooth", "PC'nin Bluetooth'unu açar ve kapatır, bağlı aygıtları gösterir.", BrandIconData.bluetooth, WidgetCategory.Control,
        CellSize(2, 2), scope = Scopes.PC_MANAGE, cap = "bluetooth") { BluetoothWidget() },
    WidgetDef("discord", "Discord", "Ses kanalı ve oradakiler, sessize alma, kanala katılma ve son bildirimler.", BrandIconData.discord, WidgetCategory.Services,
        CellSize(4, 4), scope = Scopes.DISCORD_USE, cap = "discord") { DiscordWidget() },
    WidgetDef("discord-bar", "Discord'da bulunduğunuz kanal", "Bulunduğunuz ses kanalı; mikrofonu ve sesi kapatma, ayrılma.", BrandIconData.discordChannel, WidgetCategory.Services,
        CellSize(4, 2), scope = Scopes.DISCORD_USE, cap = "discord") { DiscordBarWidget() },
    WidgetDef("discord-chat", "Discord hızlı bakış", "Ses kanalınızın ya da seçtiğiniz yazı kanalının son iletileri.", BrandIconData.discordChat, WidgetCategory.Services,
        CellSize(4, 3), scope = Scopes.DISCORD_USE, cap = "discord") { DiscordChatWidget() },
    WidgetDef("discord-pings", "Discord bildirim şeridi", "Son özel iletiler ve bahsetmeler arasında döner.", BrandIconData.discordBell, WidgetCategory.Services,
        CellSize(3, 2), scope = Scopes.DISCORD_USE, cap = "discord") { DiscordPingsWidget() },
    WidgetDef("quota", "AI kotaları", "Claude, Codex ve Antigravity'nin kullanım sınırları.", BrandIconData.quota, WidgetCategory.Services,
        CellSize(3, 2), scope = Scopes.TELEMETRY_READ, cap = "quota", options = listOf(WidgetOption("provider", "Hangisi", "all",
            listOf("all" to "Hepsi", "claude" to "Claude", "codex" to "Codex", "antigravity" to "Antigravity")))) { QuotaWidget() },
)

// ── Bluetooth ─────────────────────────────────────────────────────────
@Composable
private fun WidgetScope.BluetoothWidget() {
    val feed = graph.shared("bluetooth") { PcFeed(it, 5_000) { c -> c.conn.request<Empty, BluetoothState>(Ops.BLUETOOTH_GET, Empty) } }
    var asking by rememberSaveable { mutableStateOf(false) }
    var target by remember { mutableStateOf<Boolean?>(null) }   // istek sürerken gidilen durum
    fun set(on: Boolean) {
        val conn = connected?.conn ?: return
        if (target != null) return
        target = on
        act { try { feed.set(conn.request<BluetoothSet, BluetoothState>(Ops.BLUETOOTH_SET, BluetoothSet(on))) } finally { target = null } }
    }
    FeedContent(feed) { b ->
        if (!b.available) { WidgetMessage(def.icon, def.title, b.message ?: "Bu PC'de Bluetooth yok."); return@FeedContent }
        val text = when (target) { true -> "Açılıyor…"; false -> "Kapatılıyor…"; null -> if (b.on) "Açık" else "Kapalı" }
        val devices = if (!b.on) null else if (b.devices.isEmpty()) "Bağlı aygıt yok" else b.devices.joinToString(", ")
        val toggle = { if (b.on) asking = true else set(true) }
        BoxWithConstraints(Modifier.fillMaxSize()) {
            val scale = LocalDensity.current.fontScale
            val wide = maxWidth / scale >= 150.dp
            val withIcon = maxWidth / scale >= 190.dp
            val tall = maxHeight / scale >= 90.dp
            val deviceLines = if (maxHeight / scale >= 130.dp) 3 else 1
            WidgetCard(Modifier.spoken(listOfNotNull("Bluetooth", text, devices).joinToString(", "), if (b.on) "Bluetooth'u kapat" else "Bluetooth'u aç", toggle),
                onClick = toggle, padding = if (wide) 12.dp else 8.dp) {
                Column(Modifier.fillMaxSize(), Arrangement.Center) {
                    Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
                        if (withIcon) BrandIcon(def.icon, size = 24.dp)
                        Column(Modifier.weight(1f)) {
                            Text(def.title, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                            if (wide || tall) Text(text, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
                        }
                        if (wide) Switch(target ?: b.on, onCheckedChange = null, enabled = target == null)
                    }
                    if (!wide) Switch(target ?: b.on, onCheckedChange = null, enabled = target == null, modifier = Modifier.padding(top = 4.dp))
                    if (devices != null && wide && tall) Text(devices, Modifier.padding(top = 4.dp), style = MaterialTheme.typography.bodySmall,
                        maxLines = deviceLines, overflow = TextOverflow.Ellipsis)
                }
            }
        }
        if (asking) AlertDialog(
            onDismissRequest = { asking = false },
            title = { Text("Bluetooth kapatılsın mı?") },
            text = {
                Text(if (b.devices.isEmpty()) "PC'nin Bluetooth'u kapanacak. Bluetooth klavye ve fare çalışmaz; telefondan yeniden açabilirsiniz."
                else "Şunların bağlantısı kesilecek: ${b.devices.joinToString(", ")}. Telefondan yeniden açabilirsiniz.")
            },
            confirmButton = { Button({ asking = false; set(false) }) { Text("Kapat") } },
            dismissButton = { TextButton({ asking = false }) { Text("Vazgeç") } },
        )
    }
}

// ── Discord ───────────────────────────────────────────────────────────
private fun discordFeed(graph: AppGraph, channels: Boolean = false, chat: Boolean = false): PcFeed<DiscordState> =
    graph.shared("discord:$channels:$chat") { PcFeed(it, 2_000) { c -> c.conn.request<DiscordGet, DiscordState>(Ops.DISCORD_GET, DiscordGet(channels, chat)) } }

/** Discord hazır değilse nedeni ve ne yapılacağı; hazırsa içerik. */
@Composable
private fun WidgetScope.DiscordContent(feed: PcFeed<DiscordState>, content: @Composable (DiscordState) -> Unit) = FeedContent(feed) { d ->
    if (d.status == "ready") content(d)
    else WidgetMessage(def.icon, if (def.title.length > 20) "Discord" else def.title, when (d.status) {
        "off" -> "PC'de Ayarlar → Hizmetler'den Discord'u bağlayın."
        "waiting" -> "PC'de Discord'da açılan pencerede izin verin."
        "refused" -> "${d.message.orEmpty()} PC'de Ayarlar → Hizmetler'e bakın."
        else -> d.message ?: "Discord'a bağlanılamadı."
    })
}

private fun WidgetScope.discord(feed: PcFeed<DiscordState>, action: String, on: Boolean? = null, channel: String? = null) {
    val conn = connected?.conn ?: return
    act { try { conn.request<DiscordAct, DiscordState>(Ops.DISCORD_ACT, DiscordAct(action, on, channel)) } finally { feed.refresh() } }
}

@Composable
private fun RoundAction(icon: ImageVector, label: String, alarm: Boolean, onClick: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    FilledTonalIconButton(onClick, Modifier.size(48.dp), colors = if (alarm) IconButtonDefaults.filledTonalIconButtonColors(cs.errorContainer, cs.onErrorContainer) else IconButtonDefaults.filledTonalIconButtonColors()) {
        Icon(icon, label)
    }
}

@Composable
private fun WidgetScope.VoiceButtons(d: DiscordState, feed: PcFeed<DiscordState>) = Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
    val silent = d.muted || d.deafened
    // Ses kapalıyken Discord mikrofonu da kapatır; mikrofonu açmak sesi de açar.
    RoundAction(if (silent) Icons.Filled.MicOff else Icons.Filled.Mic, if (silent) "Mikrofon kapalı. Aç" else "Mikrofonu kapat", silent) {
        if (d.deafened) discord(feed, "deafen", false) else discord(feed, "mute", !d.muted)
    }
    RoundAction(if (d.deafened) Icons.Filled.HeadsetOff else Icons.Filled.Headset, if (d.deafened) "Ses kapalı. Aç" else "Sesi kapat", d.deafened) { discord(feed, "deafen", !d.deafened) }
    if (d.voice != null) RoundAction(Icons.Filled.CallEnd, "Kanaldan ayrıl", false) { discord(feed, "leave") }
}

private fun placeOf(v: DiscordVoice) = listOfNotNull(v.server, "${v.members.size} kişi").joinToString(" · ")

@Composable
private fun VoiceText(v: DiscordVoice?, modifier: Modifier = Modifier) = Column(modifier) {
    Text(v?.name ?: "Ses kanalında değilsiniz", style = if (v == null) MaterialTheme.typography.titleSmall else MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
    if (v != null) Text(placeOf(v), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
}

@Composable
private fun WidgetScope.DiscordBarWidget() {
    val feed = discordFeed(graph)
    DiscordContent(feed) { d ->
        BoxWithConstraints(Modifier.fillMaxSize()) {
            val scale = LocalDensity.current.fontScale
            val beside = maxWidth / scale >= 300.dp
            val showNames = maxHeight / scale >= if (beside) 110.dp else 150.dp
            val names = d.voice?.members?.joinToString(", ") { it.name }.orEmpty()
            WidgetCard(padding = if (maxHeight < 120.dp) 8.dp else 12.dp) {
                Column(Modifier.fillMaxSize(), Arrangement.spacedBy(4.dp, Alignment.CenterVertically)) {
                    if (beside) Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) { VoiceText(d.voice, Modifier.weight(1f)); VoiceButtons(d, feed) }
                    else { VoiceText(d.voice); VoiceButtons(d, feed) }
                    if (names.isNotEmpty() && showNames)
                        Text(names, style = MaterialTheme.typography.bodySmall, maxLines = 2, overflow = TextOverflow.Ellipsis)
                }
            }
        }
    }
}

@Composable
private fun Group(text: String) = Text(text, Modifier.padding(start = 12.dp, top = 12.dp, bottom = 4.dp).semantics { heading() }, style = MaterialTheme.typography.labelLarge,
    color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)

@Composable
private fun WidgetScope.DiscordWidget() {
    val feed = discordFeed(graph, channels = true)
    var reading by rememberSaveable { mutableStateOf<String?>(null) }
    val scope = rememberCoroutineScope()
    DiscordContent(feed) { d ->
        WidgetCard(title = "Discord", icon = def.icon, trailing = {
            Text(d.user.orEmpty(), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }) {
            BoxWithConstraints(Modifier.padding(vertical = 8.dp)) {
                if (maxWidth / LocalDensity.current.fontScale >= 280.dp) Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) { VoiceText(d.voice, Modifier.weight(1f)); VoiceButtons(d, feed) }
                else Column(verticalArrangement = Arrangement.spacedBy(4.dp)) { VoiceText(d.voice); VoiceButtons(d, feed) }
            }
            HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
            val list = rememberLazyListState()
            LazyColumn(Modifier.fillMaxWidth().weight(1f).scrollThumb(list).padding(top = 8.dp), list, verticalArrangement = Arrangement.spacedBy(8.dp)) {
                val servers = d.servers
                if (servers == null) item(key = "wait") { Text("Sunucular alınıyor…", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                itemsIndexed(servers.orEmpty(), key = { _, s -> "s" + s.id }) { i, s ->
                    // Açılan sunucu en üste gelir; kısa widget'ta da kanalları hemen görünür.
                    ServerSection(s, here = d.voice?.id, onOpen = { scope.launch { list.animateScrollToItem(i) } }, onVoice = { discord(feed, "join", channel = it.id) }, onText = { reading = it.id; discord(feed, "chat", channel = it.id) })
                }
                val members = d.voice?.members.orEmpty()
                if (members.isNotEmpty()) item(key = "m") {
                    Section(Icons.Filled.Group, "Kanaldakiler", "${members.size} kişi", openAtFirst = true) {
                        members.forEach { m ->
                            Row(Modifier.fillMaxWidth().heightIn(min = 36.dp).padding(start = 12.dp, end = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                                Text(m.name, Modifier.weight(1f), style = MaterialTheme.typography.bodyMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                if (m.deafened) Icon(Icons.Filled.HeadsetOff, "sesi kapalı", Modifier.size(18.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant)
                                else if (m.muted) Icon(Icons.Filled.MicOff, "mikrofonu kapalı", Modifier.size(18.dp), tint = MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                        }
                    }
                }
                val notes = d.notes.orEmpty()
                if (notes.isNotEmpty()) item(key = "n") {
                    Section(Icons.Filled.Notifications, "Bildirimler", "${notes.size} yeni", openAtFirst = true) {
                        notes.forEach { NoteText(it, 2, Modifier.padding(start = 12.dp, top = 8.dp, end = 8.dp)) }
                        TextButton({ discord(feed, "clear") }, Modifier.heightIn(min = 48.dp)) { Text("Bildirimleri temizle") }
                    }
                }
            }
        }
    }
    reading?.let { id -> ChatSheet(id) { reading = null } }
}

/** Açılır başlık: dokununca altındakiler görünür. */
@Composable
private fun Section(glyph: ImageVector, title: String, note: String, openAtFirst: Boolean = false, onOpen: () -> Unit = {}, content: @Composable ColumnScope.() -> Unit) {
    var open by rememberSaveable { mutableStateOf(openAtFirst) }
    val cs = MaterialTheme.colorScheme
    Column(Modifier.fillMaxWidth()) {
        Surface(shape = RoundedCornerShape(8.dp), color = cs.surfaceContainerHighest) {
            Row(Modifier.fillMaxWidth().clickable(onClickLabel = if (open) "Kapat" else "Aç", role = Role.Button) { open = !open; if (open) onOpen() }.heightIn(min = 48.dp).padding(horizontal = 12.dp, vertical = 4.dp)
                .semantics(mergeDescendants = true) { heading(); stateDescription = if (open) "açık" else "kapalı" }, verticalAlignment = Alignment.CenterVertically) {
                Icon(glyph, null, Modifier.size(22.dp), tint = cs.primary); Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(title, style = MaterialTheme.typography.titleSmall, color = cs.onSurface, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Text(note, style = MaterialTheme.typography.bodySmall, color = cs.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                Icon(if (open) Icons.Filled.ExpandLess else Icons.Filled.ExpandMore, null, tint = cs.onSurfaceVariant)
            }
        }
        if (open) content()
    }
}

/** Bir sunucu: başlığın altında metin ve ses kanalları. [here] bulunulan ses kanalı, [chosen] iletileri gösterilen kanal; [onVoice] yoksa ses kanalları listelenmez. */
@Composable
private fun ServerSection(s: DiscordServer, here: String? = null, chosen: String? = null, openAtFirst: Boolean = false, onOpen: () -> Unit = {}, onVoice: ((DiscordChannel) -> Unit)? = null, onText: (DiscordChannel) -> Unit) {
    val current = s.voice.firstOrNull { it.id == here }
    val count = listOfNotNull(s.text.size.takeIf { it > 0 }?.let { "$it metin" }, s.voice.size.takeIf { it > 0 && onVoice != null }?.let { "$it ses" }).joinToString(" · ")
    Section(Icons.Filled.Menu, s.name, current?.let { "${it.name} kanalındasınız" } ?: count.ifEmpty { "Kanal yok" }, openAtFirst, onOpen) {
        if (s.text.isNotEmpty()) Group("Metin kanalları")
        s.text.forEach { c -> ChannelRow(Icons.Filled.Tag, c.name, "İletilerini göster", if (c.id == chosen) "Seçili" else null) { onText(c) } }
        if (onVoice != null && s.voice.isNotEmpty()) {
            Group("Ses kanalları")
            s.voice.forEach { c -> ChannelRow(Icons.AutoMirrored.Filled.VolumeUp, c.name, "Kanala katıl", if (c.id == here) "Buradasınız" else null, enabled = c.id != here) { onVoice(c) } }
        }
    }
}

@Composable
private fun ChannelRow(glyph: ImageVector, name: String, action: String, mark: String?, enabled: Boolean = true, onClick: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    Surface(shape = RoundedCornerShape(8.dp), color = if (mark != null) cs.secondaryContainer else Color.Transparent, contentColor = if (mark != null) cs.onSecondaryContainer else cs.onSurface) {
        Row(Modifier.fillMaxWidth().clickable(enabled, onClickLabel = action, role = Role.Button, onClick = onClick).heightIn(min = 48.dp).padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            Icon(glyph, null, Modifier.size(20.dp), tint = if (mark != null) cs.onSecondaryContainer else cs.onSurfaceVariant); Spacer(Modifier.width(12.dp))
            Text(name, Modifier.weight(1f), style = MaterialTheme.typography.bodyLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (mark != null) Text(mark, style = MaterialTheme.typography.labelMedium)
        }
    }
}

/** Widget'ta dokunulan metin kanalının son iletileri. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun WidgetScope.ChatSheet(channel: String, onClose: () -> Unit) {
    val sheet = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val scope = rememberCoroutineScope()
    val c = discordFeed(graph, chat = true).observe().value?.chat?.takeIf { it.channel == channel }
    ModalBottomSheet(onDismissRequest = onClose, sheetState = sheet, sheetMaxWidth = 720.dp, dragHandle = null) {
        MenuSheetHeader(listOfNotNull(c?.name?.let { "# $it" }, c?.server).joinToString(" · ").ifEmpty { "Kanal" }, "İletileri kapat", onClose = { scope.launch { sheet.hide(); onClose() } })
        Column(Modifier.fillMaxWidth().fillMaxHeight(0.7f).padding(start = 16.dp, end = 16.dp, bottom = 16.dp)) { Messages(c) }
    }
}

@Composable
private fun NoteText(n: DiscordNote, lines: Int, modifier: Modifier = Modifier) = Column(modifier) {
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(n.title, Modifier.weight(1f), style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
        Text(Fmt.ago(n.ts), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
    }
    Text(n.body, style = MaterialTheme.typography.bodyMedium, maxLines = lines, overflow = TextOverflow.Ellipsis)
}

private const val PingMs = 6_000L

@Composable
private fun WidgetScope.DiscordPingsWidget() {
    val feed = discordFeed(graph)
    DiscordContent(feed) { d ->
        val notes = d.notes.orEmpty()
        if (notes.isEmpty()) { WidgetMessage(def.icon, "Discord", "Yeni bildirim yok."); return@DiscordContent }
        var at by remember { mutableIntStateOf(0) }
        val i = at % notes.size
        // Yeni bildirim gelince baştan gösterilir; "Sonraki" sayacı da yeniden başlatır.
        LaunchedEffect(notes.first().id) { at = 0 }
        LaunchedEffect(at, notes.size) { if (notes.size > 1) { delay(PingMs); at = (at + 1) % notes.size } }
        BoxWithConstraints(Modifier.fillMaxSize()) {
            val lines = ((maxHeight / LocalDensity.current.fontScale - 48.dp) / 20.dp).toInt().coerceIn(1, 6)
            val showIcon = maxWidth >= 300.dp
            WidgetCard(padding = 8.dp) {
                Row(Modifier.fillMaxSize(), verticalAlignment = Alignment.CenterVertically) {
                    if (showIcon) { BrandIcon(def.icon, Modifier.padding(horizontal = 4.dp), size = 24.dp); Spacer(Modifier.width(8.dp)) }
                    NoteText(notes[i], lines, Modifier.weight(1f))
                    if (notes.size > 1) IconButton({ at = (at + 1) % notes.size }) { Icon(Icons.Filled.SkipNext, "Sonraki bildirim, ${i + 1} / ${notes.size}") }
                    IconButton({ discord(feed, "clear") }) { Icon(Icons.Filled.ClearAll, "Bildirimleri temizle") }
                }
            }
        }
    }
}

private val HourMinute = DateTimeFormatter.ofPattern("HH:mm", Locale.forLanguageTag("tr-TR"))
private val DayTime = DateTimeFormatter.ofPattern("d MMM HH:mm", Locale.forLanguageTag("tr-TR"))

internal fun messageTime(ms: Long, today: LocalDate = LocalDate.now(), zone: ZoneId = ZoneId.systemDefault()): String =
    Instant.ofEpochMilli(ms).atZone(zone).let { (if (it.toLocalDate() == today) HourMinute else DayTime).format(it) }

@Composable
private fun WidgetScope.DiscordChatWidget() {
    val feed = discordFeed(graph, chat = true)
    var choosing by rememberSaveable { mutableStateOf(false) }
    DiscordContent(feed) { d ->
        val c = d.chat
        WidgetCard {
            Row(Modifier.fillMaxWidth().heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically) {
                BrandIcon(def.icon, size = 22.dp); Spacer(Modifier.width(8.dp))
                Column(Modifier.weight(1f)) {
                    Text(c?.name?.let { if (c.followsVoice) it else "# $it" } ?: "Discord", style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    if (c?.server != null) Text(c.server, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
                IconButton({ choosing = true }) { Icon(Icons.Filled.Menu, "Kanal seç") }
            }
            Messages(c)
        }
    }
    if (choosing) ChannelSheet(onClose = { choosing = false }) { id -> discord(feed, "chat", channel = id) }
}

/** En yeni ileti altta. null: henüz gelmedi. */
@Composable
private fun ColumnScope.Messages(c: DiscordChat?) {
    val list = rememberLazyListState()
    SideEffect { if (!list.canScrollBackward) list.requestScrollToItem(0) }   // en alttayken yeni ileti görünür kalsın
    if (c == null || c.messages.isEmpty()) Column(Modifier.fillMaxWidth().weight(1f), Arrangement.Center) {
        Text(c?.message ?: if (c == null) "İletiler alınıyor…" else "Bu kanalda ileti yok.", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
    } else LazyColumn(Modifier.fillMaxWidth().weight(1f), list, reverseLayout = true, verticalArrangement = Arrangement.spacedBy(8.dp)) {
        items(c.messages.asReversed(), key = { it.id }) { MessageText(it) }
    }
}

@Composable
private fun MessageText(m: DiscordMessage) = Column {
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Text(m.author, Modifier.weight(1f, fill = false), style = MaterialTheme.typography.labelLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
        Text(messageTime(m.ts), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
    }
    val files = if (m.attachments > 0) "${m.attachments} ek dosya" else ""
    Text(listOf(m.text, files).filter { it.isNotEmpty() }.joinToString("\n"), style = MaterialTheme.typography.bodyMedium)
}

/** Hangi kanalın iletileri gösterilecek: bulunulan ses kanalı ya da bir yazı kanalı. Seçim bu PC'nin bütün telefonları için ortaktır. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun WidgetScope.ChannelSheet(onClose: () -> Unit, onPick: (String?) -> Unit) {
    val sheet = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val scope = rememberCoroutineScope()
    val d = discordFeed(graph, channels = true).observe().value
    val chosen = discordFeed(graph, chat = true).observe().value?.chat
    fun close(then: () -> Unit = {}) { scope.launch { sheet.hide(); onClose(); then() } }
    ModalBottomSheet(onDismissRequest = onClose, sheetState = sheet, sheetMaxWidth = 720.dp, dragHandle = null) {
        MenuSheetHeader("Hangi kanal?", "Kanal seçimini kapat", onClose = { close() })
        LazyColumn(Modifier.fillMaxWidth().padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(8.dp), contentPadding = PaddingValues(bottom = 16.dp)) {
            item(key = "voice") { ChannelRow(Icons.AutoMirrored.Filled.VolumeUp, "Bulunduğum ses kanalı", "İletilerini göster", if (chosen?.followsVoice == true) "Seçili" else null) { close { onPick(null) } } }
            val picked = chosen?.channel?.takeIf { !chosen.followsVoice }
            items(d?.servers.orEmpty().filter { it.text.isNotEmpty() }, key = { "s" + it.id }) { s ->
                ServerSection(s, chosen = picked, openAtFirst = s.text.any { it.id == picked }) { close { onPick(it.id) } }
            }
            if (d?.servers.isNullOrEmpty()) item(key = "none") { Text("Kanal listesi alınıyor…", Modifier.padding(vertical = 16.dp), style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant) }
        }
    }
}

// ── AI kotaları ───────────────────────────────────────────────────────
/** Sınırın yenilenmesine kalan süre. */
internal fun resetText(l: QuotaLimit, now: Long = System.currentTimeMillis()): String? {
    val at = l.resetsAt ?: return l.resetText?.let { "Yenilenme: ${it.substringBefore(" (")}" }   // saat dilimi gereksiz
    val minutes = (at - now + 59_999) / 60_000
    return when {
        minutes <= 0 -> "Yenileniyor"
        minutes < 60 -> "$minutes dk sonra yenilenir"
        minutes < 48 * 60 -> "${(minutes / 60.0).roundToInt()} sa sonra yenilenir"
        else -> "${(minutes / 1440.0).roundToInt()} gün sonra yenilenir"
    }
}

private fun providerIcon(p: QuotaProvider) = when (p.id) {
    "claude" -> BrandIconData.claude
    "codex" -> BrandIconData.codex
    "antigravity" -> BrandIconData.antigravity
    else -> BrandIconData.quota
}

@Composable
private fun WidgetScope.QuotaWidget() {
    val provider = option("provider").takeIf { it != "all" }
    val feed = graph.shared("quota:$provider") { PcFeed(it, 5_000) { c -> c.conn.request<QuotaGet, QuotaState>(Ops.QUOTA_GET, QuotaGet(provider)) } }
    FeedContent(feed) { q ->
        val refresh: () -> Unit = {
            connected?.conn?.let { conn -> act("Kotalar yenileniyor") { feed.set(conn.request<QuotaGet, QuotaState>(Ops.QUOTA_GET, QuotaGet(provider, refresh = true))) } }
        }
        val one = q.providers.singleOrNull()
        if (one != null && one.limits.isEmpty()) {
            WidgetMessage(providerIcon(one), one.name, when (one.status) { "loading" -> "Okunuyor…"; "missing" -> "Kurulu değil"; else -> one.message ?: "Okunamadı." }, onClick = refresh)
            return@FeedContent
        }
        WidgetCard(title = one?.name ?: def.title, icon = one?.let(::providerIcon) ?: def.icon, onClick = refresh, trailing = {
            Text(one?.plan ?: "kullanılan", style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
        }) {
            val scroll = rememberScrollState()
            Column(Modifier.fillMaxWidth().weight(1f).scrollThumb(scroll).verticalScroll(scroll).padding(top = 8.dp), Arrangement.spacedBy(12.dp)) {
                q.providers.forEach { ProviderBlock(it, named = one == null) }
            }
        }
    }
}

@Composable
private fun ProviderBlock(p: QuotaProvider, named: Boolean) = Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
    val type = MaterialTheme.typography
    val soft = MaterialTheme.colorScheme.onSurfaceVariant
    if (named) Row(Modifier, Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
        BrandIcon(providerIcon(p), size = 20.dp)
        Text(listOfNotNull(p.name, p.plan).joinToString(" · "), Modifier.semantics { heading() }, style = type.labelLarge)
    }
    if (p.limits.isEmpty()) Text(if (p.status == "loading") "Okunuyor…" else p.message ?: "Okunamadı.", style = type.bodySmall, color = soft)
    p.limits.forEach { l ->
        val reset = resetText(l)
        val full = l.usedPct >= 100
        val color = when { l.usedPct >= 95 -> LocalStatus.current.forRole("critical"); l.usedPct >= 80 -> LocalStatus.current.forRole("warn"); else -> MaterialTheme.colorScheme.primary }
        Column(Modifier.spoken(listOfNotNull(p.name, l.label, "yüzde ${l.usedPct.roundToInt()} kullanıldı", reset).joinToString(", "))) {
            Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(8.dp)) {
                Text(l.label, Modifier.weight(1f), style = type.bodyMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                Text(if (full) "Doldu" else "%${l.usedPct.roundToInt()}", style = type.bodyMedium.merge(NumberStyle), maxLines = 1)
            }
            LinearProgressIndicator({ (l.usedPct / 100).toFloat().coerceIn(0f, 1f) }, Modifier.fillMaxWidth().padding(vertical = 3.dp).height(6.dp), color = color, drawStopIndicator = {})
            if (reset != null) Text(reset, style = type.bodySmall, color = soft, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
    // Yeni okuma başarısız: değerler eski, bunu söyle.
    if (p.limits.isNotEmpty() && p.message != null) Text("${p.message} Son okuma: ${Fmt.ago(p.updatedAt)}.", style = type.bodySmall, color = soft)
}
