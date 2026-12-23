package com.seroteknoloji.commandcenter.ui.widgets

import android.content.ClipData
import android.content.ClipboardManager
import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.isImeVisible
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.selection.toggleable
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.KeyboardReturn
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Sensors
import androidx.compose.material.icons.filled.SensorsOff
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.IconToggleButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedIconToggleButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.ClipboardChanged
import com.seroteknoloji.commandcenter.protocol.ClipboardContent
import com.seroteknoloji.commandcenter.protocol.ClipboardSet
import com.seroteknoloji.commandcenter.protocol.ClipboardWatch
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.InputText
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.transfer.TransferItem
import com.seroteknoloji.commandcenter.transfer.TransferStatus
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.StatusPill
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.onSubscription
import kotlinx.coroutines.launch

/** Metin, pano, dosya gönderme ve kuyruk. */
val ShareWidgets: List<WidgetDef> = listOf(
    WidgetDef("text", "Metin gönder", "Yazdığınız metni PC panosuna koyar ya da PC'de odaktaki pencereye yazar.",
        BrandIconData.keyboard, WidgetCategory.Share, CellSize(4, 3), scope = Scopes.CLIPBOARD_RW, needsConnection = false) { TextToPc() },
    // Bağlantı kopunca canlı gösterme seçimi unutulmasın diye çevrimdışı durumu widget kendisi çizer.
    WidgetDef("clipboard", "PC panosu", "PC'de kopyalanan metni gösterir ve telefona kopyalar.",
        BrandIconData.clipboard, WidgetCategory.Share, CellSize(3, 2), scope = Scopes.CLIPBOARD_RW, needsConnection = false) { PcClipboard() },
    WidgetDef("files", "Dosya gönder", "Fotoğraf, video ya da dosya seçip PC'ye gönderir.",
        BrandIconData.folder, WidgetCategory.Share, CellSize(3, 2), scope = Scopes.FILES_WRITE, needsConnection = false) { SendFiles() },
    WidgetDef("queue", "Gönderme kuyruğu", "Gönderilen dosyaların ilerlemesini gösterir.",
        BrandIconData.transfer, WidgetCategory.Share, CellSize(3, 2), needsConnection = false) { TransferQueue() },
)

private val ConnState.pcId: String? get() = when (this) {
    is ConnState.Connected -> profile.pcId; is ConnState.Connecting -> profile.pcId; is ConnState.Offline -> profile.pcId
    is ConnState.Rejected -> profile.pcId; is ConnState.Paused -> profile.pcId; ConnState.NoProfile -> null
}

private val TightButton = PaddingValues(horizontal = 4.dp, vertical = 4.dp)

@Composable
private fun ButtonLabel(text: String) = Text(text, textAlign = TextAlign.Center, maxLines = 2, overflow = TextOverflow.Ellipsis)

@Composable
private fun Note(text: String, modifier: Modifier = Modifier, maxLines: Int = 2) =
    Text(text, modifier, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = maxLines, overflow = TextOverflow.Ellipsis)

// ── Metin ─────────────────────────────────────────────────────────────

/** PC'de yazdırılabilecek en uzun metin (PC de aynı sınırı uygular). Panoya kopyalamada bu sınır yoktur. */
private const val MaxTyped = 4096

/** PC başına, yalnızca bellekte: sayfa değişince ve döndürünce kalır; hassas olabileceğinden kayıtlı duruma yazılmaz. */
private class TextDraft {
    var text by mutableStateOf("")
    var enter by mutableStateOf(false)
}

/**
 * Yazı alanı sayfayı ne zaman kaplar. Odak klavyeden önce gelir: klavye bir kez görünmeden "kapandı" sayılmaz, yoksa
 * widget büyür büyümez küçülürdü. Klavye geri tuşuyla kapanınca odak alanda kalır; klavye yeniden açılınca yine büyür.
 */
internal data class Typing(val focused: Boolean = false, val ime: Ime = Ime.Waiting) {
    enum class Ime { Waiting, Open, Closed }
    val expanded: Boolean get() = focused && ime != Ime.Closed

