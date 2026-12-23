package com.seroteknoloji.commandcenter.ui.widgets

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectDragGesturesAfterLongPress
import androidx.compose.foundation.gestures.scrollBy
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.itemsIndexed
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.ArrowForward
import androidx.compose.material.icons.filled.FirstPage
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.SwapVert
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.CustomAccessibilityAction
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.customActions
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.zIndex
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.data.AppOrderStore
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.net.HttpClients
import com.seroteknoloji.commandcenter.protocol.AppInfo
import com.seroteknoloji.commandcenter.protocol.AppsLaunch
import com.seroteknoloji.commandcenter.protocol.AppsList
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.LaunchResult
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.ui.components.CardShape
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.Request
import java.util.concurrent.ConcurrentHashMap

/** Liste PC'de ağırdır (süreçler ve Başlat menüsü taranır): seyrek yoklanır, menüden elle yenilenir. */
private fun appsFeed(graph: AppGraph): PcFeed<List<AppInfo>> = graph.shared("apps") { PcFeed(it, 120_000) { c -> loadApps(c) } }

private suspend fun loadApps(c: ConnState.Connected) = c.conn.request<Empty, AppsList>(Ops.APPS_LIST, Empty, 30_000).apps

private fun WidgetScope.launchApp(c: ConnState.Connected, a: AppInfo) =
    act("${a.name} açılıyor") { c.conn.request<AppsLaunch, LaunchResult>(Ops.APPS_LAUNCH, AppsLaunch(a.appId)) }

@Composable
internal fun WidgetScope.AppsContent() = FeedContent(appsFeed(graph)) { apps ->
    var refreshing by remember { mutableStateOf(false) }
    val c = connected
    fun refresh() {
        if (refreshing || c == null) return
        refreshing = true
        act { try { appsFeed(graph).set(loadApps(c)) } finally { refreshing = false } }
    }
    when {
        c == null -> {}
        apps.isEmpty() -> WidgetMessage(def.icon, "Uygulama yok", "PC'de Uygulamalar ve makrolar → Uygulama ekle. Yenilemek için dokunun.",
            Modifier.clip(WidgetShape).clickable(onClickLabel = "Yenile") { refresh() })
        else -> AppsGrid(c, apps, refreshing) { refresh() }
    }
}

@Composable
internal fun WidgetScope.AppContent() {
    val id = option("id")
    if (id.isBlank()) { WidgetMessage(def.icon, def.title, "Uygulama seçilmemiş."); return }
    FeedContent(appsFeed(graph)) { apps ->
        val c = connected
        val a = apps.firstOrNull { it.appId == id }
        if (a == null) WidgetMessage(def.icon, def.title, "PC'de bulunamadı.")
        else if (c != null) WidgetCard(padding = 0.dp) {
            BoxWithConstraints(Modifier.fillMaxSize()) { AppTile(c, a, maxHeight) { launchApp(c, a) } }
        }
    }
}

/**
 * Uygulama ızgarası. Sıra telefonda, PC başına saklanır. "Sırala" kipi widget'ı bütün sayfaya büyütür ([expanded]):
 * orada dokunmak uygulamayı açmaz, oklarla taşınacak uygulamayı seçer.
 */
