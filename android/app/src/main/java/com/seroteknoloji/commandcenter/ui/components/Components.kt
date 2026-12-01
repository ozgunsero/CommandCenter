package com.seroteknoloji.commandcenter.ui.components

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedCard
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.PathEffect
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle

val CardShape = RoundedCornerShape(8.dp)

/** Gölgesiz, 1dp kenarlı kart (Swiss/minimal). */
@Composable
fun FlatCard(modifier: Modifier = Modifier, onClick: (() -> Unit)? = null, content: @Composable ColumnScope.() -> Unit) {
    val colors = CardDefaults.outlinedCardColors(containerColor = MaterialTheme.colorScheme.surfaceContainer)
    val border = BorderStroke(1.dp, MaterialTheme.colorScheme.outlineVariant)
    if (onClick != null) OutlinedCard(onClick = onClick, modifier = modifier, shape = CardShape, colors = colors, border = border) { Column(Modifier.padding(16.dp), content = content) }
    else OutlinedCard(modifier = modifier, shape = CardShape, colors = colors, border = border) { Column(Modifier.padding(16.dp), content = content) }
}

/** Durum: renk + şekil + metin (durum yalnızca renkle anlatılmaz). */
@Composable
fun StatusPill(role: String, text: String, modifier: Modifier = Modifier) {
    val color = LocalStatus.current.forRole(role)
    Row(modifier, verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        Box(Modifier.size(8.dp).clip(if (role == "warn" || role == "critical") RoundedCornerShape(1.dp) else CircleShape).background(color))
        Text(text, style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1)
    }
}

@Composable
fun SectionHeader(text: String, modifier: Modifier = Modifier, trailing: (@Composable () -> Unit)? = null) {
    Row(modifier.fillMaxWidth().padding(top = 8.dp).heightIn(min = 36.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(text, style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f).semantics { heading() })
        trailing?.invoke()
    }
}

@Composable
fun EmptyState(icon: BrandIconDef, title: String, body: String, modifier: Modifier = Modifier, actionLabel: String? = null, onAction: (() -> Unit)? = null) {
    Column(modifier.fillMaxWidth().padding(24.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(8.dp)) {
        BrandIcon(icon, size = 40.dp)
        Text(title, style = MaterialTheme.typography.titleMedium)
        Text(body, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
        if (actionLabel != null && onAction != null) { Spacer(Modifier.height(8.dp)); Button(onClick = onAction) { Text(actionLabel) } }
    }
}

/** Telemetri kartı: ikon + başlık + durum, büyük değer (tabular), ikincil satır, çizgi grafik. */
@Composable
fun MetricCard(
    icon: BrandIconDef, title: String, value: String, unit: String, secondary: String,
    role: String, status: String, history: List<Double?>, modifier: Modifier = Modifier,
    max: Double = 100.0, threshold: Double? = null,
) {
    FlatCard(modifier.semantics(mergeDescendants = true) { contentDescription = "$title $value $unit, $secondary, $status" }) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            BrandIcon(icon, size = 20.dp)
            Spacer(Modifier.width(8.dp))
            Text(title, style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f), maxLines = 1)
            StatusPill(role, status)
        }
        Row(Modifier.padding(top = 10.dp), verticalAlignment = Alignment.Bottom) {
            Text(value, style = MaterialTheme.typography.headlineMedium.merge(NumberStyle))
            Spacer(Modifier.width(4.dp))
            Text(unit, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(bottom = 5.dp))
        }
        Text(secondary, style = MaterialTheme.typography.bodySmall.merge(NumberStyle).copy(fontWeight = null), color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
        Sparkline(history, Modifier.fillMaxWidth().height(32.dp).padding(top = 8.dp), max, threshold)
    }
}

@Composable
fun Sparkline(values: List<Double?>, modifier: Modifier = Modifier, max: Double = 100.0, threshold: Double? = null) {
    val s = LocalStatus.current
    Canvas(modifier.clearAndSetSemantics { }) {
        val pts = values.takeLast(60)
        val top = maxOf(max, pts.filterNotNull().maxOrNull() ?: 0.0).coerceAtLeast(1e-9)
        val step = size.width / 59f
        fun y(v: Double) = size.height - 1f - (v.coerceIn(0.0, top) / top).toFloat() * (size.height - 2f)
        threshold?.takeIf { it < top }?.let { t ->
            drawLine(s.warn, Offset(0f, y(t)), Offset(size.width, y(t)), strokeWidth = 1.dp.toPx(), pathEffect = PathEffect.dashPathEffect(floatArrayOf(6f, 6f)))
        }
        val line = Path(); val fill = Path()
        var started = false; var firstX = 0f; var lastX = 0f
        pts.forEachIndexed { i, v ->
            if (v == null) return@forEachIndexed
            val x = i * step
            if (!started) { line.moveTo(x, y(v)); fill.moveTo(x, size.height); fill.lineTo(x, y(v)); firstX = x; started = true }
            else { line.lineTo(x, y(v)); fill.lineTo(x, y(v)) }
            lastX = x
        }
        if (started) {
            fill.lineTo(lastX, size.height); fill.lineTo(firstX, size.height); fill.close()
            drawPath(fill, s.chartLine.copy(alpha = 0.10f))
            drawPath(line, s.chartLine, style = Stroke(width = 1.5.dp.toPx()))
        }
    }
}

/** Liste satırı: ikon, başlık/alt satır, sağda içerik; en az 56dp yükseklik. */
@Composable
fun ListRow(icon: BrandIconDef?, title: String, subtitle: String?, modifier: Modifier = Modifier, titleLines: Int = 1, trailing: (@Composable () -> Unit)? = null) {
    Row(modifier.fillMaxWidth().heightIn(min = 56.dp).padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        if (icon != null) { BrandIcon(icon, size = 22.dp); Spacer(Modifier.width(14.dp)) }
        Column(Modifier.weight(1f)) {
            Text(title, style = MaterialTheme.typography.bodyLarge, maxLines = titleLines, overflow = TextOverflow.Ellipsis)
            if (!subtitle.isNullOrBlank()) Text(subtitle, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 2, overflow = TextOverflow.Ellipsis)
        }
        trailing?.let { Spacer(Modifier.width(8.dp)); it() }
    }
}

@Composable
fun InfoBanner(role: String, title: String, body: String?, modifier: Modifier = Modifier, action: (@Composable () -> Unit)? = null) {
    val s = LocalStatus.current
    val bg = when (role) { "warn", "critical" -> s.warnContainer; "ok" -> s.okContainer; else -> MaterialTheme.colorScheme.primaryContainer.copy(alpha = 0.5f) }
    Card(modifier.fillMaxWidth(), shape = CardShape, colors = CardDefaults.cardColors(containerColor = bg)) {
        Row(Modifier.padding(PaddingValues(14.dp)), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.width(3.dp).height(36.dp).background(s.forRole(role)))
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text(title, style = MaterialTheme.typography.titleSmall)
                if (body != null) Text(body, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            action?.invoke()
        }
    }
}
