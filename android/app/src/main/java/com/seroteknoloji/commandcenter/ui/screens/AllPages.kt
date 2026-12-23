package com.seroteknoloji.commandcenter.ui.screens

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Check
import androidx.compose.material3.AssistChip
import androidx.compose.material3.Badge
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.shell.PageBadge
import com.seroteknoloji.commandcenter.ui.widgets.LayoutRules
import com.seroteknoloji.commandcenter.ui.widgets.PageGrid
import com.seroteknoloji.commandcenter.ui.widgets.PageSpec
import com.seroteknoloji.commandcenter.ui.widgets.WidgetCatalog
import com.seroteknoloji.commandcenter.ui.widgets.WidgetShape
import com.seroteknoloji.commandcenter.ui.widgets.WidgetSpec
import com.seroteknoloji.commandcenter.ui.widgets.pageIcon

private val Gap = 8.dp

/** Önizleme sütunları: telefonda dikeyde 3, yatayda 4 (gezinmedeki ilk dört sayfa tek sırada); tablette genişliğe göre artar. */
fun previewColumns(widthDp: Float, landscape: Boolean): Int =
    if (landscape) (widthDp / 190f).toInt().coerceIn(4, 6) else (widthDp / 150f).toInt().coerceIn(3, 6)

/**
 * "Tümü": PC seçimi, bütün sayfaların önizlemesi ve ayar düğmeleri. Güç gibi sabittir; PC'deki düzenden kaldırılamaz.
 * Önizlemeler düzenden çizilir, düzen değişince kendiliğinden değişir.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun AllPagesScreen(
    profiles: List<PcProfile>, activePc: String?, pages: List<PageSpec>, current: Int, badges: List<PageBadge?>, updateVersion: String?,
    onSelectPc: (String) -> Unit, onAddPc: () -> Unit, onOpenPage: (Int) -> Unit, onOpenSettings: (SettingsSection) -> Unit,
) {
    BoxWithConstraints(Modifier.fillMaxSize()) {
        val landscape = maxWidth > maxHeight
        val columns = previewColumns(maxWidth.value, landscape)
        // Kısa içerikte ayar düğmeleri başparmağın altında, sayfanın dibinde durur; uzunsa sayfa kayar.
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).heightIn(min = maxHeight).padding(horizontal = 12.dp, vertical = Gap),
            verticalArrangement = Arrangement.SpaceBetween) {
            Column(Modifier.padding(bottom = 12.dp), verticalArrangement = Arrangement.spacedBy(Gap)) {
                FlowRow(horizontalArrangement = Arrangement.spacedBy(Gap)) {
                    profiles.forEach { p ->
                        val on = p.pcId == activePc
                        FilterChip(on, onClick = { if (!on) onSelectPc(p.pcId) }, label = { Text(p.pcName, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(vertical = 8.dp)) },
                            leadingIcon = { if (on) Icon(Icons.Filled.Check, null, Modifier.size(18.dp)) else BrandIcon(BrandIconData.monitor, size = 18.dp) })
                    }
                    AssistChip(onAddPc, label = { Text("PC ekle", maxLines = 1, modifier = Modifier.padding(vertical = 8.dp)) }, leadingIcon = { Icon(Icons.Filled.Add, null, Modifier.size(18.dp)) })
                }
                pages.withIndex().chunked(columns).forEach { row ->
                    Row(horizontalArrangement = Arrangement.spacedBy(Gap)) {
                        row.forEach { (i, p) -> PageCard(p, if (landscape) PageGrid.Landscape else PageGrid.Portrait, i == current, badges.getOrNull(i), Modifier.weight(1f)) { onOpenPage(i) } }
                        repeat(columns - row.size) { Spacer(Modifier.weight(1f)) }
                    }
                }
            }
            Column(verticalArrangement = Arrangement.spacedBy(Gap)) {
                SettingsSection.entries.chunked(if (landscape) 4 else 2).forEach { row ->
                    Row(horizontalArrangement = Arrangement.spacedBy(Gap)) {
                        row.forEach { s -> SettingsButton(s, updateVersion.takeIf { s == SettingsSection.Update }, Modifier.weight(1f)) { onOpenSettings(s) } }
                    }
                }
            }
        }
    }
}

@Composable
private fun SettingsButton(s: SettingsSection, news: String?, modifier: Modifier, onClick: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    Surface(onClick, modifier.semantics { role = Role.Button }, shape = WidgetShape, color = cs.surfaceContainerHigh) {
        Row(Modifier.heightIn(min = 52.dp).padding(horizontal = 8.dp, vertical = 6.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            BrandIcon(s.icon, size = 22.dp)
            Column(Modifier.weight(1f)) {
                Text(s.title, style = MaterialTheme.typography.labelLarge, maxLines = 2, overflow = TextOverflow.Ellipsis)
                if (news != null) Text("$news hazır", style = MaterialTheme.typography.labelMedium, color = cs.primary, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            if (news != null) Badge(containerColor = cs.primary)
        }
    }
}

@Composable
private fun PageCard(page: PageSpec, grid: PageGrid, current: Boolean, badge: PageBadge?, modifier: Modifier, onClick: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    val label = listOfNotNull("${page.title} sayfası", "açık".takeIf { current }, badge?.label).joinToString(", ")
    Surface(onClick, modifier.semantics { role = Role.Button; contentDescription = label }, shape = WidgetShape, color = cs.surfaceContainer,
        border = if (current) BorderStroke(2.dp, cs.primary) else BorderStroke(1.dp, cs.outlineVariant)) {
        Column(Modifier.padding(6.dp).clearAndSetSemantics { }) {
            PagePreview(page, grid)
            Row(Modifier.fillMaxWidth().heightIn(min = 28.dp).padding(top = 4.dp, start = 2.dp), verticalAlignment = Alignment.CenterVertically) {
                BrandIcon(pageIcon(page.icon), size = 16.dp)
                Spacer(Modifier.width(6.dp))
                Text(page.title, style = MaterialTheme.typography.labelMedium, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
                if (badge != null && badge.count > 0) Badge(containerColor = if (badge.urgent) cs.error else cs.primary, contentColor = if (badge.urgent) cs.onError else cs.onPrimary) { Text("${badge.count}") }
            }
        }
    }
}

/** Göstergeler neyi ölçtüğünü, diğerleri türünün ikonunu gösterir. Tanınmayan (daha yeni) widget da yerini belli eder. */
private fun widgetIcon(w: WidgetSpec): BrandIconDef = when (if (w.type == "gauge") w.options["source"] else null) {
    "cpu" -> BrandIconData.cpu; "gpu" -> BrandIconData.gpu; "ram" -> BrandIconData.ram; "disk" -> BrandIconData.disk
    else -> WidgetCatalog.find(w.type)?.icon ?: BrandIconData.apps
}

