package com.seroteknoloji.commandcenter.ui.shell

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.systemBars
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.relocation.BringIntoViewRequester
import androidx.compose.foundation.relocation.bringIntoViewRequester
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Badge
import androidx.compose.material3.BadgedBox
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.VerticalDivider
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.ui.components.CardShape
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.widgets.PageSpec
import kotlin.math.floor

/** Bu yükseklikten kısa pencere yatay telefondur: dikey alan widget'lara bırakılır. */
const val CompactHeightDp = 480f

/** Kısa ya da geniş pencerede gezinme solda (ray), diğerlerinde altta (çubuk) durur. */
fun usesRail(widthDp: Float, heightDp: Float) = heightDp < CompactHeightDp || widthDp >= 600f

/** Gezinme öğesinin boyu: hepsi sığıyorsa eşit paylaşım, sığmıyorsa sondaki yarım görünür ki kaydırılabildiği anlaşılsın. */
fun navItemExtent(avail: Float, count: Int, min: Float): Float =
    if (count * min <= avail) avail / count.coerceAtLeast(1)
    else avail / (floor(avail / min - 0.5f).coerceAtLeast(1f) + 0.5f)

data class PageBadge(val count: Int, val label: String, val urgent: Boolean)

/** Sayfanın rozeti: uyarı widget'ı varsa etkin uyarılar, kuyruk widget'ı varsa süren aktarımlar. */
fun pageBadge(page: PageSpec, alerts: Int, transfers: Int): PageBadge? {
    val a = if (page.widgets.any { it.type == "alerts" }) alerts else 0
    val t = if (page.widgets.any { it.type == "queue" }) transfers else 0
    if (a + t == 0) return null
    return PageBadge(a + t, listOfNotNull("$a uyarı".takeIf { a > 0 }, "$t aktarım".takeIf { t > 0 }).joinToString(", "), urgent = a > 0)
}

data class NavEntry(val id: String, val title: String, val icon: BrandIconDef, val badge: PageBadge? = null)

/** Sistem çubukları ve çentik (yatayda çentik solda ya da sağda olabilir). */
val ScreenInsets: WindowInsets @Composable get() = WindowInsets.systemBars.union(WindowInsets.displayCutout)

/**
 * Uygulamanın sabit çerçevesi. Bütün parçalar tek çağrı noktasındadır; yön değişince yalnızca yerleri değişir, böylece
 * [page] aynı kompozisyonda kalır (yazılan metin ve canlı yayın sürer). Rayla birlikte [strip] üst bilginin ortasına
 * girer: yatayda widget alanından yer almaz.
 */
@Composable
fun ShellLayout(
    rail: Boolean,
    switcher: @Composable () -> Unit,
    power: @Composable () -> Unit,
    strip: @Composable () -> Unit,
    nav: @Composable () -> Unit,
    snackbar: @Composable () -> Unit,
    page: @Composable () -> Unit,
) {
    Layout(
        contents = listOf(switcher, power, strip, nav, page, snackbar),
        modifier = Modifier.fillMaxSize().windowInsetsPadding(ScreenInsets),
    ) { slots, c ->
        val w = c.maxWidth; val h = c.maxHeight
        val gap = 12.dp.roundToPx()   // widget sayfasının kenar boşluğuyla aynı hiza
        val navP = slots[3].firstOrNull()?.measure(
            if (rail) Constraints(maxWidth = w, minHeight = h, maxHeight = h) else Constraints(minWidth = w, maxWidth = w, maxHeight = h))
        val left = if (rail) navP?.width ?: 0 else 0
        val bottom = if (rail) 0 else navP?.height ?: 0
        val cw = (w - left).coerceAtLeast(0)

        val powerP = slots[1].firstOrNull()?.measure(Constraints(maxWidth = cw))
        val free = (cw - gap - (powerP?.width ?: 0)).coerceAtLeast(0)
        val stripM = slots[2].firstOrNull()
        val inline = rail && stripM != null && powerP != null
        val switcherP = slots[0].firstOrNull()?.measure(Constraints(maxWidth = if (inline) maxOf(free * 2 / 5, 168.dp.roundToPx()).coerceAtMost(free) else free))
        val stripP = stripM?.measure(Constraints.fixedWidth(
            (if (inline) free - (switcherP?.width ?: 0) - gap else cw - 2 * gap).coerceAtLeast(0)).copy(maxHeight = h))
        val header = maxOf(switcherP?.height ?: 0, powerP?.height ?: 0, if (inline) stripP?.height ?: 0 else 0)
        val top = header + if (inline) 0 else stripP?.height ?: 0
        val pageH = (h - top - bottom).coerceAtLeast(0)
        val pageP = slots[4].map { it.measure(Constraints.fixed(cw, pageH)) }
        val snackP = slots[5].map { it.measure(Constraints(maxWidth = cw, maxHeight = pageH)) }

        layout(w, h) {
            navP?.placeRelative(0, if (rail) 0 else h - bottom)
            switcherP?.placeRelative(left + gap / 3, (header - switcherP.height) / 2)
            powerP?.placeRelative(w - gap - powerP.width, (header - powerP.height) / 2)
            if (inline) stripP?.placeRelative(left + (switcherP?.width ?: 0) + gap / 2, (header - (stripP.height)) / 2)
            else stripP?.placeRelative(left + gap, header)
            pageP.forEach { it.placeRelative(left, top) }
            snackP.forEach { it.placeRelative(left + (cw - it.width) / 2, top + pageH - it.height) }
        }
    }
}