    fun focus(on: Boolean) = if (on == focused) this else copy(focused = on, ime = if (ime == Ime.Open) Ime.Open else Ime.Waiting)
    fun ime(visible: Boolean) = when {
        visible -> copy(ime = Ime.Open)
        ime == Ime.Open -> copy(ime = Ime.Closed)
        else -> this
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun WidgetScope.TextToPc() {
    val draft = graph.shared("text:${state.pcId}") { TextDraft() }
    val online = connected != null
    var busy by remember { mutableStateOf(false) }
    var typing by remember { mutableStateOf(Typing()) }
    val ime = WindowInsets.isImeVisible

    LaunchedEffect(ime) {
        if (!ime) delay(200)   // döndürürken klavye bir an kapanıp yeniden açılabilir
        typing = typing.ime(ime)
    }
    LaunchedEffect(typing) { if (expanded != typing.expanded) setExpanded(typing.expanded) }
    // Geri tuşuyla küçültüldüyse (örn. donanım klavyesi) odak bırakılır; yoksa alana yeniden dokununca büyümezdi.
    val focus = LocalFocusManager.current
    LaunchedEffect(expanded) { if (!expanded && typing.expanded) focus.clearFocus() }

    fun send(done: String, block: suspend () -> Unit) = act(done) {
        busy = true
        try { block() } finally { busy = false }
    }

    val length = draft.text.length
    val ready = online && length > 0 && !busy
    WidgetCard(padding = 8.dp) {
        BoxWithConstraints(Modifier.fillMaxSize()) {
            val width = maxWidth
            val low = maxHeight < 132.dp
            val roomy = maxHeight >= 232.dp
            // Yatayda klavye açıkken yükseklik çok az kalır: düğmeler yana geçer.
            val side = maxHeight < 180.dp && width >= 480.dp
            val note = when {
                !online -> "PC'ye bağlanınca gönderebilirsiniz."
                length > MaxTyped -> if (low && !side) null else "PC'de yazmak için sınır $MaxTyped karakter; panoya tamamı gider."
                roomy -> "'PC'de yaz', odaktaki pencereye klavyeyle yazar (örn. oyun sohbeti, arama kutusu)."
                else -> null
            }
            val controls: @Composable () -> Unit = {
                if (roomy) Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).toggleable(draft.enter, role = Role.Checkbox) { draft.enter = it }, verticalAlignment = Alignment.CenterVertically) {
                    Checkbox(draft.enter, onCheckedChange = null); Spacer(Modifier.width(8.dp))
                    Text("Yazdıktan sonra Enter'a bas", style = MaterialTheme.typography.bodyMedium)
                }
                if (note != null) Note(note)
                if (online || side || !low) Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                    val enterButton = !roomy && (side || width >= 260.dp)
                    Button(onClick = { send("PC panosuna kopyalandı") { graph.connections.call<ClipboardSet, Empty>(Ops.CLIPBOARD_SET, ClipboardSet(draft.text)) } },
                        enabled = ready, modifier = Modifier.weight(1f).heightIn(min = 48.dp), contentPadding = TightButton) { ButtonLabel("PC panosuna") }
                    FilledTonalButton(onClick = { send("PC'de yazıldı") { graph.connections.call<InputText, Empty>(Ops.INPUT_TEXT, InputText(draft.text, draft.enter)) } },
                        enabled = ready && length <= MaxTyped, modifier = Modifier.weight(1f).heightIn(min = 48.dp), contentPadding = TightButton) {
                        // Seçeneğe yer yoksa açık olduğu düğmede yazar: Enter habersiz basılmasın.
                        ButtonLabel(if (draft.enter && !roomy && !enterButton) "Yaz + Enter" else "PC'de yaz")
                    }
                    if (enterButton) OutlinedIconToggleButton(draft.enter, { draft.enter = it }) { Icon(Icons.AutoMirrored.Filled.KeyboardReturn, "Yazdıktan sonra Enter'a bas") }
                }
            }
            // Alanın kompozisyondaki yeri hiçbir boyda değişmez; değişseydi odak ve klavye kaybolurdu.
            Row(Modifier.fillMaxSize(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Column(Modifier.weight(1f).fillMaxHeight(), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    OutlinedTextField(draft.text, { draft.text = it },
                        label = { Text(if (length == 0) "Metin veya bağlantı" else "Metin · $length / $MaxTyped", maxLines = 1, overflow = TextOverflow.Ellipsis) },
                        isError = length > MaxTyped,
                        modifier = Modifier.weight(1f).fillMaxWidth().onFocusChanged { typing = typing.focus(it.isFocused) })
                    if (!side) controls()
                }
                if (side) Column(Modifier.width(280.dp).fillMaxHeight(), verticalArrangement = Arrangement.spacedBy(4.dp, Alignment.CenterVertically)) { controls() }
            }
        }
    }
}

