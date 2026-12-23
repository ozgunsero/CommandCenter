package com.seroteknoloji.commandcenter.ui.shell

import androidx.compose.animation.core.tween
import androidx.compose.foundation.ScrollState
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
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.systemBars
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Badge
import androidx.compose.material3.BadgedBox
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.PlainTooltip
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TooltipAnchorPosition
import androidx.compose.material3.TooltipBox
import androidx.compose.material3.TooltipDefaults
import androidx.compose.material3.VerticalDivider
import androidx.compose.material3.rememberTooltipState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.ui.components.CardShape
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.widgets.PageSpec

/** Bu yükseklikten kısa pencere yatay telefondur: dikey alan widget'lara bırakılır. */
const val CompactHeightDp = 480f

/** Kısa ya da geniş pencerede gezinme solda (ray), diğerlerinde altta (çubuk) durur. */
fun usesRail(widthDp: Float, heightDp: Float) = heightDp < CompactHeightDp || widthDp >= 600f

/** [count] 0 ise sayısız nokta (örn. yeni sürüm). */
data class PageBadge(val count: Int, val label: String, val urgent: Boolean)

/** Sayfanın rozeti: uyarı widget'ı varsa etkin uyarılar, kuyruk widget'ı varsa süren aktarımlar. */
fun pageBadge(page: PageSpec, alerts: Int, transfers: Int): PageBadge? {
    val a = if (page.widgets.any { it.type == "alerts" }) alerts else 0
    val t = if (page.widgets.any { it.type == "queue" }) transfers else 0
    if (a + t == 0) return null
    return PageBadge(a + t, listOfNotNull("$a uyarı".takeIf { a > 0 }, "$t aktarım".takeIf { t > 0 }).joinToString(", "), urgent = a > 0)
}

