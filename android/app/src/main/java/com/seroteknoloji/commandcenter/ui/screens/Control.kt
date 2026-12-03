package com.seroteknoloji.commandcenter.ui.screens

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.VolumeOff
import androidx.compose.material.icons.automirrored.filled.VolumeUp
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Minimize
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.material.icons.filled.SkipPrevious
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.net.HttpClients
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.AppInfo
import com.seroteknoloji.commandcenter.protocol.AppsLaunch
import com.seroteknoloji.commandcenter.protocol.AppsList
import com.seroteknoloji.commandcenter.protocol.AudioSet
import com.seroteknoloji.commandcenter.protocol.AudioState
import com.seroteknoloji.commandcenter.protocol.AudioDeviceSet
import com.seroteknoloji.commandcenter.protocol.MediaStatus
import com.seroteknoloji.commandcenter.ui.components.MediaCard
import androidx.lifecycle.repeatOnLifecycle
import kotlinx.coroutines.delay
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.LaunchResult
import com.seroteknoloji.commandcenter.protocol.MacroDone
import com.seroteknoloji.commandcenter.protocol.MacroInfo
import com.seroteknoloji.commandcenter.protocol.MacroProgress
import com.seroteknoloji.commandcenter.protocol.MacroRunStarted
import com.seroteknoloji.commandcenter.protocol.MacrosList
import com.seroteknoloji.commandcenter.protocol.MacrosRun
import com.seroteknoloji.commandcenter.protocol.MediaKey
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.PowerAction
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.protocol.WindowAction
import com.seroteknoloji.commandcenter.protocol.WindowFocus
import com.seroteknoloji.commandcenter.protocol.WindowInfo
import com.seroteknoloji.commandcenter.protocol.WindowsList
import com.seroteknoloji.commandcenter.ui.components.EmptyState
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.ListRow
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.Request
import java.util.concurrent.ConcurrentHashMap
import kotlin.math.roundToInt
import androidx.compose.foundation.gestures.detectDragGesturesAfterLongPress
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.ArrowForward
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.CustomAccessibilityAction
import androidx.compose.ui.semantics.customActions
import androidx.compose.ui.zIndex
import com.seroteknoloji.commandcenter.data.AppOrderStore

private data class PowerChoice(val action: String, val label: String, val icon: BrandIconDef, val confirm: String?)

private val PowerChoices = listOf(
    PowerChoice("lock", "Kilitle", BrandIconData.lock, null),
    PowerChoice("sleep", "Uyku", BrandIconData.sleep, "PC uyku moduna geçsin mi? Açık işler kaybolmaz ama bağlantı kopar."),
    PowerChoice("restart", "Yeniden başlat", BrandIconData.restart, "PC 10 saniye sonra yeniden başlatılacak. Kaydedilmemiş işler kaybolabilir. PC'de 'shutdown /a' ile iptal edilebilir."),
    PowerChoice("shutdown", "Kapat", BrandIconData.power, "PC 10 saniye sonra kapatılacak. Kaydedilmemiş işler kaybolabilir."),
    PowerChoice("signout", "Oturumu kapat", BrandIconData.signout, "Windows oturumu hemen kapatılacak. Açık uygulamalar kapanır."),
)

