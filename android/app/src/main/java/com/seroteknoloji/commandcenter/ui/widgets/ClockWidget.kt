package com.seroteknoloji.commandcenter.ui.widgets

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.drawText
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import kotlinx.coroutines.delay
import java.time.LocalDateTime
import java.time.LocalTime
import java.time.format.DateTimeFormatter
import java.util.Locale
import kotlin.math.cos
import kotlin.math.sin

/** Saat. Görünümler PC'deki listede gruplu durur (contracts/widgets-v1.json); burada yalnızca çizilir. */
val ClockWidgets: List<WidgetDef> = listOf(
    WidgetDef("clock", "Saat", "Telefonun saati ve tarihi.", BrandIconData.history, WidgetCategory.Clock, CellSize(2, 2), needsConnection = false,
        options = listOf(WidgetOption("look", "Görünüm", "digital", listOf(
            "digital" to "Sade", "digital-seconds" to "Saniyeli", "digital-stacked" to "Üst üste", "digital-cards" to "Kartlı",
            "analog" to "Klasik", "analog-minimal" to "Yalın", "analog-numbers" to "Rakamlı", "analog-rings" to "Halka",
        )))) { ClockWidget() },
)

private val Ticking = setOf("digital-seconds", "analog", "analog-numbers")
private val Turkish = Locale.forLanguageTag("tr-TR")
private val ClockTime = DateTimeFormatter.ofPattern("HH:mm", Turkish)
private val ClockSeconds = DateTimeFormatter.ofPattern("HH:mm:ss", Turkish)
private val ClockHour = DateTimeFormatter.ofPattern("HH", Turkish)
private val ClockMinute = DateTimeFormatter.ofPattern("mm", Turkish)
private val ClockDate = DateTimeFormatter.ofPattern("d MMMM EEEE", Turkish)
private val ClockDateShort = DateTimeFormatter.ofPattern("d MMM EEE", Turkish)
private val ClockDay = DateTimeFormatter.ofPattern("EEEE", Turkish)
private val ClockDayMonth = DateTimeFormatter.ofPattern("d MMMM", Turkish)

/** Telefonun saati; her [periodMs] başında (dakika ya da saniye) yenilenir, uygulama görünmüyorken durur. */
@Composable
internal fun rememberNow(periodMs: Long = 60_000): LocalDateTime {
    var now by remember { mutableStateOf(LocalDateTime.now()) }
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    LaunchedEffect(lifecycle, periodMs) {
        lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            while (true) { now = LocalDateTime.now(); delay(periodMs - System.currentTimeMillis() % periodMs) }
        }
    }
    return now
}

/** Akrep, yelkovan ve saniye kolunun 12'den saat yönüne açısı (derece). */
internal fun clockAngles(t: LocalTime): Triple<Float, Float, Float> =
    Triple((t.hour % 12) * 30f + t.minute / 2f, t.minute * 6f, t.second * 6f)

@Composable
private fun WidgetScope.ClockWidget() {
    val look = option("look")
    val now = rememberNow(if (look in Ticking) 1_000 else 60_000)
    // Saniyeler okunmaz: ekran okuyucu her saniye yeni bir şey duymasın.
    BoxWithConstraints(Modifier.clearAndSetSemantics { contentDescription = "Saat ${ClockTime.format(now)}, ${ClockDate.format(now)}" }) {
        val pad = 8.dp
        val width = maxWidth - pad * 2
        val height = maxHeight - pad * 2
        val dateSpace = 20.dp * LocalDensity.current.fontScale
        WidgetCard(padding = pad) {
            if (look.startsWith("analog")) AnalogClock(now, look, width, height)
            else Column(Modifier.fillMaxSize(), Arrangement.Center, Alignment.CenterHorizontally) {
                val room = height - dateSpace
                when (look) {
                    "digital-seconds" -> Digits(ClockSeconds.format(now), minOf(width / 4.7f, room / 1.2f, 96.dp))
                    "digital-stacked" -> {
                        val size = minOf(width / 1.5f, room / 2.5f, 120.dp)      // yazı tipinin satırı 1,21 em'den kısa olamaz
                        Digits(ClockHour.format(now), size)
                        Digits(ClockMinute.format(now), size, LocalStatus.current.brandPrimary)
                    }
                    "digital-cards" -> CardDigits(now, width, room - 4.dp)
                    // "23:59" yaklaşık üç harf boyu genişliktedir.
                    else -> Digits(ClockTime.format(now), minOf(width / 3, room / 1.2f, 96.dp))
                }
                DateLine(now, width)
            }
        }
    }
}

@Composable
private fun DateLine(now: LocalDateTime, width: Dp) = Text(
    (if (width >= 150.dp * LocalDensity.current.fontScale) ClockDate else ClockDateShort).format(now),
    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis,
)

/** Boyu hücreden gelen rakamlar; yazı ölçeği büyüyünce de hücreden taşmaz. */
@Composable
private fun Digits(text: String, size: Dp, color: Color = Color.Unspecified) = Text(
    text, maxLines = 1, softWrap = false, color = color,
    style = MaterialTheme.typography.displaySmall.merge(NumberStyle).copy(fontSize = with(LocalDensity.current) { size.toSp() }, lineHeight = 1.2.em),
)