@Composable
private fun PagePreview(page: PageSpec, grid: PageGrid) {
    val cs = MaterialTheme.colorScheme
    val placed = remember(page, grid) { LayoutRules.placed(page, grid) }
    BoxWithConstraints(Modifier.fillMaxWidth().aspectRatio(if (grid == PageGrid.Portrait) 0.62f else 2.2f).background(cs.surfaceContainerHighest, RoundedCornerShape(8.dp)).padding(3.dp)) {
        val cw = maxWidth / grid.cols; val ch = maxHeight / grid.rows
        if (placed.isEmpty()) Text("Boş", style = MaterialTheme.typography.labelMedium, color = cs.onSurfaceVariant, modifier = Modifier.align(Alignment.Center))
        placed.forEach { (w, r) ->
            val width = cw * r.w - 2.dp; val height = ch * r.h - 2.dp
            Box(Modifier.offset(cw * r.x + 1.dp, ch * r.y + 1.dp).size(width, height)
                .background(cs.surface, RoundedCornerShape(4.dp)).border(1.dp, cs.outlineVariant, RoundedCornerShape(4.dp)), contentAlignment = Alignment.Center) {
                val icon: Dp = minOf(width, height, 20.dp) - 4.dp
                if (icon >= 10.dp) BrandIcon(widgetIcon(w), size = icon)
            }
        }
    }
}