@Composable
fun ControlTab(graph: AppGraph, state: ConnState, snackbar: SnackbarHostState) {
    val c = state as? ConnState.Connected
    if (c == null) { OfflineNotice(state, graph); return }
    val scope = rememberCoroutineScope()
    val scopes = c.scopes
    var reload by remember { mutableStateOf(0) }
    var apps by remember { mutableStateOf<List<AppInfo>?>(null) }
    var macros by remember { mutableStateOf<List<MacroInfo>?>(null) }
    var windows by remember { mutableStateOf<List<WindowInfo>?>(null) }
    var media by remember { mutableStateOf<MediaStatus?>(null) }
    var legacyMedia by remember { mutableStateOf(false) }
    var confirm by remember { mutableStateOf<PowerChoice?>(null) }
    var closeWindow by remember { mutableStateOf<WindowInfo?>(null) }
    val running = remember { mutableStateMapOf<String, Float>() }   // macroId → ilerleme
    val unlock = rememberUnlockFlow(graph, c, snackbar)
    val lockState by graph.lockState.collectAsState()
    // "PC kilitlendi" bildiriminden gelindiyse kilit açma akışını başlat.
    LaunchedEffect(unlock) {
        graph.unlockRequest.collect { pcId ->
            if (pcId == null) return@collect
            graph.unlockRequest.value = null
            if (pcId == c.profile.pcId) unlock.start() else snackbar.showSnackbar("Bildirim başka bir PC için; önce o PC'ye geçin")
        }
    }

    // ── Uygulama sırası (telefonda, PC başına) ve sürükle-bırak durumu ──
    val pcId = c.profile.pcId
    val savedOrder by remember(pcId) { graph.appOrder.order(pcId) }.collectAsState(initial = emptyList())
    var ordered by remember { mutableStateOf<List<AppInfo>>(emptyList()) }
    var draggingId by remember { mutableStateOf<String?>(null) }
    var dragOffset by remember { mutableStateOf(Offset.Zero) }
    var arranging by remember { mutableStateOf(false) }
    val gridState = rememberLazyGridState()
    val haptic = LocalHapticFeedback.current
    LaunchedEffect(apps, savedOrder) { if (draggingId == null) ordered = AppOrderStore.apply(apps.orEmpty(), savedOrder) { it.appId } }
    val currentOrdered by rememberUpdatedState(ordered)

    fun persist(list: List<AppInfo>) = scope.launch { graph.appOrder.save(pcId, list.map { it.appId }) }
    fun moveBy(id: String, delta: Int) {
        val from = ordered.indexOfFirst { it.appId == id }
        val to = (from + delta).coerceIn(0, ordered.lastIndex)
        if (from < 0 || from == to) return
        ordered = AppOrderStore.move(ordered, from, to)
        persist(ordered)
        haptic.performHapticFeedback(HapticFeedbackType.SegmentTick)
    }

    fun act(success: String? = null, block: suspend () -> Unit) = scope.launch {
        runCatching { block() }.onSuccess { success?.let { snackbar.showSnackbar(it) } }.onFailure { snackbar.showSnackbar(it.message ?: "İşlem başarısız") }
    }

    LaunchedEffect(c.conn, reload) {
        if (Scopes.APPS_LAUNCH in scopes) {
            runCatching { apps = graph.connections.call<Empty, AppsList>(Ops.APPS_LIST, Empty, 30_000).apps }
            runCatching { windows = graph.connections.call<Empty, WindowsList>(Ops.WINDOWS_LIST, Empty).windows }
        }
        if (Scopes.MACROS_RUN in scopes) runCatching { macros = graph.connections.call<Empty, MacrosList>(Ops.MACROS_LIST, Empty).macros }
    }
    // Medya kartı: Kontrol sekmesi görünürken ~2 sn'de bir yenilenir. Eski PC sürümlerinde (media.get yok) yalnızca sistem sesi.
    val lifecycle = androidx.compose.ui.platform.LocalLifecycleOwner.current.lifecycle
    LaunchedEffect(c.conn) {
        if (Scopes.MEDIA_CONTROL !in scopes) return@LaunchedEffect
        lifecycle.repeatOnLifecycle(androidx.lifecycle.Lifecycle.State.STARTED) {
            while (true) {
                if (legacyMedia) {
                    runCatching { graph.connections.call<Empty, AudioState>(Ops.AUDIO_GET, Empty) }
                        .onSuccess { media = MediaStatus(system = it) }
                } else {
                    val r = runCatching { graph.connections.call<Empty, MediaStatus>(Ops.MEDIA_GET, Empty) }
                    r.getOrNull()?.let { media = it }
                    if (r.isFailure && media == null) { legacyMedia = true; continue }
                }
                delay(2_000)
            }
        }
    }
    LaunchedEffect(c.conn) {
        graph.connections.events.collect { e ->
            when (e.op) {
                Ops.MACRO_PROGRESS -> runCatching { e.body<MacroProgress>() }
                Ops.MACRO_DONE -> runCatching { e.body<MacroDone>() }.onSuccess { d ->
                    running.clear()
                    snackbar.showSnackbar(if (d.ok) "Makro tamamlandı" else "Makro hata verdi: ${d.error}")
                }
            }
        }
    }

    val columns = when (widthLevel()) { 3 -> 4; 2 -> 3; else -> 2 }
    val full = GridItemSpan(columns)
    LazyVerticalGrid(GridCells.Fixed(columns), state = gridState, contentPadding = PaddingValues(16.dp), horizontalArrangement = GridSpacing, verticalArrangement = GridSpacing, modifier = Modifier.fillMaxSize()) {

        // ── Medya ve ses (tek elle erişim için en üstte) ──
        if (Scopes.MEDIA_CONTROL in scopes) {
            item(span = { full }) { SectionHeader("Medya ve ses") }
            item(span = { full }) {
                val m = media
                if (m == null) LinearProgressIndicator(Modifier.fillMaxWidth())
                else MediaCard(
                    status = m, legacy = legacyMedia,
                    onKey = { key -> act {
                        graph.connections.call<MediaKey, Empty>(Ops.MEDIA_KEY, MediaKey(key))
                        if (!legacyMedia) { delay(400); media = graph.connections.call<Empty, MediaStatus>(Ops.MEDIA_GET, Empty) }
                    } },
                    onPlayerVolume = { v, mute -> media = graph.connections.call<AudioSet, MediaStatus>(Ops.MEDIA_VOLUME, AudioSet(v, mute)) },
                    onSystemVolume = { v, mute ->
                        val sys = graph.connections.call<AudioSet, AudioState>(Ops.AUDIO_SET, AudioSet(v, mute))
                        media = media?.copy(system = sys)
                    },
                    onDevice = { id -> act("Ses çıkışı değiştirildi") { media = graph.connections.call<AudioDeviceSet, MediaStatus>(Ops.AUDIO_DEVICE, AudioDeviceSet(id)) } },
                )
            }
        }

        // ── Makro kartları ──
        if (Scopes.MACROS_RUN in scopes) {
            item(span = { full }) { SectionHeader("Makrolar") }
            val list = macros
            if (list.isNullOrEmpty()) item(span = { full }) {
                Text(if (list == null) "Yükleniyor…" else "PC'de makro tanımlanmamış. PC'de Uygulamalar ve makrolar → Yeni makro.",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            else list.forEach { m ->
                item(key = "m-${m.macroId}") {
                    MacroCard(m, running[m.macroId]) {
                        act {
                            running[m.macroId] = 0f
                            graph.connections.call<MacrosRun, MacroRunStarted>(Ops.MACROS_RUN, MacrosRun(m.macroId))
                        }
                    }
                }
            }
        }

        // ── Uygulamalar ──
        if (Scopes.APPS_LAUNCH in scopes) {
            item(span = { full }) {
                SectionHeader("Uygulamalar") {
                    if (arranging && savedOrder.isNotEmpty())
                        TextButton(onClick = { scope.launch { graph.appOrder.reset(pcId) } }) { Text("Varsayılan sıra") }
                    TextButton(onClick = { arranging = !arranging }) { Text(if (arranging) "Bitti" else "Sırala") }
                    if (!arranging) IconButton(onClick = { reload++ }) { Icon(Icons.Filled.Refresh, "Listeyi yenile") }
                }
            }
            val list = apps
            if (list == null) item(span = { full }) { LinearProgressIndicator(Modifier.fillMaxWidth()) }
            else if (list.isEmpty()) item(span = { full }) { EmptyState(BrandIconData.apps, "Uygulama yok", "PC'de Uygulamalar ve makrolar → Uygulama ekle.") }
            else {
                item(span = { full }) {
                    Text(if (arranging) "Okları kullanın ya da kartı basılı tutup sürükleyin. Sıra bu telefonda saklanır."
                         else "Yerini değiştirmek için bir uygulamaya basılı tutup sürükleyin.",
                        style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                ordered.take(if (columns == 2) 40 else 80).forEachIndexed { index, a ->
                    item(key = "a-${a.appId}") {
                        val dragging = draggingId == a.appId
                        val lastIndex = minOf(ordered.lastIndex, if (columns == 2) 39 else 79)
                        Box(
                            (if (dragging) Modifier.zIndex(1f).graphicsLayer {
                                translationX = dragOffset.x; translationY = dragOffset.y
                                scaleX = 1.05f; scaleY = 1.05f; shadowElevation = 12f
                            } else Modifier.animateItem())
                                .semantics {
                                    customActions = listOfNotNull(
                                        if (index > 0) CustomAccessibilityAction("Sola taşı") { moveBy(a.appId, -1); true } else null,
                                        if (index < lastIndex) CustomAccessibilityAction("Sağa taşı") { moveBy(a.appId, 1); true } else null,
                                        if (index > 0) CustomAccessibilityAction("Başa taşı") { moveBy(a.appId, -index); true } else null,
                                    )
                                }
                                .pointerInput(a.appId) {
                                    detectDragGesturesAfterLongPress(
                                        onDragStart = {
                                            draggingId = a.appId; dragOffset = Offset.Zero
                                            haptic.performHapticFeedback(HapticFeedbackType.LongPress)
                                        },
                                        onDrag = { change, amount ->
                                            change.consume()
                                            dragOffset += amount
                                            val infos = gridState.layoutInfo.visibleItemsInfo
                                            val me = infos.firstOrNull { it.key == "a-${a.appId}" } ?: return@detectDragGesturesAfterLongPress
                                            val center = Offset(me.offset.x + me.size.width / 2f + dragOffset.x, me.offset.y + me.size.height / 2f + dragOffset.y)
                                            val target = infos.firstOrNull { info ->
                                                (info.key as? String)?.startsWith("a-") == true && info.key != me.key &&
                                                    center.x in info.offset.x.toFloat()..(info.offset.x + info.size.width).toFloat() &&
                                                    center.y in info.offset.y.toFloat()..(info.offset.y + info.size.height).toFloat()
                                            } ?: return@detectDragGesturesAfterLongPress
                                            val list0 = currentOrdered
                                            val from = list0.indexOfFirst { it.appId == a.appId }
                                            val to = list0.indexOfFirst { "a-${it.appId}" == target.key }
                                            if (from >= 0 && to >= 0) {
                                                ordered = AppOrderStore.move(list0, from, to)
                                                // Kart hedefin yerine geçecek: parmağın altındaki konumu korumak için kaydırmayı düzelt.
                                                dragOffset += Offset((me.offset.x - target.offset.x).toFloat(), (me.offset.y - target.offset.y).toFloat())
                                                haptic.performHapticFeedback(HapticFeedbackType.SegmentTick)
                                            }
                                        },
                                        onDragEnd = { draggingId = null; dragOffset = Offset.Zero; persist(currentOrdered) },
                                        onDragCancel = { draggingId = null; dragOffset = Offset.Zero; persist(currentOrdered) },
                                    )
                                },
                        ) {
                            AppTile(graph, c, a, lifted = dragging,
                                arrange = if (arranging) ({ d -> moveBy(a.appId, d) }) else null,
                                canLeft = index > 0, canRight = index < lastIndex) {
                                if (!arranging) act("${a.name} açılıyor") { graph.connections.call<AppsLaunch, LaunchResult>(Ops.APPS_LAUNCH, AppsLaunch(a.appId)) }
                            }
                        }
                    }
                }
            }

            item(span = { full }) { SectionHeader("Açık pencereler") }
            item(span = { full }) {
                FlatCard {
                    val w = windows.orEmpty()
                    if (w.isEmpty()) Text("Pencere yok", style = MaterialTheme.typography.bodySmall)
                    w.take(15).forEachIndexed { i, win ->
                        if (i > 0) HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                        ListRow(BrandIconData.window, win.title, if (win.minimized) "Simge durumunda" else null,
                            Modifier.heightIn(min = 56.dp)) {
                            Row {
                                TextButton(onClick = { act { graph.connections.call<WindowFocus, Empty>(Ops.WINDOWS_FOCUS, WindowFocus(win.hwnd)) } }) { Text("Öne getir") }
                                IconButton(onClick = { act { graph.connections.call<WindowAction, Empty>(Ops.WINDOWS_ACTION, WindowAction(win.hwnd, "minimize")) } }) {
                                    Icon(Icons.Filled.Minimize, "Küçült") }
                                IconButton(onClick = { closeWindow = win }) { Icon(Icons.Filled.Close, "Kapat") }
                            }
                        }
                    }
                }
            }
        }

        // ── Güç ──
        item(span = { full }) { SectionHeader("Güç") }
        item(span = { full }) { UnlockSection(c, unlock, lockState?.locked == true) }
        if (Scopes.POWER_CONTROL in scopes) {
            PowerChoices.forEach { p ->
                item(key = "p-${p.action}") {
                    OutlinedButton(onClick = { if (p.confirm == null) act("PC kilitlendi") { power(graph, p.action) } else confirm = p },
                        modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp), shape = RoundedCornerShape(8.dp)) {
                        BrandIcon(p.icon, size = 20.dp); Spacer(Modifier.width(8.dp)); Text(p.label, maxLines = 1)
                    }
                }
            }
        } else item(span = { full }) {
            Text("Güç komutları bu cihaz için kapalı. PC'de Cihazlar → İzinler'den açılabilir.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }

    UnlockPasswordDialog(unlock, c.profile.pcName)
    confirm?.let { p ->
        AlertDialog(
            onDismissRequest = { confirm = null },
            icon = { BrandIcon(p.icon, size = 28.dp) },
            title = { Text("${p.label}?") },
            text = { Text(p.confirm!!) },
            confirmButton = {
                Button(onClick = { confirm = null; act("${p.label} komutu gönderildi") { power(graph, p.action) } },
                    colors = ButtonDefaults.buttonColors(containerColor = LocalStatus.current.warn)) { Text(p.label) }
            },
            dismissButton = { TextButton(onClick = { confirm = null }) { Text("Vazgeç") } },
        )
    }
    closeWindow?.let { w ->
        AlertDialog(
            onDismissRequest = { closeWindow = null },
            title = { Text("Pencere kapatılsın mı?") },
            text = { Text("“${w.title}” kapatılacak. Uygulama kaydetmek isteyip istemediğinizi PC'de sorabilir.") },
            confirmButton = { Button(onClick = { closeWindow = null; act { graph.connections.call<WindowAction, Empty>(Ops.WINDOWS_ACTION, WindowAction(w.hwnd, "close")); reload++ } }) { Text("Kapat") } },
            dismissButton = { TextButton(onClick = { closeWindow = null }) { Text("Vazgeç") } },
        )
    }
}

private suspend fun power(graph: AppGraph, action: String) {
    graph.connections.call<PowerAction, Empty>(Ops.POWER_ACTION, PowerAction(action, confirm = true, delayS = if (action in setOf("restart", "shutdown")) 10 else null))
}

@Composable
private fun MacroCard(m: MacroInfo, progress: Float?, onRun: () -> Unit) {
    // Kart rengi PC'de makroya atanır; temadan bağımsız sabit tonlar (MacroColors). Nötrse düz kart.
    val tone = com.seroteknoloji.commandcenter.ui.theme.MacroColors.of(m.colorRole, com.seroteknoloji.commandcenter.ui.theme.LocalDark.current)
    val cs = MaterialTheme.colorScheme
    val container = tone?.let { androidx.compose.ui.graphics.lerp(cs.surfaceContainer, it, 0.16f) } ?: cs.surfaceContainer
    val border = tone?.copy(alpha = 0.55f) ?: cs.outlineVariant
    androidx.compose.material3.OutlinedCard(
        onClick = onRun,
        modifier = Modifier.fillMaxWidth().semantics { contentDescription = "Makro ${m.name}, ${m.stepCount} adım. Çalıştır" },
        shape = RoundedCornerShape(12.dp),
        colors = androidx.compose.material3.CardDefaults.outlinedCardColors(containerColor = container),
        border = androidx.compose.foundation.BorderStroke(1.dp, border),
    ) {
        Column(Modifier.padding(16.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(width = 4.dp, height = 28.dp).clip(RoundedCornerShape(2.dp)).background(tone ?: cs.outline))
                Spacer(Modifier.width(10.dp))
                BrandIcon(BrandIconData.macro, size = 20.dp, tint = tone)
            }
            Text(m.name, style = MaterialTheme.typography.titleSmall, modifier = Modifier.padding(top = 10.dp), maxLines = 2, overflow = TextOverflow.Ellipsis)
            Text("${m.stepCount} adım" + if (m.hasCommandSteps) " · komut içerir" else "", style = MaterialTheme.typography.bodySmall, color = cs.onSurfaceVariant)
            if (progress != null) LinearProgressIndicator(Modifier.fillMaxWidth().padding(top = 8.dp), color = tone ?: cs.primary)
        }
    }
}

private val iconCache = ConcurrentHashMap<String, ImageBitmap>()

@Composable
private fun AppTile(
    graph: AppGraph, c: ConnState.Connected, a: AppInfo,
    lifted: Boolean = false, arrange: ((Int) -> Unit)? = null, canLeft: Boolean = false, canRight: Boolean = false,
    onLaunch: () -> Unit,
) {
    val icon by produceState<ImageBitmap?>(iconCache[a.iconUrl ?: ""], a.iconUrl) {
        val url = a.iconUrl ?: return@produceState
        iconCache[url]?.let { value = it; return@produceState }
        value = withContext(Dispatchers.IO) {
            runCatching {
                val req = Request.Builder().url(c.conn.endpoint.baseUrl + url).header("Authorization", "Bearer ${c.conn.session?.sessionToken}").build()
                HttpClients.pinned(c.conn.endpoint.certFp).newCall(req).execute().use { r ->
                    if (!r.isSuccessful) null else android.graphics.BitmapFactory.decodeStream(r.body.byteStream())?.asImageBitmap()
                }
            }.getOrNull()
        }?.also { iconCache[url] = it }
    }
    val border = if (lifted) Modifier.border(2.dp, MaterialTheme.colorScheme.primary, RoundedCornerShape(8.dp)) else Modifier
    FlatCard(Modifier.fillMaxWidth().then(border).semantics {
        contentDescription = (if (arrange != null) "${a.name}, sıralama modunda" else "${a.name} uygulamasını aç") + if (a.running) ", çalışıyor" else ""
    }, onClick = onLaunch) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            val bmp = icon
            if (bmp != null) Image(bmp, null, Modifier.size(28.dp)) else BrandIcon(if (a.kind == "url") BrandIconData.globe else BrandIconData.apps, size = 24.dp)
            Spacer(Modifier.weight(1f))
            if (a.running) Box(Modifier.size(8.dp).clip(RoundedCornerShape(4.dp)).background(LocalStatus.current.ok))
        }
        Text(a.name, style = MaterialTheme.typography.bodyMedium, maxLines = 2, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 10.dp).height(40.dp))
        if (arrange != null) Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            IconButton(onClick = { arrange(-1) }, enabled = canLeft) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "${a.name}: sola taşı") }
            IconButton(onClick = { arrange(1) }, enabled = canRight) { Icon(Icons.AutoMirrored.Filled.ArrowForward, "${a.name}: sağa taşı") }
        }
    }
}
