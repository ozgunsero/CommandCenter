package com.seroteknoloji.commandcenter.ui.widgets

import android.os.SystemClock
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.systemGestureExclusion
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Fullscreen
import androidx.compose.material.icons.filled.FullscreenExit
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material.icons.filled.KeyboardArrowUp
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.withFrameMillis
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.changedToDownIgnoreConsumed
import androidx.compose.ui.input.pointer.changedToUpIgnoreConsumed
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.PointerInput
import com.seroteknoloji.commandcenter.protocol.PointerState
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.plus

/** Fareyi yöneten widget'lar. */
val PointerWidgets: List<WidgetDef> = listOf(
    WidgetDef("touchpad", "Touchpad", "Fareyi telefondan yönetir: sürükleme, tıklama ve kaydırma. Bütün ekranlarda çalışır.", BrandIconData.touchpad, WidgetCategory.Control,
        CellSize(4, 3), scope = Scopes.INPUT_CONTROL, cap = "pointer", options = listOf(
            WidgetOption("speed", "İmleç hızı", "normal", listOf("slow" to "Yavaş", "normal" to "Normal", "fast" to "Hızlı")),
            WidgetOption("scroll", "Kaydırma yönü", "natural", listOf("natural" to "İçerik parmağı izler", "wheel" to "Fare tekerleği gibi")),
        )) { Touchpad() },
)

private val PadShape = RoundedCornerShape(8.dp)
private fun now() = SystemClock.uptimeMillis()

@Composable
private fun WidgetScope.Touchpad() {
    val haptic = LocalHapticFeedback.current
    var reply by remember { mutableStateOf<PointerState?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    var busy by remember { mutableStateOf(false) }          // kare döngüsü çalışıyor
    var holding by remember { mutableStateOf(false) }
    val speed = when (option("speed")) { "slow" -> 0.6f; "fast" -> 1.6f; else -> 1f }
    val natural = option("scroll") != "wheel"

    // Widget kapanırken gönderilen "düğmeyi bırak" iptal edilmesin diye bağlantı uygulamanın kapsamında yaşar.
    val link = remember(graph) {
        val scope: CoroutineScope = graph.scope + Dispatchers.Main.immediate
        PointerLink(scope, { graph.connections.call<PointerInput, PointerState>(Ops.INPUT_POINTER, it, 3_000) }) { r ->
            r.onSuccess { reply = it; error = null }.onFailure { error = it.message ?: "PC yanıt vermedi" }
        }
    }
    val engine = remember(link, speed, natural) {
        TouchpadEngine(speed, natural, link::send) {
            haptic.performHapticFeedback(when (it) {
                TouchpadEngine.Feel.Click -> HapticFeedbackType.VirtualKey
                TouchpadEngine.Feel.RightClick -> HapticFeedbackType.ContextClick
                TouchpadEngine.Feel.Drag -> HapticFeedbackType.LongPress
            })
        }
    }
    fun wake() { busy = engine.active; holding = engine.holding }
    DisposableEffect(engine) { onDispose { engine.reset(now()) } }
    LifecycleEventEffect(Lifecycle.Event.ON_STOP) { engine.reset(now()); wake() }
    LaunchedEffect(engine) {
        while (true) {
            snapshotFlow { busy }.first { it }
            while (engine.active) withFrameMillis { engine.frame(now()); holding = engine.holding }
            wake()
        }
    }

    WidgetCard(padding = 8.dp) {
        BoxWithConstraints(Modifier.fillMaxSize()) {
            val buttons = maxHeight >= 140.dp
            Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Pad(engine, ::wake, holding, error, reply, Modifier.weight(1f))
                if (buttons) Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    MouseButton("Sol tık", "left", engine, ::wake, Modifier.weight(1f))
                    MouseButton("Sağ tık", "right", engine, ::wake, Modifier.weight(1f))
                    IconButton(onClick = { setExpanded(!expanded) }) {
                        Icon(if (expanded) Icons.Filled.FullscreenExit else Icons.Filled.Fullscreen, if (expanded) "Touchpad'i küçült" else "Touchpad'i büyüt")
                    }
                }
            }
        }
    }
}