// ── PC panosu ─────────────────────────────────────────────────────────

/** [live]: içerik PC'nin değişiklik iletisinden geldi, yani uzunsa sonu "…" ile kesilmiş bir önizlemedir. */
internal class PcClip(val content: ClipboardContent, val live: Boolean) {
    val text: String? get() = content.text?.takeIf { content.kind == "text" || content.kind == "url" }
    /** Telefona kopyalamadan önce tamamı PC'den alınmalı mı. */
    val partial: Boolean get() = live && text?.endsWith("…") == true
}

internal fun clipLine(clip: PcClip?, watch: Boolean): String = when {
    clip == null -> if (watch) "PC'de kopyalanan metin burada görünür." else "PC panosundaki metni görmek için Al'a dokunun."
    clip.text != null -> clip.text.orEmpty()
    clip.content.kind == "image" -> "PC panosunda bir görüntü var (yalnızca metin aktarılır)."
    clip.content.kind == "files" -> "PC panosunda dosyalar var (yalnızca metin aktarılır)."
    else -> "PC panosu boş."
}

@Composable
private fun WidgetScope.PcClipboard() {
    val c = connected
    var clip by remember(state.pcId) { mutableStateOf<PcClip?>(null) }
    var watch by rememberSaveable { mutableStateOf(false) }
    var busy by remember { mutableStateOf(false) }

    // İzleme yalnızca widget ekrandayken sürer: kaldırılınca ya da arka planda PC'ye kapatıldığı bildirilir, bağlantı yenilenince yeniden kurulur.
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    LaunchedEffect(c?.conn, watch, lifecycle) {
        if (c == null || !watch) return@LaunchedEffect
        lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            try {
                graph.connections.events
                    .onSubscription { c.conn.request<ClipboardWatch, Empty>(Ops.CLIPBOARD_WATCH, ClipboardWatch(true)) }
                    .collect { e ->
                        if (e.op == Ops.CLIPBOARD_CHANGED) runCatching { e.body<ClipboardChanged>() }.onSuccess { clip = PcClip(ClipboardContent(it.kind, it.preview, it.length), live = true) }
                    }
            } catch (e: Exception) {
                ensureActive()
                // Bağlantı koptuysa seçim kalır; yalnızca PC isteği geri çevirdiyse kapanır.
                if (graph.connections.connected()?.conn === c.conn) { watch = false; toast(e.message ?: "Canlı gösterme açılamadı") }
            } finally {
                graph.scope.launch { runCatching { c.conn.request<ClipboardWatch, Empty>(Ops.CLIPBOARD_WATCH, ClipboardWatch(false)) } }
            }
        }
    }
    if (c == null) { WidgetMessage(def.icon, def.title, "PC'ye bağlanınca çalışır."); return }

    fun load(copy: Boolean) = act {
        busy = true
        try {
            val fresh = PcClip(graph.connections.call<Empty, ClipboardContent>(Ops.CLIPBOARD_GET, Empty), live = false)
            clip = fresh
            if (copy) { copyToPhone(fresh.text ?: error("PC panosunda artık metin yok")); toast("Telefona kopyalandı") }
        } finally { busy = false }
    }
    val copy: () -> Unit = {
        val now = clip
        if (now?.partial == true) load(copy = true)
        else now?.text?.let { copyToPhone(it); toast("Telefona kopyalandı") }
    }

    val hasText = clip?.text != null
    val preview: @Composable (Modifier) -> Unit = { m ->
        Text(clipLine(clip, watch), m, style = if (hasText) MaterialTheme.typography.bodyMedium else MaterialTheme.typography.bodySmall,
            color = if (hasText) MaterialTheme.colorScheme.onSurface else MaterialTheme.colorScheme.onSurfaceVariant, overflow = TextOverflow.Ellipsis)
    }
    val get: @Composable (Modifier) -> Unit = { m ->
        OutlinedButton({ load(copy = false) }, m.semantics { contentDescription = "PC panosunu al" }, enabled = !busy, contentPadding = PaddingValues(0.dp)) { Text("Al", maxLines = 1) }
    }
    val compact: @Composable RowScope.() -> Unit = {
        get(Modifier.size(48.dp))
        IconToggleButton(watch, { watch = it }) { Icon(if (watch) Icons.Filled.Sensors else Icons.Filled.SensorsOff, "PC'de kopyalananları canlı göster") }
        IconButton(copy, enabled = hasText && !busy) { Icon(Icons.Filled.ContentCopy, "Telefona kopyala") }
    }
    WidgetCard(padding = 8.dp) {
        BoxWithConstraints(Modifier.fillMaxSize()) {
            val wide = maxWidth >= 260.dp
            if (wide && maxHeight >= 104.dp) Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text("PC panosu", Modifier.weight(1f).semantics { heading() }, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    Row(Modifier.heightIn(min = 48.dp).toggleable(watch, role = Role.Switch) { watch = it }.semantics { contentDescription = "PC'de kopyalananları canlı göster" },
                        verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        Text("Canlı", style = MaterialTheme.typography.bodyMedium, maxLines = 1)
                        Switch(watch, onCheckedChange = null)
                    }
                    get(Modifier.size(56.dp, 48.dp))
                }
                Row(Modifier.weight(1f), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    preview(Modifier.weight(1f))
                    if (hasText) FilledTonalButton(copy, Modifier.heightIn(min = 48.dp), enabled = !busy, contentPadding = PaddingValues(horizontal = 12.dp)) { Text("Telefona kopyala", maxLines = 1) }
                }
            } else if (wide) Row(Modifier.fillMaxSize(), verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Text("PC panosu", Modifier.semantics { heading() }, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    preview(Modifier)
                }
                compact()
            } else Column(Modifier.fillMaxSize()) {
                preview(Modifier.weight(1f))
                Row(content = compact)
            }
        }
    }
}