@Composable
private fun WidgetScope.AppsGrid(c: ConnState.Connected, apps: List<AppInfo>, refreshing: Boolean, onRefresh: () -> Unit) {
    val pcId = c.profile.pcId
    val grid = rememberLazyGridState()
    val haptic = LocalHapticFeedback.current
    val edgeStep = with(LocalDensity.current) { 8.dp.toPx() }
    val saved by remember(pcId) { graph.appOrder.order(pcId) }.collectAsState(initial = null)
    /** Bu ekranda verilen sıra: kayıttan geri okunmasını beklemeden geçerlidir, sürüklerken de her adımda değişir. */
    var local by remember(pcId) { mutableStateOf<List<String>?>(null) }
    var picked by remember(pcId) { mutableStateOf<String?>(null) }
    var draggingId by remember(pcId) { mutableStateOf<String?>(null) }
    var dragOffset by remember(pcId) { mutableStateOf(Offset.Zero) }
    val latest by rememberUpdatedState(apps)

    // Dokunma işleyicileri yeniden kompozisyonu beklemeden çağrılabilir; sırayı her seferinde durumdan hesaplarlar.
    fun ordered() = AppOrderStore.apply(latest, (local ?: saved).orEmpty()) { it.appId }
    val order = local ?: saved
    val shown = remember(apps, order) { if (order == null) emptyList() else ordered() }   // kayıt okunmadan çizilirse kartlar yer değiştirir

    fun move(from: Int, to: Int) {
        // İlk görünen kart yer değiştirirse ızgara onun peşinden kaymasın.
        grid.requestScrollToItem(grid.firstVisibleItemIndex, grid.firstVisibleItemScrollOffset)
        local = AppOrderStore.move(ordered(), from, to).map { it.appId }
        haptic.performHapticFeedback(HapticFeedbackType.SegmentTick)
    }
    // Sayfadan çıkılsa da kaydedilsin; art arda taşımalarda hep son sıra yazılır.
    fun save() { graph.scope.launch { local?.let { graph.appOrder.save(pcId, it) } } }
    fun moveBy(id: String, delta: Int) {
        val from = ordered().indexOfFirst { it.appId == id }
        val to = (from + delta).coerceIn(0, latest.lastIndex)
        if (from < 0 || from == to) return
        move(from, to); save()
    }

    /** Sürüklenen kartın ortası başka bir kartın üstündeyse onun yerine geçirir. */
    fun settle() {
        val info = grid.layoutInfo
        val me = info.visibleItemsInfo.firstOrNull { it.key == draggingId } ?: return
        if (ordered().indexOfFirst { it.appId == draggingId } != me.index) return   // önceki taşıma henüz ekrana yerleşmedi
        // Parmak ızgaranın dışına taşsa da kenardaki kart hedef olur.
        val x = (me.offset.x + me.size.width / 2f + dragOffset.x).coerceIn(0f, info.viewportSize.width - 1f)
        val y = (me.offset.y + me.size.height / 2f + dragOffset.y).coerceIn(0f, info.viewportSize.height - 1f)
        val target = info.visibleItemsInfo.firstOrNull {
            it.index != me.index && it.index < latest.size &&
                x >= it.offset.x && x < it.offset.x + it.size.width && y >= it.offset.y && y < it.offset.y + it.size.height
        } ?: return
        move(me.index, target.index)
        // Kart hedefin yerine geçecek: parmağın altındaki konumu korumak için kaydırmayı düzelt.
        dragOffset += Offset((me.offset.x - target.offset.x).toFloat(), (me.offset.y - target.offset.y).toFloat())
    }
    // Ekrandan çıkan her kartın işleyicisi de "iptal" der; yalnız sürüklenen kartınki sayılır.
    fun drop(id: String) { if (draggingId == id) { draggingId = null; save() } }

    // Küçük widget'ta az satır görünür: kart üst ya da alt kenara dayanınca ızgara kayar.
    LaunchedEffect(draggingId) {
        while (draggingId != null) {
            withFrameNanos { }
            val me = grid.layoutInfo.visibleItemsInfo.firstOrNull { it.key == draggingId } ?: continue
            val top = me.offset.y + dragOffset.y
            val over = minOf(top, 0f) + maxOf(top + me.size.height - grid.layoutInfo.viewportSize.height, 0f)
            if (over == 0f) continue
            dragOffset += Offset(0f, grid.scrollBy((over * 0.2f).coerceIn(-edgeStep, edgeStep)))
            settle()
        }
    }
    val pickedIndex = if (expanded) shown.indexOfFirst { it.appId == picked } else -1
    // Oklarla ekran dışına taşınan kart görünür kalsın.
    LaunchedEffect(pickedIndex) {
        if (pickedIndex >= 0 && draggingId == null && grid.layoutInfo.visibleItemsInfo.none { it.index == pickedIndex }) grid.animateScrollToItem(pickedIndex)
    }

    BoxWithConstraints(Modifier.fillMaxSize()) {
        val header = expanded || maxHeight >= 160.dp
        WidgetCard(
            title = if (expanded) "Uygulama sırası" else if (header) def.title else null,
            icon = if (expanded) null else def.icon, padding = 8.dp,
            trailing = {
                if (expanded) {
                    if (!order.isNullOrEmpty()) TextButton(onClick = { local = emptyList(); graph.scope.launch { graph.appOrder.reset(pcId) } }) { Text("Varsayılan sıra", maxLines = 1) }
                    TextButton(onClick = { setExpanded(false) }) { Text("Bitti", maxLines = 1) }
                } else AppsMenu(onRefresh) { picked = null; setExpanded(true) }
            },
        ) {
            if (expanded) Row(Modifier.fillMaxWidth().heightIn(min = 56.dp), verticalAlignment = Alignment.CenterVertically) {
                val name = shown.getOrNull(pickedIndex)?.name
                Text(name ?: "Seçip oklarla taşıyın ya da basılı tutup sürükleyin. Sıra bu telefonda saklanır.",
                    style = if (name != null) MaterialTheme.typography.titleSmall else MaterialTheme.typography.bodySmall,
                    color = if (name != null) MaterialTheme.colorScheme.onSurface else MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 3, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
                val left = pickedIndex > 0
                IconButton(onClick = { picked?.let { moveBy(it, -pickedIndex) } }, enabled = left) { Icon(Icons.Filled.FirstPage, "${name.orEmpty()} başa taşı".trim()) }
                IconButton(onClick = { picked?.let { moveBy(it, -1) } }, enabled = left) { Icon(Icons.AutoMirrored.Filled.ArrowBack, "${name.orEmpty()} sola taşı".trim()) }
                IconButton(onClick = { picked?.let { moveBy(it, 1) } }, enabled = pickedIndex in 0 until shown.lastIndex) {
                    Icon(Icons.AutoMirrored.Filled.ArrowForward, "${name.orEmpty()} sağa taşı".trim())
                }
            }
            BoxWithConstraints(Modifier.fillMaxWidth().weight(1f)) {
                val fontScale = LocalDensity.current.fontScale.coerceAtLeast(1f)
                val columns = ((maxWidth + 8.dp) / 72.dp).toInt().coerceAtLeast(1)
                val height = tileHeight(maxHeight.value, shown.size + if (header) 0 else 1, columns, min = maxOf(52f, 36 + 16 * fontScale), max = 88f).dp
                LazyVerticalGrid(GridCells.Fixed(columns), Modifier.fillMaxSize().scrollThumb(grid), grid,
                    horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    itemsIndexed(shown, key = { _, a -> a.appId }) { i, a ->
                        val dragging = draggingId == a.appId
                        Box(if (dragging) Modifier.zIndex(1f).graphicsLayer {
                            translationX = dragOffset.x; translationY = dragOffset.y
                            shadowElevation = 8.dp.toPx(); shape = CardShape
                        } else Modifier.animateItem()) {
                            AppTile(c, a, height,
                                modifier = Modifier.semantics {
                                    if (expanded) selected = i == pickedIndex
                                    customActions = listOfNotNull(
                                        if (i > 0) CustomAccessibilityAction("Sola taşı") { moveBy(a.appId, -1); true } else null,
                                        if (i < shown.lastIndex) CustomAccessibilityAction("Sağa taşı") { moveBy(a.appId, 1); true } else null,
                                        if (i > 0) CustomAccessibilityAction("Başa taşı") { moveBy(a.appId, -i); true } else null,
                                    )
                                },
                                marked = dragging || i == pickedIndex, arranging = expanded,
                                gesture = Modifier.pointerInput(pcId, a.appId) {
                                    detectDragGesturesAfterLongPress(
                                        onDragStart = {
                                            draggingId = a.appId; picked = a.appId; dragOffset = Offset.Zero
                                            haptic.performHapticFeedback(HapticFeedbackType.LongPress)
                                        },
                                        onDrag = { change, amount -> change.consume(); dragOffset += amount; settle() },
                                        onDragEnd = { drop(a.appId) }, onDragCancel = { drop(a.appId) },
                                    )
                                },
                            ) { if (expanded) picked = a.appId else launchApp(c, a) }
                        }
                    }
                    // Başlık sığmayan küçük boyda menü ızgaranın son kartıdır. Anahtar bir uygulama kimliğiyle çakışamaz.
                    if (!header) item(key = "\nmenu") {
                        Box(Modifier.fillMaxWidth().height(height), contentAlignment = Alignment.Center) { AppsMenu(onRefresh) { picked = null; setExpanded(true) } }
                    }
                }
                if (refreshing) LinearProgressIndicator(Modifier.fillMaxWidth().align(Alignment.TopCenter))
            }
        }
    }
}

@Composable
private fun AppsMenu(onRefresh: () -> Unit, onArrange: () -> Unit) = Box {
    var open by remember { mutableStateOf(false) }
    IconButton(onClick = { open = true }) { Icon(Icons.Filled.MoreVert, "Uygulama listesi seçenekleri") }
    DropdownMenu(open, onDismissRequest = { open = false }) {
        DropdownMenuItem(text = { Text("Listeyi yenile") }, leadingIcon = { Icon(Icons.Filled.Refresh, null) }, onClick = { open = false; onRefresh() })
        DropdownMenuItem(text = { Text("Sırala") }, leadingIcon = { Icon(Icons.Filled.SwapVert, null) }, onClick = { open = false; onArrange() })
    }
}

/** İkon + ad. İkon ve satır sayısı [height]'e göre seçilir. */
@Composable
private fun AppTile(
    c: ConnState.Connected, a: AppInfo, height: Dp, modifier: Modifier = Modifier,
    marked: Boolean = false, arranging: Boolean = false, gesture: Modifier = Modifier, onClick: () -> Unit,
) {
    val cs = MaterialTheme.colorScheme
    val fontScale = LocalDensity.current.fontScale.coerceAtLeast(1f)
    val lines = if (height >= 38.dp + 32.dp * fontScale) 2 else 1
    val iconSize = (height - 10.dp - 16.dp * fontScale * lines).coerceIn(24.dp, 48.dp)
    Column(
        modifier.fillMaxWidth().height(height).clip(CardShape)
            .then(if (marked) Modifier.background(cs.surfaceContainerHighest).border(2.dp, cs.primary, CardShape) else Modifier)
            .semantics { contentDescription = a.name + if (a.running) ", çalışıyor" else "" }
            .clickable(onClickLabel = if (arranging) "Taşımak için seç" else "Aç", onClick = onClick)
            .then(gesture)   // clickable'dan içeride: olayı önce o görür, basılı tutup bırakmak "aç" sayılmaz
            .padding(horizontal = 2.dp, vertical = 3.dp),
        horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(2.dp, Alignment.CenterVertically),
    ) {
        Box {
            val icon = appIcon(c, a.iconUrl)
            if (icon != null) Image(icon, null, Modifier.size(iconSize))
            else BrandIcon(if (a.kind == "url") BrandIconData.globe else BrandIconData.apps, size = iconSize)
            // Çalışıyor işareti: renk + şekil.
            if (a.running) Icon(Icons.Filled.PlayArrow, null, tint = cs.surfaceContainer,
                modifier = Modifier.align(Alignment.BottomEnd).size(14.dp).background(LocalStatus.current.ok, CircleShape).border(1.dp, cs.surfaceContainer, CircleShape).padding(2.dp))
        }
        Text(a.name, style = MaterialTheme.typography.labelMedium, maxLines = lines, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center)
    }
}

private val iconCache = ConcurrentHashMap<String, ImageBitmap>()

/** Uygulama ikonu. iconUrl göreli olduğundan anahtar PC'yi de içerir; başka PC'nin ikonu gösterilmez. */
@Composable
private fun appIcon(c: ConnState.Connected, url: String?): ImageBitmap? {
    val key = "${c.profile.pcId}|$url"
    var icon by remember(key) { mutableStateOf(iconCache[key]) }
    LaunchedEffect(key, c.conn) {
        if (url == null || icon != null) return@LaunchedEffect
        icon = withContext(Dispatchers.IO) {
            runCatching {
                val req = Request.Builder().url(c.conn.endpoint.baseUrl + url).header("Authorization", "Bearer ${c.conn.session?.sessionToken}").build()
                HttpClients.pinned(c.conn.endpoint.certFp).newCall(req).execute().use { r ->
                    if (!r.isSuccessful) null else android.graphics.BitmapFactory.decodeStream(r.body.byteStream())?.asImageBitmap()
                }
            }.getOrNull()
        }?.also { iconCache[key] = it }
    }
    return icon
}
