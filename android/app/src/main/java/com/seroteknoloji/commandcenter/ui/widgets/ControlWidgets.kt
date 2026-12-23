package com.seroteknoloji.commandcenter.ui.widgets

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.ScrollableState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Minimize
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedCard
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.BridgeConnection
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Envelope
import com.seroteknoloji.commandcenter.protocol.MacroDone
import com.seroteknoloji.commandcenter.protocol.MacroInfo
import com.seroteknoloji.commandcenter.protocol.MacroProgress
import com.seroteknoloji.commandcenter.protocol.MacroRunStarted
import com.seroteknoloji.commandcenter.protocol.MacrosList
import com.seroteknoloji.commandcenter.protocol.MacrosRun
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.ProtocolException
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.protocol.WindowAction
import com.seroteknoloji.commandcenter.protocol.WindowFocus
import com.seroteknoloji.commandcenter.protocol.WindowInfo
import com.seroteknoloji.commandcenter.protocol.WindowsList
import com.seroteknoloji.commandcenter.ui.components.CardShape
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.theme.LocalDark
import com.seroteknoloji.commandcenter.ui.theme.MacroColors
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.TimeoutCancellationException
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/** Makrolar, uygulamalar, açık pencereler. */
val ControlWidgets: List<WidgetDef> = listOf(
    WidgetDef("macros", "Makrolar", "PC'de tanımlı bütün makrolar; dokununca çalışır.", BrandIconData.macro, WidgetCategory.Control,
        CellSize(3, 2), scope = Scopes.MACROS_RUN) { MacrosContent() },
    WidgetDef("macro", "Makro", "Tek bir makro için düğme.", BrandIconData.macro, WidgetCategory.Control,
        CellSize(2, 2), scope = Scopes.MACROS_RUN, options = listOf(WidgetOption("id", "Makro", ""))) { MacroContent() },
    WidgetDef("apps", "Uygulamalar", "PC'deki uygulamaları açar; basılı tutup sürükleyerek sıralanır.", BrandIconData.apps, WidgetCategory.Control,
        CellSize(3, 2), scope = Scopes.APPS_LAUNCH) { AppsContent() },
    WidgetDef("app", "Uygulama", "Tek bir uygulama için kısayol.", BrandIconData.apps, WidgetCategory.Control,
        CellSize(2, 2), scope = Scopes.APPS_LAUNCH, options = listOf(WidgetOption("id", "Uygulama", ""))) { AppContent() },
    WidgetDef("windows", "Açık pencereler", "PC'deki pencereleri öne getirir, küçültür ya da kapatır.", BrandIconData.window, WidgetCategory.Control,
        CellSize(3, 2), scope = Scopes.APPS_LAUNCH) { WindowsContent() },
)

// ── Ortak ──────────────────────────────────────────────────────────

/**
 * Bu bağlantıya istek. Zaman aşımı coroutine iptali olarak fırlar; PcFeed ve act iptali sessizce geçtiğinden
 * yoklama bir daha çalışmaz, hata da görünmezdi. Bu yüzden sıradan hataya çevrilir.
 */
internal suspend inline fun <reified Req, reified Res> BridgeConnection.ask(op: String, body: Req, timeoutMs: Long = 10_000): Res =
    try { request(op, body, timeoutMs) } catch (_: TimeoutCancellationException) { throw ProtocolException("timeout", "PC yanıt vermedi") }

/** İlk yanıt gelene kadar yükleniyor göstergesi ya da hata; sonra içerik (kopmada son bilinen liste kalır). */
@Composable
internal fun <T : Any> WidgetScope.FeedContent(feed: PcFeed<T>, content: @Composable (T) -> Unit) {
    val s = feed.observe()
    val value = s.value
    when {
        value != null -> content(value)
        s.error != null -> WidgetMessage(def.icon, def.title, "${s.error}. Yeniden denemek için dokunun.",
            Modifier.clip(WidgetShape).clickable(onClickLabel = "Yeniden dene") { feed.refresh(); toast("Yeniden deneniyor") })
        else -> WidgetCard {
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                CircularProgressIndicator(Modifier.size(24.dp).semantics { contentDescription = "${def.title} yükleniyor" }, strokeWidth = 2.dp)
            }
        }
    }
}

