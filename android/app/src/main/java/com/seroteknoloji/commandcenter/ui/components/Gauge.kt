package com.seroteknoloji.commandcenter.ui.components

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.size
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
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import kotlin.math.cos
import kotlin.math.sin

private const val START = 150f   // derece; 0 = sağ, saat yönünde
private const val SWEEP = 240f
private const val ASPECT = 1.18f   // en / boy: yay ve altındaki değer bu kutuya tam oturur

/**
 * Panel ikonundaki ibreli göstergenin büyük hali: 240° yay, mavi dolum, turuncu ibre ve göbek.
 * Eşik verildiyse eşikten sona kadar soluk turuncu bölge ve eşik işareti çizilir; değer eşiği aşınca yay turuncuya döner.
 * Değer ve eşik her zaman yazıyla da gösterilir (durum yalnızca renge bırakılmaz).
 * Verilen alana hem en hem boy olarak sığan en büyük göstergeyi çizer; yazılar da onunla ölçeklenir.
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

    BoxWithConstraints(modifier, contentAlignment = Alignment.Center) {
        val h = minOf(maxHeight, maxWidth / ASPECT)
        Box(Modifier.size(h * ASPECT, h)) {
            Canvas(Modifier.fillMaxSize().clearAndSetSemantics { }) {
                val stroke = size.height * 0.075f
                val diameter = size.width - stroke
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
            // Değer: göbeğin altında, yayın açık kısmında. Boyu yazı tipi ölçeğinden değil göstergeden gelir; yoksa ibreye biner.
            val type = MaterialTheme.typography
            val (valueSize, unitSize) = with(LocalDensity.current) { (h * 0.26f).toSp() to maxOf(h * 0.14f, 10.dp).toSp() }
            Row(Modifier.align(Alignment.BottomCenter), horizontalArrangement = Arrangement.spacedBy(2.dp)) {
                Text(valueText, style = type.headlineSmall.merge(NumberStyle).copy(fontSize = valueSize, lineHeight = 1.2.em), maxLines = 1, modifier = Modifier.alignByBaseline())
                if (unit.isNotEmpty())
                    Text(unit, style = type.bodySmall.copy(fontSize = unitSize, lineHeight = 1.2.em), color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, modifier = Modifier.alignByBaseline())
            }
        }
    }
}
