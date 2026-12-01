package com.seroteknoloji.commandcenter.ui.components

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import kotlin.math.cos
import kotlin.math.sin

private const val START = 150f   // derece; 0 = sağ, saat yönünde
private const val SWEEP = 240f

/**
 * Panel ikonundaki ibreli göstergenin büyük hali: 240° yay, mavi dolum, turuncu ibre ve göbek.
 * Eşik verildiyse eşikten sona kadar soluk turuncu bölge ve eşik işareti çizilir; değer eşiği aşınca yay turuncuya döner.
 * Değer ve eşik her zaman yazıyla da gösterilir (durum yalnızca renge bırakılmaz).
 */
@Composable
fun Gauge(
    value: Double?, max: Double, threshold: Double?, modifier: Modifier = Modifier,
    valueText: String, unit: String,
) {
    val s = LocalStatus.current
    val track = MaterialTheme.colorScheme.outlineVariant
    val hubRing = MaterialTheme.colorScheme.surfaceContainer
    val fraction = ((value ?: 0.0) / max).coerceIn(0.0, 1.0).toFloat()
    val animated by animateFloatAsState(fraction, tween(400), label = "gauge")
    val over = value != null && threshold != null && value >= threshold
    val arcColor = if (over) s.warn else s.brandPrimary

    Box(modifier.aspectRatio(1.18f), contentAlignment = Alignment.Center) {
        Canvas(Modifier.fillMaxWidth().aspectRatio(1.18f).clearAndSetSemantics { }) {
            val stroke = size.minDimension * 0.075f
            val diameter = minOf(size.width, size.height * 1.18f) - stroke
            val topLeft = Offset((size.width - diameter) / 2f, stroke / 2f + size.height * 0.02f)
            val arcSize = Size(diameter, diameter)
            val center = Offset(topLeft.x + diameter / 2f, topLeft.y + diameter / 2f)
            val radius = diameter / 2f

            drawArc(track, START, SWEEP, false, topLeft, arcSize, style = Stroke(stroke, cap = StrokeCap.Round))
            threshold?.takeIf { it < max }?.let { t ->
                val tf = (t / max).toFloat()
                // Eşik bölgesi (soluk turuncu) ve eşik işareti
                drawArc(s.warn.copy(alpha = 0.22f), START + SWEEP * tf, SWEEP * (1 - tf), false, topLeft, arcSize, style = Stroke(stroke, cap = StrokeCap.Butt))
                val a = Math.toRadians((START + SWEEP * tf).toDouble())
                val inner = radius - stroke * 0.95f; val outer = radius + stroke * 0.95f
                drawLine(s.warn, Offset(center.x + inner * cos(a).toFloat(), center.y + inner * sin(a).toFloat()),
                    Offset(center.x + outer * cos(a).toFloat(), center.y + outer * sin(a).toFloat()), strokeWidth = stroke * 0.28f, cap = StrokeCap.Round)
            }
            if (value != null && animated > 0f)
                drawArc(arcColor, START, SWEEP * animated, false, topLeft, arcSize, style = Stroke(stroke, cap = StrokeCap.Round))

            // İbre (ikondaki gibi turuncu) ve göbek
            if (value != null) {
                val a = Math.toRadians((START + SWEEP * animated).toDouble())
                val len = radius * 0.62f
                drawLine(s.brandAccent, center, Offset(center.x + len * cos(a).toFloat(), center.y + len * sin(a).toFloat()),
                    strokeWidth = stroke * 0.42f, cap = StrokeCap.Round)
            }
            drawCircle(hubRing, radius = stroke * 0.95f, center = center)
            drawCircle(s.brandAccent, radius = stroke * 0.62f, center = center)
        }
        // Değer: göbeğin altında, yayın açık kısmında
        Row(Modifier.align(Alignment.BottomCenter).offset(y = (-2).dp), verticalAlignment = Alignment.Bottom) {
            Text(valueText, style = MaterialTheme.typography.headlineSmall.merge(NumberStyle), maxLines = 1)
            if (unit.isNotEmpty()) {
                Spacer(Modifier.width(2.dp))
                Text(unit, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(bottom = 3.dp))
            }
        }
    }
}

/** Gösterge kartı: başlık + durum, gösterge, ikincil satır ve eşik metni. */
@Composable
fun GaugeCard(
    icon: BrandIconDef, title: String, value: Double?, max: Double, threshold: Double?,
    valueText: String, unit: String, secondary: String, role: String, status: String,
    a11y: String, modifier: Modifier = Modifier,
) {
    FlatCard(modifier.semantics(mergeDescendants = true) { contentDescription = a11y }) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            BrandIcon(icon, size = 18.dp)
            Spacer(Modifier.width(6.dp))
            Text(title, style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f), maxLines = 1, overflow = TextOverflow.Ellipsis)
            StatusPill(role, status)
        }
        Gauge(value, max, threshold, Modifier.fillMaxWidth().padding(top = 6.dp), valueText, unit)
        Text(secondary, style = MaterialTheme.typography.bodySmall.merge(NumberStyle).copy(fontWeight = null),
            color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis,
            modifier = Modifier.align(Alignment.CenterHorizontally).padding(top = 4.dp))
    }
}