/**
 * Kayan ızgarada satır boyu (dp): alana en çok kaç satır TAM sığıyorsa ona göre; kartlar yarım kesilmez.
 * Öğe azsa satırlar [max]'a kadar uzar.
 */
internal fun tileHeight(space: Float, items: Int, columns: Int, min: Float, max: Float, gap: Float = 8f): Float {
    val needed = (items + columns - 1) / columns
    val rows = minOf(needed, ((space + gap) / (min + gap)).toInt()).coerceAtLeast(1)
    return ((space - gap * (rows - 1)) / rows).coerceIn(min, max)
}

/** İnce kaydırma izi (sağ boşlukta): satırlar alana tam sığınca devamının olduğu başka türlü anlaşılmıyor. */
@Composable
internal fun Modifier.scrollThumb(state: ScrollableState): Modifier {
    val color = MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = 0.6f)
    return drawWithContent {
        drawContent()
        val s = state.scrollIndicatorState ?: return@drawWithContent
        if (s.viewportSize <= 0 || s.contentSize <= s.viewportSize || s.contentSize == Int.MAX_VALUE) return@drawWithContent
        val h = (size.height * s.viewportSize / s.contentSize).coerceAtLeast(16.dp.toPx())
        val part = (s.scrollOffset.toFloat() / (s.contentSize - s.viewportSize)).coerceIn(0f, 1f)
        drawRoundRect(color, Offset(size.width + 3.dp.toPx(), (size.height - h) * part), Size(3.dp.toPx(), h), CornerRadius(1.5.dp.toPx()))
    }
}

// ── Makrolar ───────────────────────────────────────────────────────

/** Süren makronun adımı. PC henüz ilerleme bildirmediyse [total] 0'dır. */
internal data class MacroStep(val step: Int = 0, val total: Int = 0) {
    /** null: belirsiz gösterge. Tek adımlı makroda oran baştan dolu görünürdü. */
    val fraction: Float? get() = if (total > 1) (step.toFloat() / total).coerceIn(0f, 1f) else null
    val label: String get() = if (total > 0) "Adım $step/$total" else "Çalışıyor"
}

/** Bir adım en çok 60 sn bekler; bu kadar süre hiç olay gelmezse sonuç kaybolmuştur. */
private const val MacroSilenceMs = 120_000L

/**
 * Makroyu [start] ile başlatır ve sonucunu bekler. Olaylar istekten önce dinlenmeye başlar: kısa makroda PC'nin olayları
 * runId'yi taşıyan yanıttan önce gelebilir. Bağlantı kapanırsa ya da uzun süre ses çıkmazsa null döner.
 */
internal suspend fun followMacro(
    events: Flow<Envelope>, closed: Job, silenceMs: Long = MacroSilenceMs, start: suspend () -> String, onStep: (MacroStep) -> Unit,
): MacroDone? = coroutineScope {
    val inbox = Channel<Envelope>(Channel.UNLIMITED)
    val listen = launch(start = CoroutineStart.UNDISPATCHED) {
        events.collect { if (it.op == Ops.MACRO_PROGRESS || it.op == Ops.MACRO_DONE) inbox.trySend(it) }
    }
    val watch = launch { closed.join(); inbox.close() }
    try {
        val runId = start()
        var done: MacroDone? = null
        while (done == null) {
            val e = withTimeoutOrNull(silenceMs) { inbox.receiveCatching().getOrNull() } ?: break
            if (e.op == Ops.MACRO_PROGRESS) runCatching { e.body<MacroProgress>() }.getOrNull()?.takeIf { it.runId == runId }?.let { onStep(MacroStep(it.step, it.total)) }
            else done = runCatching { e.body<MacroDone>() }.getOrNull()?.takeIf { it.runId == runId }
        }
        done
    } finally { listen.cancel(); watch.cancel() }
}

