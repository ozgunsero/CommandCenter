package com.seroteknoloji.commandcenter.ui.widgets

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.SnackbarHostState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData

private val Gap = 8.dp

/**
 * Bir sayfanın widget'ları. Izgara alana sığar, kaydırılmaz; yön alanın en-boy oranından seçilir. Döndürünce her widget
 * aynı kompozisyonda kalır (kimliğiyle eşlenir), yalnızca yeri ve boyu değişir: yazılan metin ya da canlı yayın kaybolmaz.
 */
@Composable
fun WidgetPage(page: PageSpec, graph: AppGraph, state: ConnState, snackbar: SnackbarHostState, modifier: Modifier = Modifier) {
    var expandedId by rememberSaveable(page.id) { mutableStateOf<String?>(null) }
    BackHandler(expandedId != null) { expandedId = null }

    if (page.widgets.isEmpty()) {
        WidgetMessage(pageIcon(page.icon), "Bu sayfada widget yok", "Bu sayfaya henüz widget eklenmemiş.", modifier.padding(horizontal = 12.dp, vertical = Gap))
        return
    }
    BoxWithConstraints(modifier.fillMaxSize()) {
        // Yön, klavye payı düşülmeden seçilir: klavye açılınca dikey sayfa yatay ızgaraya geçmesin.
        val grid = if (maxWidth > maxHeight) PageGrid.Landscape else PageGrid.Portrait
        val placed = remember(page, grid, expandedId) { LayoutRules.placedWith(page, grid, expandedId) }
        val expanded = expandedId?.takeIf { id -> placed.any { it.first.id == id } }
        Layout(modifier = Modifier.then(if (expanded != null) Modifier.imePadding() else Modifier).padding(horizontal = 12.dp, vertical = Gap), content = {
            placed.forEach { (w, _) ->
                key(w.id) { WidgetHost(w, graph, state, snackbar, w.id == expanded) { on -> expandedId = if (on) w.id else null } }
            }
        }) { measurables, c ->
            val gap = Gap.roundToPx()
            val width = c.maxWidth; val height = c.maxHeight
            fun edge(i: Int, count: Int, total: Int) = ((total + gap).toLong() * i / count).toInt()   // hücre i'nin başlangıcı
            val items = measurables.mapIndexed { i, m ->
                val (spec, r) = placed[i]
                if (spec.id == expanded) Triple(m.measure(Constraints.fixed(width, height)), 0, 0)
                else {
                    val x = edge(r.x, grid.cols, width); val y = edge(r.y, grid.rows, height)
                    val w = edge(r.x + r.w, grid.cols, width) - gap - x; val h = edge(r.y + r.h, grid.rows, height) - gap - y
                    Triple(m.measure(Constraints.fixed(w.coerceAtLeast(0), h.coerceAtLeast(0))), x, y)
                }
            }
            layout(width, height) {
                items.forEachIndexed { i, (p, x, y) -> if (expanded == null || placed[i].first.id == expanded) p.place(x, y) }
            }
        }
    }
}

/** Widget'ı çizer; çizemiyorsa hücresinde nedenini söyler. Tek bir widget sayfanın geri kalanını etkilemez. */
@Composable
private fun WidgetHost(
    spec: WidgetSpec, graph: AppGraph, state: ConnState, snackbar: SnackbarHostState, expanded: Boolean, setExpanded: (Boolean) -> Unit,
) {
    val def = remember(spec.type) { WidgetCatalog.find(spec.type) }
    val c = state as? ConnState.Connected
    val scope = rememberCoroutineScope()
    when {
        def == null -> WidgetMessage(BrandIconData.alert, "Yeni widget", "Bu widget'ı görmek için telefondaki uygulamayı güncelleyin.")
        c == null && def.needsConnection -> WidgetMessage(def.icon, def.title, "PC'ye bağlanınca çalışır.")
        c != null && def.scope != null && def.scope !in c.scopes ->
            WidgetMessage(BrandIconData.shield, def.title, "İzin kapalı. PC'de Cihazlar → İzinler: ${Fmt.scope(def.scope)}")
        c != null && def.cap != null && def.cap !in c.caps -> WidgetMessage(def.icon, def.title, "Bunun için PC'deki CommandCenter'ı güncelleyin.")
        else -> def.content(WidgetScope(graph, state, snackbar, def, spec, expanded, setExpanded, scope))
    }
}