@Composable
private fun CardDigits(now: LocalDateTime, width: Dp, room: Dp) {
    val cs = MaterialTheme.colorScheme
    val card = minOf((width - 6.dp) / 2, 120.dp)
    val height = minOf(room, card * 1.15f)
    val size = minOf(card / 1.5f, height / 1.25f)
    Row(Modifier.padding(bottom = 4.dp), Arrangement.spacedBy(6.dp)) {
        for (part in listOf(ClockHour, ClockMinute)) Box(Modifier.size(card, height).background(cs.surfaceContainerHighest, RoundedCornerShape(8.dp)), Alignment.Center) {
            Digits(part.format(now), size)
            Box(Modifier.fillMaxWidth().height(1.dp).background(cs.surfaceContainer))      // yaprağın katı
        }
    }
}

@Composable
private fun AnalogClock(now: LocalDateTime, look: String, width: Dp, height: Dp) {
    val face = minOf(width, height)
    // Yana doğru yer kalıyorsa boş durmasın: gün ve tarih yazar.
    val beside = width - face >= 72.dp * LocalDensity.current.fontScale
    Row(Modifier.fillMaxSize(), if (beside) Arrangement.spacedBy(12.dp) else Arrangement.Center, Alignment.CenterVertically) {
        ClockFace(now.toLocalTime(), look, Modifier.size(face), face)
        if (beside) Column(Modifier.weight(1f)) {
            Text(ClockDay.format(now), style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(ClockDayMonth.format(now), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

@Composable
private fun ClockFace(time: LocalTime, look: String, modifier: Modifier, diameter: Dp) {
    val cs = MaterialTheme.colorScheme
    val brand = LocalStatus.current
    val measurer = rememberTextMeasurer()
    val style: TextStyle = MaterialTheme.typography.titleSmall.merge(NumberStyle)
    val (hour, minute, second) = clockAngles(time)
    Canvas(modifier) {
        val r = size.minDimension / 2
        fun text(s: String, at: Offset, em: Float, color: Color) {
            val t = measurer.measure(s, style.copy(fontSize = em.toSp(), lineHeight = 1.em, color = color))
            drawText(t, topLeft = at - Offset(t.size.width / 2f, t.size.height / 2f))
        }
        when (look) {
            "analog-rings" -> {
                ring(r * 0.93f, r * 0.12f, minute, brand.brandPrimary, cs.outlineVariant)
                ring(r * 0.74f, r * 0.12f, hour, brand.brandAccent, cs.outlineVariant)
                text(ClockTime.format(time), center, r * 0.42f, cs.onSurface)
            }
            "analog-minimal" -> {
                for (i in 0 until 12 step 3) drawCircle(cs.onSurfaceVariant, r * 0.045f, polar(i * 30f, r * 0.9f))
                hand(hour, r * 0.5f, r * 0.12f, cs.onSurface)
                hand(minute, r * 0.78f, r * 0.08f, brand.brandPrimary)
                drawCircle(brand.brandAccent, r * 0.08f)
            }
            else -> {
                val numbers = look == "analog-numbers"
                drawCircle(cs.outlineVariant, r * 0.975f, style = Stroke(r * 0.04f))
                if (numbers) {
                    // Küçük kadranda on iki rakam okunmaz: dördü kalır.
                    val step = if (diameter >= 110.dp) 1 else 3
                    for (i in step..12 step step) text("$i", polar(i * 30f, r * 0.78f), r * if (step == 1) 0.2f else 0.26f, cs.onSurface)
                } else for (i in 0 until 12) {
                    val quarter = i % 3 == 0
                    drawLine(if (quarter) cs.onSurface else cs.onSurfaceVariant, polar(i * 30f, r * if (quarter) 0.74f else 0.8f), polar(i * 30f, r * 0.88f), r * if (quarter) 0.05f else 0.03f, StrokeCap.Round)
                }
                hand(hour, r * 0.46f, r * 0.08f, cs.onSurface)
                hand(minute, r * if (numbers) 0.62f else 0.7f, r * 0.055f, brand.brandPrimary)
                drawLine(brand.brandAccent, polar(second + 180, r * 0.16f), polar(second, r * 0.76f), r * 0.025f, StrokeCap.Round)
                drawCircle(brand.brandAccent, r * 0.06f)
            }
        }
    }
}

private fun DrawScope.polar(degrees: Float, radius: Float): Offset {
    val a = Math.toRadians(degrees.toDouble())
    return center + Offset((sin(a) * radius).toFloat(), (-cos(a) * radius).toFloat())
}

private fun DrawScope.hand(degrees: Float, length: Float, width: Float, color: Color) = drawLine(color, center, polar(degrees, length), width, StrokeCap.Round)

private fun DrawScope.ring(radius: Float, width: Float, sweep: Float, color: Color, track: Color) {
    val at = center - Offset(radius, radius); val box = Size(radius * 2, radius * 2)
    drawArc(track, 0f, 360f, false, at, box, style = Stroke(width))
    drawArc(color, -90f, sweep.coerceAtLeast(1f), false, at, box, style = Stroke(width, cap = StrokeCap.Round))
}