/** Süren makrolar (makro kimliği → adım). Tekildir: aynı makroyu gösteren widget'lar aynı durumu görür, sayfa değişince izleme kopmaz. */
internal class MacroRuns(private val graph: AppGraph) {
    private val current = MutableStateFlow<Map<String, MacroStep>>(emptyMap())
    val running: StateFlow<Map<String, MacroStep>> = current

    fun start(c: ConnState.Connected, macroId: String, snackbar: SnackbarHostState) {
        if (macroId in current.value) return   // çift dokunma makroyu iki kez başlatmasın
        current.update { it + (macroId to MacroStep()) }
        graph.scope.launch(Dispatchers.Main) {
            val message = try {
                val done = followMacro(c.conn.events, c.conn.closed,
                    start = { c.conn.ask<MacrosRun, MacroRunStarted>(Ops.MACROS_RUN, MacrosRun(macroId)).runId },
                    onStep = { s -> current.update { it + (macroId to s) } })
                when {
                    done == null -> "Makronun sonucu alınamadı"
                    done.ok -> "Makro tamamlandı"
                    else -> "Makro hata verdi: ${done.error}"
                }
            } catch (e: CancellationException) { throw e }
            catch (e: Exception) { e.message ?: "İşlem başarısız" }
            finally { current.update { it - macroId } }
            // Ekran kapanmışsa ileti gösterilemez; sırada sonsuza dek beklemesin.
            withTimeoutOrNull(10_000) { snackbar.showSnackbar(message) }
        }
    }
}

private fun macrosFeed(graph: AppGraph): PcFeed<List<MacroInfo>> =
    graph.shared("macros") { PcFeed(it, 30_000) { c -> c.conn.ask<Empty, MacrosList>(Ops.MACROS_LIST, Empty).macros } }

private fun macroRuns(graph: AppGraph): MacroRuns = graph.shared("macroRuns") { MacroRuns(it) }

@Composable
private fun WidgetScope.MacrosContent() = FeedContent(macrosFeed(graph)) { macros ->
    val running by macroRuns(graph).running.collectAsState()
    if (macros.isEmpty()) WidgetMessage(def.icon, def.title, "PC'de makro tanımlanmamış. PC'de Uygulamalar ve makrolar → Yeni makro.")
    else BoxWithConstraints(Modifier.fillMaxSize()) {
        // Başlık ancak iki satır düğmeden yer çalmıyorsa: her düğmede makronun adı zaten yazıyor.
        val titled = maxHeight >= 160.dp
        WidgetCard(title = if (titled) def.title else null, icon = def.icon, padding = 8.dp) {
            BoxWithConstraints(Modifier.fillMaxWidth().weight(1f).padding(top = if (titled) 8.dp else 0.dp)) {
                val fontScale = LocalDensity.current.fontScale.coerceAtLeast(1f)
                val columns = ((maxWidth + 8.dp) / 120.dp).toInt().coerceAtLeast(1)
                val width = (maxWidth - 8.dp * (columns - 1)) / columns
                val height = tileHeight(maxHeight.value, macros.size, columns, min = maxOf(48f, 8 + 40 * fontScale), max = 96f).dp
                val grid = rememberLazyGridState()
                LazyVerticalGrid(GridCells.Fixed(columns), Modifier.fillMaxSize().scrollThumb(grid), grid,
                    horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    items(macros, key = { it.macroId }) { m ->
                        MacroTile(m, running[m.macroId], width, height, Modifier.fillMaxWidth().height(height)) { runMacro(m) }
                    }
                }
            }
        }
    }
}

@Composable
private fun WidgetScope.MacroContent() {
    val id = option("id")
    if (id.isBlank()) { WidgetMessage(def.icon, def.title, "Makro seçilmemiş."); return }
    FeedContent(macrosFeed(graph)) { macros ->
        val running by macroRuns(graph).running.collectAsState()
        val m = macros.firstOrNull { it.macroId == id }
        if (m == null) WidgetMessage(def.icon, def.title, "PC'de bulunamadı.")
        else BoxWithConstraints(Modifier.fillMaxSize()) { MacroTile(m, running[id], maxWidth, maxHeight, Modifier.fillMaxSize()) { runMacro(m) } }
    }
}