/** "Tümü"nün rozeti: o an çubuğun dışında kalan sayfaların toplamı, yoksa yeni sürüm noktası. */
fun allBadge(hidden: List<PageBadge?>, update: Boolean): PageBadge? {
    val b = hidden.filterNotNull()
    if (b.isNotEmpty()) return PageBadge(b.sumOf { it.count }, b.joinToString(", ") { it.label }, b.any { it.urgent })
    return if (update) PageBadge(0, "güncelleme hazır", urgent = false) else null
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

/**
 * Gezinme: altta çubuk ya da solda ray. Bütün sayfalar yalnızca ikonla durur; sığmayanlara çubuk kaydırılarak ulaşılır.
 * "Tümü" ([onAll]) kaymaz, hep sondadır. Adı görmek için ikona basılı tutulur. [selected] null ise "Tümü" açıktır.
 */
@Composable
fun ShellNav(rail: Boolean, entries: List<NavEntry>, selected: String?, update: Boolean, onSelect: (String) -> Unit, onAll: () -> Unit) {
    val line = MaterialTheme.colorScheme.outlineVariant
    val scroll = rememberScrollState()
    var extent by remember { mutableIntStateOf(0) }      // bir öğenin boyu ve kayan alanın boyu (px)
    var viewport by remember { mutableIntStateOf(0) }
    val index = entries.indexOfFirst { it.id == selected }
    // Seçili sayfa (yana kaydırarak geçilse de) çubukta ortalanır; ilk açılışta kaymadan yerindedir.
    var placed by remember { mutableStateOf(false) }
    LaunchedEffect(index, extent, viewport, entries.size) {
        if (index < 0 || extent == 0) return@LaunchedEffect
        val to = extent * index - (viewport - extent) / 2
        if (placed) scroll.animateScrollTo(to, tween(200)) else { scroll.scrollTo(to); placed = true }
    }
    // Çubuğun dışında kalan sayfaların rozeti kaybolmasın: "Tümü"nde toplanır.
    val all by remember(entries, update) {
        derivedStateOf {
            val hidden = entries.filterIndexed { i, _ -> extent * i + extent / 2 !in scroll.value..scroll.value + viewport }
            NavEntry("", "Tümü", BrandIconData.pages, allBadge(hidden.map { it.badge }, update))
        }
    }
    val fade = MaterialTheme.colorScheme.surface
    val items: @Composable (Modifier) -> Unit = { m -> entries.forEach { e -> NavItem(e, e.id == selected, rail, m) { onSelect(e.id) } } }

    if (rail) Row(Modifier.fillMaxHeight()) {
        Column(Modifier.width(RailWidth)) {
            BoxWithConstraints(Modifier.weight(1f).edgeFade(scroll, vertical = true, fade)) {
                val h = navExtent(maxHeight.value, entries.size, min = 52f, max = 72f).dp
                with(LocalDensity.current) { SideEffect { extent = h.roundToPx(); viewport = maxHeight.roundToPx() } }
                Column(Modifier.fillMaxHeight().verticalScroll(scroll)) { items(Modifier.fillMaxWidth().height(h)) }
            }
            HorizontalDivider(Modifier.padding(horizontal = 12.dp), color = line)
            NavItem(all, selected == null, rail, Modifier.fillMaxWidth().height(56.dp), onAll)
        }
        VerticalDivider(color = line)
    } else Column {
        HorizontalDivider(color = line)
        Row(Modifier.height(BarHeight), verticalAlignment = Alignment.CenterVertically) {
            BoxWithConstraints(Modifier.weight(1f).edgeFade(scroll, vertical = false, fade)) {
                val w = navExtent(maxWidth.value, entries.size, min = 56f, max = Float.MAX_VALUE).dp
                with(LocalDensity.current) { SideEffect { extent = w.roundToPx(); viewport = maxWidth.roundToPx() } }
                Row(Modifier.fillMaxWidth().horizontalScroll(scroll)) { items(Modifier.width(w).height(BarHeight)) }
            }
            VerticalDivider(Modifier.padding(vertical = 12.dp), color = line)
            NavItem(all, selected == null, rail, Modifier.width(72.dp).height(BarHeight), onAll)
        }
    }
}

private val BarHeight = 56.dp
private val RailWidth = 64.dp

/**
 * Bir sayfa ikonuna düşen boy (dp). Hepsi [min] ile sığıyorsa alan eşit paylaşılır. Sığmıyorsa son görünen ikon yarım
 * kalır: arkasında sayfa olduğu kaydırmadan önce de belli olsun.
 */
fun navExtent(room: Float, count: Int, min: Float, max: Float): Float {
    if (count * min <= room) return (room / count).coerceAtMost(max)
    return room / ((room / min - 0.5f).toInt().coerceAtLeast(1) + 0.5f)
}

/** Kaydırılabilen yönün ucunu zemine karıştırır. */
private fun Modifier.edgeFade(scroll: ScrollState, vertical: Boolean, color: Color) = clipToBounds().drawWithContent {
    drawContent()
    val f = 20.dp.toPx(); val end = if (vertical) size.height else size.width
    fun brush(from: Float, to: Float) = listOf(Color.Transparent, color).let { if (vertical) Brush.verticalGradient(it, from, to) else Brush.horizontalGradient(it, from, to) }
    fun band(at: Float, b: Brush) = if (vertical) drawRect(b, Offset(0f, at), Size(size.width, f)) else drawRect(b, Offset(at, 0f), Size(f, size.height))
    if (scroll.canScrollForward) band(end - f, brush(end - f, end))
    if (scroll.canScrollBackward) band(0f, brush(f, 0f))
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun NavItem(e: NavEntry, selected: Boolean, rail: Boolean, modifier: Modifier, onClick: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    val where = if (rail) TooltipAnchorPosition.End else TooltipAnchorPosition.Above
    TooltipBox(TooltipDefaults.rememberTooltipPositionProvider(where), tooltip = { PlainTooltip { Text(e.title) } }, state = rememberTooltipState()) {
        Box(modifier.selectable(selected, role = Role.Tab, onClick = onClick)
            .semantics { contentDescription = listOfNotNull(e.title, e.badge?.label).joinToString(", ") }, contentAlignment = Alignment.Center) {
            Box(Modifier.size(width = 56.dp, height = 32.dp).background(if (selected) cs.secondaryContainer else Color.Transparent, CircleShape), contentAlignment = Alignment.Center) {
                BadgedBox(badge = {
                    e.badge?.let {
                        if (it.count == 0) Badge(containerColor = cs.primary)
                        else Badge(containerColor = if (it.urgent) cs.error else cs.primary, contentColor = if (it.urgent) cs.onError else cs.onPrimary) {
                            Text(if (it.count > 99) "99+" else "${it.count}")
                        }
                    }
                }) { BrandIcon(e.icon, size = 28.dp) }
            }
        }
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
                BrandIcon(icon, size = 22.dp)
                Text(text, style = MaterialTheme.typography.bodySmall, maxLines = 2, overflow = TextOverflow.Ellipsis)
            }
            actions()
        }
    }
}

@Composable
fun StripButton(label: String, enabled: Boolean = true, onClick: () -> Unit) =
    TextButton(onClick, Modifier.heightIn(min = 48.dp), enabled = enabled, contentPadding = PaddingValues(horizontal = 8.dp)) { Text(label, maxLines = 1) }