/** Gezinme: altta çubuk ya da solda ray. Son öğe (PC'ler) sayfalar ne kadar çoğalırsa çoğalsın kaydırılmadan görünür. */
@Composable
fun ShellNav(rail: Boolean, entries: List<NavEntry>, selected: String, onSelect: (String) -> Unit) {
    val pages = entries.dropLast(1)
    val item: @Composable (NavEntry, Modifier) -> Unit = { e, m -> NavItem(e, e.id == selected, m) { onSelect(e.id) } }
    val line = MaterialTheme.colorScheme.outlineVariant
    if (rail) Row(Modifier.fillMaxHeight()) {
        BoxWithConstraints(Modifier.width(72.dp).fillMaxHeight()) {
            val extent = navItemExtent(maxHeight.value - RailItem, pages.size, RailItem).coerceAtMost(64f).dp
            Column(Modifier.fillMaxHeight()) {
                Column(Modifier.weight(1f).verticalScroll(rememberScrollState())) {
                    pages.forEach { item(it, Modifier.fillMaxWidth().heightIn(min = extent)) }
                }
                item(entries.last(), Modifier.fillMaxWidth().heightIn(min = RailItem.dp))
            }
        }
        VerticalDivider(color = line)
    } else Column {
        HorizontalDivider(color = line)
        BoxWithConstraints(Modifier.fillMaxWidth()) {
            val fits = entries.size * BarItem <= maxWidth.value
            val extent = navItemExtent(maxWidth.value - BarItem, pages.size, BarItem).dp
            Row {
                if (fits) entries.forEach { item(it, Modifier.weight(1f).heightIn(min = 64.dp)) }
                else {
                    Row(Modifier.weight(1f).horizontalScroll(rememberScrollState())) {
                        pages.forEach { item(it, Modifier.width(extent).heightIn(min = 64.dp)) }
                    }
                    item(entries.last(), Modifier.width(BarItem.dp).heightIn(min = 64.dp))
                }
            }
        }
    }
}

private const val RailItem = 56f
private const val BarItem = 64f

@Composable
private fun NavItem(e: NavEntry, selected: Boolean, modifier: Modifier, onClick: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    val view = remember { BringIntoViewRequester() }
    // Bir kare bekle: ray/çubuk yeni kurulduğunda öğe henüz yerleşmemiştir.
    LaunchedEffect(selected) { if (selected) { withFrameNanos { }; view.bringIntoView() } }
    Column(
        modifier.bringIntoViewRequester(view)
            .selectable(selected, role = Role.Tab, onClick = onClick)
            .semantics { e.badge?.let { contentDescription = "${e.title}, ${it.label}" } }
            .padding(horizontal = 4.dp, vertical = 4.dp),
        horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(2.dp, Alignment.CenterVertically),
    ) {
        Box(Modifier.size(width = 56.dp, height = 28.dp).background(if (selected) cs.secondaryContainer else Color.Transparent, CircleShape), contentAlignment = Alignment.Center) {
            BadgedBox(badge = {
                e.badge?.let {
                    Badge(containerColor = if (it.urgent) cs.error else cs.primary, contentColor = if (it.urgent) cs.onError else cs.onPrimary) {
                        Text(if (it.count > 99) "99+" else "${it.count}")
                    }
                }
            }) { BrandIcon(e.icon, size = 22.dp) }
        }
        Text(e.title, style = MaterialTheme.typography.labelMedium, color = if (selected) cs.onSurface else cs.onSurfaceVariant,
            maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}

/** Sayfanın üstündeki tek satırlık durum (bağlantı sorunu, güncelleme). Metne dokununca [onDetails] tamamını gösterir. */
@Composable
fun ShellStrip(icon: BrandIconDef, warn: Boolean, text: String, onDetails: () -> Unit, actions: @Composable RowScope.() -> Unit) {
    Surface(Modifier.fillMaxWidth(), shape = CardShape,
        color = if (warn) LocalStatus.current.warnContainer else MaterialTheme.colorScheme.primaryContainer.copy(alpha = 0.5f)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Row(Modifier.weight(1f).heightIn(min = 48.dp).clickable(onClickLabel = "Ayrıntıları göster", role = Role.Button, onClick = onDetails).padding(start = 12.dp, end = 4.dp),
                horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                BrandIcon(icon, size = 18.dp)
                Text(text, style = MaterialTheme.typography.bodySmall, maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
            actions()
        }
    }
}

@Composable
fun StripButton(label: String, enabled: Boolean = true, onClick: () -> Unit) =
    TextButton(onClick, Modifier.heightIn(min = 48.dp), enabled = enabled, contentPadding = PaddingValues(horizontal = 8.dp)) { Text(label, maxLines = 1) }
