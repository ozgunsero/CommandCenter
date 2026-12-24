package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.protocol.PointerInput
import com.seroteknoloji.commandcenter.protocol.PointerState
import com.seroteknoloji.commandcenter.ui.widgets.PointerLink
import com.seroteknoloji.commandcenter.ui.widgets.TouchpadEngine
import com.seroteknoloji.commandcenter.ui.widgets.TouchpadEngine.Feel
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class TouchpadTest {
    private val sent = mutableListOf<PointerInput>()
    private val felt = mutableListOf<Feel>()
    private var t = 1000L
    private fun engine(speed: Float = 1f, natural: Boolean = true) = TouchpadEngine(speed, natural, sent::add, felt::add)
    private val text get() = sent.joinToString(" ") { if (it.action == "move" || it.action == "scroll") it.action else it.action + ":" + it.button }
    private fun sum(action: String) = sent.filter { it.action == action }.let { l -> l.sumOf { it.dx } to l.sumOf { it.dy } }

    /** [steps] adımda [dx],[dy] kadar gider; her adım bir ekran karesidir. */
    private fun TouchpadEngine.drag(id: Long, x: Float, y: Float, dx: Float, dy: Float, steps: Int = 10, frame: Boolean = true) {
        for (i in 1..steps) { t += 16; move(id, x + dx * i / steps, y + dy * i / steps, t); if (frame) frame(t) }
    }

    @Test fun tapClicksAndASmallShakeDoesNotMoveThePointer() {
        engine().run { down(1, 50f, 50f, t); t += 30; move(1, 53f, 52f, t); frame(t); t += 60; up(1, t) }
        assertEquals(listOf(PointerInput("click")), sent)
        assertEquals(listOf(Feel.Click), felt)
    }

    @Test fun slowMovesAreFineAndFastOnesFar() {
        engine().run { down(1, 50f, 50f, t); drag(1, 50f, 50f, 20f, 0f, steps = 40); up(1, t) }
        val slow = sum("move").first; sent.clear()
        engine().run { down(1, 50f, 50f, t); drag(1, 50f, 50f, 200f, 0f, steps = 5); up(1, t) }
        val fast = sum("move").first
        assertTrue("$slow", slow in 26..36)            // 20 dp'de yaklaşık 1,5 kat
        assertTrue("$fast", fast in 850..1020)         // 200 dp'de yaklaşık 4,7 kat
        assertFalse("click:left" in text)
        sent.clear()
        engine(speed = 0.6f).run { down(1, 50f, 50f, t); drag(1, 50f, 50f, 200f, 0f, steps = 5); up(1, t) }
        assertEquals(fast * 0.6, sum("move").first.toDouble(), 6.0)
    }

    @Test fun holdingDragsAndAlwaysLetsGo() {
        val e = engine()
        e.down(1, 50f, 50f, t); t += TouchpadEngine.HoldMs; e.frame(t)
        assertTrue(e.dragging)
        e.drag(1, 50f, 50f, 60f, 0f); e.up(1, t)
        assertEquals("down:left", text.substringBefore(" ")); assertEquals("up:left", text.substringAfterLast(" "))
        assertEquals(listOf(Feel.Drag), felt)
        assertFalse(e.active)

        sent.clear()
        e.down(1, 50f, 50f, t); t += TouchpadEngine.HoldMs; e.frame(t)
        repeat(3) { t += TouchpadEngine.KeepAliveMs; e.frame(t) }     // parmak kıpırdamadan bekliyor: PC düğmeyi bırakmasın
        e.reset(t)                                                    // sayfa değişti
        assertEquals("down:left move move move up:left", text)
        assertEquals(0 to 0, sum("move"))
    }

    @Test fun twoFingersScrollWithTheContentAndCoast() {
        val e = engine()
        e.down(1, 50f, 50f, t); t += 10; e.down(2, 90f, 50f, t)
        for (i in 1..10) { t += 16; e.move(1, 50f, 50f + 12 * i, t); e.move(2, 90f, 50f + 12 * i, t); e.frame(t) }
        assertEquals(0 to 1200, sum("scroll"))                        // 120 dp = 10 diş, parmak aşağı = içerik aşağı
        e.up(1, t); e.up(2, t)
        assertTrue(e.active)
        var frames = 0
        while (e.active && frames++ < 200) { t += 16; e.frame(t) }
        assertTrue("$frames", frames in 40..100)
        assertTrue("${sum("scroll")}", sum("scroll").second in 2700..3400)
        assertEquals(setOf("scroll"), sent.map { it.action }.toSet())

        e.down(1, 0f, 0f, t); t += 10; e.down(2, 40f, 0f, t); drop(e)
        sent.clear()
        val wheel = engine(natural = false)
        wheel.down(1, 50f, 50f, t); wheel.down(2, 90f, 50f, t)
        for (i in 1..5) { t += 16; wheel.move(1, 50f + 12 * i, 50f, t); wheel.move(2, 90f + 12 * i, 50f, t); wheel.frame(t) }
        assertEquals(600 to 0, sum("scroll"))
    }

    private fun drop(e: TouchpadEngine) { t += 500; e.up(1, t); e.up(2, t) }

    @Test fun twoFingerTapIsARightClickAndNeverMoves() {
        engine().run { down(1, 50f, 50f, t); t += 20; move(1, 58f, 50f, t); t += 10; down(2, 90f, 50f, t); t += 80; up(1, t); up(2, t) }
        assertEquals("", text)                                        // ilk parmak kaydı: ne tıklama ne hareket
        engine().run { down(1, 50f, 50f, t); t += 20; down(2, 90f, 50f, t); t += 80; up(1, t); t += 10; up(2, t) }
        assertEquals("click:right", text)
        assertEquals(listOf(Feel.RightClick), felt)
    }

    @Test fun aSecondFingerEndsTheDrag() {
        val e = engine()
        e.down(1, 50f, 50f, t); t += TouchpadEngine.HoldMs; e.frame(t); e.down(2, 90f, 50f, t)
        assertEquals("down:left up:left", text)
        assertFalse(e.dragging)
    }

    @Test fun aGestureTakenByAndroidIsNotAClick() {
        engine().run { down(1, 50f, 50f, t); t += 50; up(1, t, cancelled = true) }
        assertEquals("", text)
    }

    @Test fun barScrollsWithOneFinger() {
        engine().run { down(1, 300f, 50f, t, bar = true); drag(1, 300f, 50f, 0f, 24f); up(1, t) }
        assertEquals(0 to 240, sum("scroll")); assertEquals(0 to 0, sum("move")); assertFalse("click:left" in text)
    }

    @Test fun tapWithoutAFingerClicksOnceAndHoldsNothing() {
        val e = engine()
        e.tap("left", t); e.tap("right", t)
        assertEquals(listOf("left", "right"), sent.map { it.button }); assertTrue(sent.all { it.action == "click" })
        assertFalse(e.active)
        e.down(1, 50f, 50f, t); t += 50; e.up(1, t)          // sonraki gerçek dokunuş da tıklar
        assertEquals(3, sent.count { it.action == "click" })
    }

    @Test fun slowNetworkMergesMovesButKeepsTheOrder() {
        val waiting = mutableListOf<Pair<PointerInput, CompletableDeferred<PointerState>>>()
        val results = mutableListOf<Result<PointerState>>()
        val link = PointerLink(CoroutineScope(Dispatchers.Unconfined + Job()), { e -> CompletableDeferred<PointerState>().also { waiting += e to it }.await() }, results::add)
        repeat(10) { link.send(PointerInput("move", 3, 1)) }
        link.send(PointerInput("click"))
        repeat(4) { link.send(PointerInput("move", 5)) }
        assertEquals(PointerLink.MaxFlying, waiting.size)
        waiting[0].second.complete(PointerState(2, 2)); waiting[1].second.complete(PointerState(2, 2)); waiting[2].second.complete(PointerState(2, 2))
        assertEquals(listOf(PointerInput("move", 21, 7), PointerInput("click"), PointerInput("move", 20)), waiting.drop(3).map { it.first })
        assertEquals(PointerState(2, 2), results.last().getOrThrow())

        link.send(PointerInput("click")); link.send(PointerInput("up"))
        waiting[3].second.completeExceptionally(IllegalStateException("koptu"))
        assertEquals(PointerInput("up"), waiting.last().first)        // eski tıklama yapılmaz, düğme yine de bırakılır
        assertTrue(results.last().isFailure)
    }
}