private fun WidgetScope.copyToPhone(text: String) =
    graph.context.getSystemService(ClipboardManager::class.java).setPrimaryClip(ClipData.newPlainText("PC", text))

// ── Dosya ─────────────────────────────────────────────────────────────

@Composable
private fun WidgetScope.SendFiles() {
    val profiles by graph.profiles.profiles.collectAsState(initial = emptyList())
    val active by graph.profiles.activePcId.collectAsState(initial = null)
    val target = profiles.firstOrNull { it.pcId == active } ?: profiles.firstOrNull()

    fun enqueue(uris: List<Uri>, source: String) {
        val pc = target ?: return
        if (uris.isNotEmpty()) act {
            val n = graph.transfers.enqueue(uris, pc.pcId, source)
            if (n == 0) error("Seçilen dosyalar okunamadı")
            toast("$n dosya kuyruğa eklendi")
        }
    }
    val media = rememberLauncherForActivityResult(ActivityResultContracts.PickMultipleVisualMedia(50)) { enqueue(it, "gallery") }
    val docs = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { enqueue(it, "other") }

    WidgetCard(padding = 8.dp) {
        BoxWithConstraints(Modifier.fillMaxSize()) {
            val labels = maxWidth >= 280.dp
            val roomy = maxHeight >= 112.dp
            Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(4.dp, Alignment.CenterVertically)) {
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    val m = Modifier.weight(1f).heightIn(min = 48.dp)
                    Button({ media.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageAndVideo)) },
                        m.semantics { contentDescription = "Fotoğraf ya da video gönder" }, enabled = target != null, contentPadding = TightButton) {
                        PickLabel(BrandIconData.photo, "Fotoğraf / video", labels)
                    }
                    FilledTonalButton({ docs.launch(arrayOf("*/*")) }, m.semantics { contentDescription = "Dosya gönder" }, enabled = target != null, contentPadding = TightButton) {
                        PickLabel(BrandIconData.folder, "Dosya", labels)
                    }
                }
                // Satır tam sığmıyorsa yarım görünmesin.
                if (this@BoxWithConstraints.maxHeight >= 52.dp + 17.dp * LocalDensity.current.fontScale) Note(buildString {
                    append(if (target == null) "Önce bir PC ekleyin" else if (connected == null) "${target.pcName} bağlanınca gönderilir" else "Hedef: ${target.pcName}")
                    if (roomy) append(". Kesilen gönderim kaldığı yerden sürer. Fotoğraf ve videolar PC'de çekim tarihine göre klasörlenir. Galeriden 'Paylaş → PC'ye gönder' de kullanılabilir.")
                }, Modifier.weight(1f, fill = false), maxLines = if (roomy) 6 else 1)
            }
        }
    }
}