private fun WidgetScope.runMacro(m: MacroInfo) { connected?.let { macroRuns(graph).start(it, m.macroId, snackbar) } }

/** Makro düğmesi. Çalışırken boyu değişmez: adım metni ayrıntının (ya da adın ikinci satırının) yerini alır. */
@Composable
private fun MacroTile(m: MacroInfo, step: MacroStep?, width: Dp, height: Dp, modifier: Modifier, onRun: () -> Unit) {
    // Kart rengi PC'de makroya atanır; temadan bağımsız sabit tonlar (MacroColors). Nötrse düz kart.
    val tone = MacroColors.of(m.colorRole, LocalDark.current)
    val cs = MaterialTheme.colorScheme
    val container = tone?.let { lerp(cs.surfaceContainer, it, 0.16f) } ?: cs.surfaceContainerHigh
    val fontScale = LocalDensity.current.fontScale.coerceAtLeast(1f)
    val iconBeside = width >= 132.dp
    val iconAbove = !iconBeside && height >= 84.dp * fontScale
    val roomy = height >= (if (iconAbove) 32.dp else 8.dp) + 58.dp * fontScale   // iki satır ad + ayrıntı
    val detail = "${m.stepCount} adım" + if (m.hasCommandSteps) " · komut içerir" else ""
    OutlinedCard(
        onClick = onRun, enabled = step == null, shape = CardShape,
        modifier = modifier.semantics {
            contentDescription = "Makro ${m.name}, $detail. Çalıştır"
            if (step != null) stateDescription = "Çalışıyor, ${step.label}"
        },
        colors = CardDefaults.outlinedCardColors(containerColor = container, disabledContainerColor = container, disabledContentColor = cs.onSurface),
        border = BorderStroke(1.dp, tone?.copy(alpha = 0.55f) ?: cs.outlineVariant),
    ) {
        Box(Modifier.fillMaxSize()) {
            Row(Modifier.fillMaxSize().padding(horizontal = 10.dp, vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                if (iconBeside) { BrandIcon(BrandIconData.macro, size = 20.dp, tint = tone); Spacer(Modifier.width(10.dp)) }
                Column(Modifier.weight(1f)) {
                    if (iconAbove) { BrandIcon(BrandIconData.macro, size = 20.dp, tint = tone); Spacer(Modifier.height(4.dp)) }
                    Text(m.name, style = MaterialTheme.typography.titleSmall, maxLines = if (step != null && !roomy) 1 else 2, overflow = TextOverflow.Ellipsis)
                    if (step != null || roomy) Text(step?.label ?: detail, style = MaterialTheme.typography.bodySmall.merge(NumberStyle).copy(fontWeight = null),
                        color = cs.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
            if (step != null) {
                val bar = Modifier.fillMaxWidth().height(4.dp).align(Alignment.BottomCenter)
                val fraction = step.fraction
                if (fraction == null) LinearProgressIndicator(bar, color = tone ?: cs.primary, trackColor = Color.Transparent)
                else LinearProgressIndicator({ fraction }, bar, color = tone ?: cs.primary, trackColor = Color.Transparent, drawStopIndicator = {})
            }
        }
    }
}

// ── Açık pencereler ────────────────────────────────────────────────

private fun windowsFeed(graph: AppGraph): PcFeed<List<WindowInfo>> =
    graph.shared("windows") { PcFeed(it, 5_000) { c -> c.conn.ask<Empty, WindowsList>(Ops.WINDOWS_LIST, Empty).windows } }

@Composable
private fun WidgetScope.WindowsContent() = FeedContent(windowsFeed(graph)) { windows ->
    val feed = windowsFeed(graph)
    val conn = connected?.conn
    var closing by rememberSaveable { mutableStateOf<Long?>(null) }

    // PC kapatma ve küçültmeyi hemen bitirmez; liste kısa bir aradan sonra tazelenir. Hata "pencere artık yok" ise liste yine eskidir.
    fun send(block: suspend BridgeConnection.() -> Unit) {
        if (conn != null) act { try { conn.block(); delay(400) } finally { feed.refresh() } }
    }
    fun focus(w: WindowInfo) = send { ask<WindowFocus, Empty>(Ops.WINDOWS_FOCUS, WindowFocus(w.hwnd)) }
    fun minimize(w: WindowInfo) = send { ask<WindowAction, Empty>(Ops.WINDOWS_ACTION, WindowAction(w.hwnd, "minimize")) }

    if (windows.isEmpty()) WidgetMessage(def.icon, def.title, "Açık pencere yok.")
    else BoxWithConstraints(Modifier.fillMaxSize()) {
        val wide = maxWidth >= 300.dp
        WidgetCard(title = if (maxHeight >= 140.dp) def.title else null, icon = def.icon) {
            val list = rememberLazyListState()
            // PC en son kullanılan pencereyi başa koyar; liste en üstteyken yeni ilk satır yukarıda gizli kalmasın.
            SideEffect { if (!list.canScrollBackward) list.requestScrollToItem(0) }
            LazyColumn(Modifier.fillMaxWidth().weight(1f).scrollThumb(list), list) {
                itemsIndexed(windows, key = { _, w -> w.hwnd }) { i, w ->
                    Column(Modifier.animateItem()) {
                        if (i > 0) HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                        WindowRow(w, wide, onFocus = { focus(w) }, onMinimize = { minimize(w) }, onClose = { closing = w.hwnd })
                    }
                }
            }
        }
    }

    windows.firstOrNull { it.hwnd == closing }?.let { w ->
        AlertDialog(
            onDismissRequest = { closing = null },
            title = { Text("Pencere kapatılsın mı?") },
            text = { Text("“${w.title}” kapatılacak. Uygulama kaydetmek isteyip istemediğinizi PC'de sorabilir.") },
            confirmButton = { Button(onClick = { closing = null; send { ask<WindowAction, Empty>(Ops.WINDOWS_ACTION, WindowAction(w.hwnd, "close")) } }) { Text("Kapat") } },
            dismissButton = { TextButton(onClick = { closing = null }) { Text("Vazgeç") } },
        )
    }
}

/** Satıra dokunmak pencereyi öne getirir. Dar yerde başlığa yer kalsın diye diğer eylemler menüdedir. */
@Composable
private fun WindowRow(w: WindowInfo, wide: Boolean, onFocus: () -> Unit, onMinimize: () -> Unit, onClose: () -> Unit) {
    Row(Modifier.fillMaxWidth().clickable(onClickLabel = "Öne getir", onClick = onFocus).heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically) {
        if (wide) { BrandIcon(BrandIconData.window, size = 20.dp); Spacer(Modifier.width(12.dp)) }
        Column(Modifier.weight(1f).padding(vertical = 4.dp)) {
            Text(w.title, style = MaterialTheme.typography.bodyMedium, maxLines = 2, overflow = TextOverflow.Ellipsis)
            if (w.minimized) Text("Simge durumunda", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant,
                maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        if (wide) {
            IconButton(onClick = onMinimize, enabled = !w.minimized) { Icon(Icons.Filled.Minimize, "${w.title}: küçült") }
            IconButton(onClick = onClose) { Icon(Icons.Filled.Close, "${w.title}: kapat") }
        } else Box {
            var open by remember { mutableStateOf(false) }
            IconButton(onClick = { open = true }) { Icon(Icons.Filled.MoreVert, "${w.title}: diğer eylemler") }
            DropdownMenu(open, onDismissRequest = { open = false }) {
                DropdownMenuItem(text = { Text("Küçült") }, leadingIcon = { Icon(Icons.Filled.Minimize, null) }, enabled = !w.minimized,
                    onClick = { open = false; onMinimize() })
                DropdownMenuItem(text = { Text("Kapat") }, leadingIcon = { Icon(Icons.Filled.Close, null) }, onClick = { open = false; onClose() })
            }
        }
    }
}