@Composable
private fun Pad(engine: TouchpadEngine, wake: () -> Unit, holding: Boolean, error: String?, reply: PointerState?, modifier: Modifier) {
    val cs = MaterialTheme.colorScheme
    val onWake by rememberUpdatedState(wake)
    val problem = error ?: "Bu pencere yönetici olarak çalışıyor. Windows, telefondan gelen tıklamayı ona iletmez.".takeIf { reply?.blocked == true }
    Surface(modifier.fillMaxWidth(), shape = PadShape, color = cs.surfaceContainerHighest, border = BorderStroke(if (holding) 2.dp else 1.dp, if (holding) cs.primary else cs.outlineVariant)) {
        Box(Modifier.fillMaxSize()
            .systemGestureExclusion()
            .semantics { contentDescription = "Touchpad. Sürükleyince imleç gider, dokununca tıklar, iki parmakla kaydırır." }
            .pointerInput(engine) {
                val barWidth = BarWidth.toPx()
                awaitPointerEventScope {
                    while (true) {
                        for (c in awaitPointerEvent().changes) {
                            val (x, y) = c.position.run { this.x / density to this.y / density }
                            when {
                                c.changedToDownIgnoreConsumed() -> if (!c.isConsumed) engine.down(c.id.value, x, y, c.uptimeMillis, bar = c.position.x > size.width - barWidth)
                                c.changedToUpIgnoreConsumed() -> { engine.move(c.id.value, x, y, c.uptimeMillis); engine.up(c.id.value, c.uptimeMillis, cancelled = c.isConsumed) }
                                else -> engine.move(c.id.value, x, y, c.uptimeMillis)
                            }
                            c.consume()          // sayfa kaydırması touchpad'in parmağını almasın
                        }
                        onWake()
                    }
                }
            }
        ) {
            Row(Modifier.fillMaxSize()) {
                BoxWithConstraints(Modifier.weight(1f).fillMaxHeight().padding(8.dp)) {
                    val status = listOfNotNull(reply?.takeIf { it.screens > 1 && it.screen > 0 }?.let { "Ekran ${it.screen}" }, "Basılı tutuluyor".takeIf { holding }).joinToString(" · ")
                    if (status.isNotEmpty()) Text(status, Modifier.align(Alignment.TopStart), style = MaterialTheme.typography.labelMedium, color = cs.onSurfaceVariant, maxLines = 1)
                    val hint = if (maxHeight >= 150.dp) "Sürükleyin: imleç · Dokunun: tıklama\nBasılı tutup sürükleyin: taşıma\nİki parmak: kaydırma · İki parmakla dokunun: sağ tık" else null
                    Column(Modifier.align(Alignment.Center).padding(top = 16.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        if (problem != null) Text(problem, Modifier.semantics { liveRegion = LiveRegionMode.Polite }, style = MaterialTheme.typography.bodyMedium, color = cs.error, textAlign = TextAlign.Center, maxLines = 4, overflow = TextOverflow.Ellipsis)
                        else {
                            BrandIcon(BrandIconData.touchpad, size = 24.dp)
                            if (hint != null) Text(hint, style = MaterialTheme.typography.bodySmall, color = cs.onSurfaceVariant, textAlign = TextAlign.Center)
                        }
                    }
                }
                Column(Modifier.width(BarWidth).fillMaxHeight().padding(vertical = 8.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.SpaceBetween) {
                    Icon(Icons.Filled.KeyboardArrowUp, null, tint = cs.onSurfaceVariant)
                    Surface(Modifier.width(4.dp).weight(1f).padding(vertical = 4.dp), shape = RoundedCornerShape(2.dp), color = cs.outlineVariant) {}
                    Icon(Icons.Filled.KeyboardArrowDown, null, tint = cs.onSurfaceVariant)
                }
            }
        }
    }
}

private val BarWidth = 48.dp

/** Basılı tutulabilen fare düğmesi: basılıyken öbür parmak touchpad'de gezinirse sürükler. */
@Composable
private fun MouseButton(label: String, button: String, engine: TouchpadEngine, wake: () -> Unit, modifier: Modifier) {
    val cs = MaterialTheme.colorScheme
    val haptic = LocalHapticFeedback.current
    val onWake by rememberUpdatedState(wake)
    var pressed by remember { mutableStateOf(false) }
    fun set(on: Boolean) {
        pressed = on
        if (on) { engine.press(button, now()); haptic.performHapticFeedback(HapticFeedbackType.VirtualKey) } else engine.release(button, now())
        onWake()
    }
    Surface(modifier.height(48.dp).semantics(mergeDescendants = true) { role = Role.Button; onClick { set(true); set(false); true } }
        .pointerInput(engine) {
            awaitEachGesture {
                awaitFirstDown().consume()
                set(true)
                try { do { val e = awaitPointerEvent(); e.changes.forEach { it.consume() } } while (e.changes.any { it.pressed }) }
                finally { set(false) }
            }
        }, shape = PadShape, color = if (pressed) cs.primaryContainer else cs.secondaryContainer) {
        Box(contentAlignment = Alignment.Center) {
            Text(label, style = MaterialTheme.typography.labelLarge, color = if (pressed) cs.onPrimaryContainer else cs.onSecondaryContainer, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}