@Composable
private fun PickLabel(icon: BrandIconDef, text: String, visible: Boolean) {
    BrandIcon(icon, size = 20.dp, tint = LocalContentColor.current)
    if (visible) { Spacer(Modifier.width(8.dp)); Text(text, maxLines = 1, overflow = TextOverflow.Ellipsis) }
}

// ── Kuyruk ────────────────────────────────────────────────────────────

@Composable
private fun WidgetScope.TransferQueue() {
    val stored by graph.transfers.items.collectAsState(initial = null)
    val profiles by graph.profiles.profiles.collectAsState(initial = emptyList())
    val items = stored?.sortedByDescending { it.createdAt }
    if (items == null) { WidgetCard { }; return }   // kuyruk okunurken "boş" görünmesin
    if (items.isEmpty()) { WidgetMessage(def.icon, "Kuyruk boş", "Seçtiğiniz dosyalar burada ilerlemesiyle görünür."); return }

    val clear: @Composable () -> Unit = {
        if (items.any { it.status == TransferStatus.DONE || it.status == TransferStatus.CANCELLED })
            TextButton({ act { graph.transfers.clearFinished() } }, Modifier.heightIn(min = 48.dp)) { Text("Bitenleri temizle", maxLines = 1, overflow = TextOverflow.Ellipsis) }
    }
    WidgetCard(padding = 8.dp) {
        BoxWithConstraints(Modifier.fillMaxSize()) {
            // Alçak boyda başlık listeye yer bırakmaz; temizleme o zaman listenin sonundadır.
            val header = maxHeight >= 104.dp && maxWidth >= 240.dp
            val icons = maxWidth >= 200.dp
            Column(Modifier.fillMaxSize()) {
                if (header) Row(verticalAlignment = Alignment.CenterVertically) {
                    Text("Kuyruk · ${items.size}", Modifier.weight(1f).semantics { heading() }, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
                    clear()
                }
                LazyColumn(Modifier.weight(1f).fillMaxWidth()) {
                    items(items, key = { it.id }) { t ->
                        TransferRow(t, profiles.firstOrNull { it.pcId == t.pcId }?.pcName ?: "?", icons,
                            onRetry = { act { graph.transfers.retry(t.id) } }, onCancel = { act { graph.transfers.cancel(t.id) } })
                    }
                    if (!header) item { clear() }
                }
            }
        }
    }
}

@Composable
private fun TransferRow(t: TransferItem, pc: String, icon: Boolean, onRetry: () -> Unit, onCancel: () -> Unit) {
    val (role, label) = when (t.status) {
        TransferStatus.QUEUED -> "neutral" to "Bekliyor"
        TransferStatus.SENDING -> "active" to "%${(t.progress * 100).toInt()}"
        TransferStatus.DONE -> "ok" to "Gönderildi"
        TransferStatus.FAILED -> "warn" to "Hata"
        TransferStatus.CANCELLED -> "neutral" to "İptal"
    }
    Row(Modifier.fillMaxWidth().heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        if (icon) BrandIcon(if (t.category == "image" || t.category == "video") BrandIconData.photo else BrandIconData.folder, size = 20.dp)
        Column(Modifier.weight(1f)) {
            Text(t.name, style = MaterialTheme.typography.bodyMedium, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                StatusPill(role, label)
                Note(transferDetail(t, pc), Modifier.weight(1f), maxLines = if (t.error != null) 2 else 1)
            }
            if (t.status == TransferStatus.SENDING) LinearProgressIndicator(progress = { t.progress }, modifier = Modifier.fillMaxWidth().padding(top = 2.dp))
        }
        when (t.status) {
            TransferStatus.FAILED, TransferStatus.CANCELLED -> IconButton(onRetry) { Icon(Icons.Filled.Refresh, "Yeniden dene: ${t.name}") }
            TransferStatus.QUEUED, TransferStatus.SENDING -> IconButton(onCancel) { Icon(Icons.Filled.Close, "İptal: ${t.name}") }
            else -> {}
        }
    }
}

/** Dar yerde sonundan kesilir: önce hata nedeni, sonra PC ve boyut. */
internal fun transferDetail(t: TransferItem, pc: String): String = when (t.status) {
    TransferStatus.DONE -> listOfNotNull(pc, t.savedName)
    else -> listOfNotNull(t.error, pc, "${Fmt.bytes(t.sent)} / ${Fmt.bytes(t.size)}")
}.joinToString(" · ")
