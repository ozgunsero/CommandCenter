package com.seroteknoloji.commandcenter

import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import com.seroteknoloji.commandcenter.protocol.ClipboardContent
import com.seroteknoloji.commandcenter.protocol.ScreenSource
import com.seroteknoloji.commandcenter.ui.widgets.LiveStream
import com.seroteknoloji.commandcenter.ui.widgets.PcClip
import com.seroteknoloji.commandcenter.ui.widgets.Typing
import com.seroteknoloji.commandcenter.ui.widgets.Zoom
import com.seroteknoloji.commandcenter.ui.widgets.clipLine
import com.seroteknoloji.commandcenter.ui.widgets.pickSource
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class ScreenShareWidgetsTest {
    // ── Yakınlaştırma: 400×300 görünümde 1600×900 ekran → 400×225 sığar ──
    private val view = Size(400f, 300f)
    private val image = Size(1600f, 900f)
    private fun assertOffset(x: Float, y: Float, o: Offset) { assertEquals(x, o.x, 0.01f); assertEquals(y, o.y, 0.01f) }

    @Test fun zoomKeepsThePointUnderTheFingers() {
        val c = Offset(300f, 160f)
        val z = Zoom().moved(view, image, c, Offset.Zero, 2f)
        assertEquals(2f, z.scale, 0.001f)
        // Merkezden 100,10 uzaktaki nokta iki katına çıkınca yerinde kalsın diye görüntü -100,-10 kayar.
        assertOffset(-100f, -10f, z.offset)
        // Parmaklar kayarsa görüntü onları izler.
        assertOffset(-70f, -10f, z.moved(view, image, c, Offset(30f, 0f), 1f).offset)
    }

    @Test fun panStopsAtImageEdges() {
        val z = Zoom().moved(view, image, Offset(200f, 150f), Offset(5000f, -5000f), 2f)
        assertOffset(200f, -75f, z.offset)                                   // (800-400)/2, (450-300)/2
        val fits = Zoom().moved(view, image, Offset(200f, 150f), Offset(90f, 90f), 1f)
        assertOffset(0f, 0f, fits.offset)                                    // sığan görüntü ortada durur
        assertOffset(0f, 0f, z.moved(view, image, Offset(200f, 150f), Offset.Zero, 0.1f).offset)
        assertEquals(5f, Zoom().moved(view, image, Offset.Zero, Offset.Zero, 100f).scale, 0.001f)
    }

    @Test fun rotatingReappliesTheLimits() {
        val z = Zoom(2f, Offset(200f, 75f))
        assertOffset(150f, 0f, z.within(Size(300f, 700f), image).offset)     // 300×169 sığar, 600×338: dikeyde artık ortada
    }

    // ── Canlı yayın ──
    private class Pc(test: TestScope) {
        val closed = mutableListOf<Int>()
        var reply = CompletableDeferred<Int>()
        val stream = LiveStream(test, open = { _, _ -> reply.await() }, close = { closed += it })
    }

    @Test fun streamStartsAndStopsOnce() = runTest {
        val pc = Pc(this)
        launch { pc.stream.start("m:0", 2) }; runCurrent()
        assertTrue(pc.stream.phase.value is LiveStream.Starting)
        pc.reply.complete(7); runCurrent()
        assertEquals(LiveStream.Live(7), pc.stream.settled())
        pc.stream.stop(); pc.stream.stop(); runCurrent()
        assertEquals(LiveStream.Off, pc.stream.phase.value)
        assertEquals(listOf(7), pc.closed)
    }

    /** Yanıt beklenirken sayfa değişti (kapsam iptal) ya da uygulama arka plana geçti: geç gelen yayın PC'de açık kalmaz. */
    @Test fun lateReplyIsClosedWhenAbandoned() = runTest {
        val pc = Pc(this)
        val widget = launch { pc.stream.start("m:0", 2) }; runCurrent()
        pc.stream.stop(); widget.cancel(); runCurrent()
        assertEquals(emptyList<Int>(), pc.closed)
        pc.reply.complete(7); runCurrent()
        assertEquals(listOf(7), pc.closed)
        assertEquals(LiveStream.Off, pc.stream.phase.value)
    }

    @Test fun abandonedAttemptDoesNotDisturbTheNext() = runTest {
        val pc = Pc(this)
        val first = pc.reply
        launch { pc.stream.start("m:0", 2) }; runCurrent()
        pc.stream.stop()
        pc.reply = CompletableDeferred()
        launch { pc.stream.start("m:1", 2) }; runCurrent()
        first.complete(1); runCurrent()
        assertTrue(pc.stream.phase.value is LiveStream.Starting)
        pc.reply.complete(2); runCurrent()
        assertEquals(LiveStream.Live(2), pc.stream.phase.value)
        assertEquals(listOf(1), pc.closed)
    }

    @Test fun failuresAndRemoteEndResetTheStream() = runTest {
        val pc = Pc(this)
        var error: String? = null
        launch { runCatching { pc.stream.start("w:9", 2) }.onFailure { error = it.message } }; runCurrent()
        pc.reply.completeExceptionally(IllegalStateException("kaynak yok")); runCurrent()
        assertEquals("kaynak yok", error)
        assertEquals(LiveStream.Off, pc.stream.phase.value)

        pc.reply = CompletableDeferred(3)
        pc.stream.start("m:0", 2)
        assertFalse(pc.stream.ended(2))
        assertTrue(pc.stream.ended(3))
        assertEquals(LiveStream.Off, pc.stream.phase.value)
        pc.stream.stop(); runCurrent()
        assertEquals(emptyList<Int>(), pc.closed)                            // PC zaten bitirdi
    }

    @Test fun missingSourceFallsBackToPrimary() {
        val list = listOf(ScreenSource("m:0", "monitor", "Ekran 1", 1, 1), ScreenSource("m:1", "monitor", "Ekran 2 (ana)", 1, 1, true), ScreenSource("w:5", "window", "Not", 1, 1))
        assertEquals("w:5", pickSource(list, "w:5"))
        assertEquals("m:1", pickSource(list, "w:6"))
        assertEquals("m:0", pickSource(list.take(1), null))
        assertEquals(null, pickSource(emptyList(), "m:0"))
    }

    // ── Yazarken büyütme ──
    @Test fun keyboardNotYetOpenIsNotClosed() {
        val focused = Typing().ime(false).focus(true)
        assertTrue(focused.expanded)
        assertTrue(focused.ime(false).expanded)
        val open = focused.ime(true)
        assertTrue(open.expanded)
        assertFalse(open.ime(false).expanded)                                // geri tuşu klavyeyi kapattı, odak kaldı
        assertTrue(open.ime(false).ime(true).expanded)                       // alana yeniden dokunuldu
        assertFalse(open.focus(false).expanded)
        assertTrue(open.ime(false).focus(false).focus(true).expanded)
    }

    @Test fun focusWithKeyboardAlreadyOpenStillSeesItClose() =
        assertFalse(Typing().ime(true).focus(true).ime(false).expanded)

    // ── Pano ──
    @Test fun cutLivePreviewIsFetchedInFull() {
        val cut = "a".repeat(120) + "…"
        assertTrue(PcClip(ClipboardContent("text", cut, 121), live = true).partial)
        assertTrue(PcClip(ClipboardContent("url", cut, 900), live = true).partial)
        assertFalse(PcClip(ClipboardContent("text", "kısa", 4), live = true).partial)
        assertFalse(PcClip(ClipboardContent("text", "devamı…", 7), live = false).partial)
    }

    @Test fun clipboardWithoutTextIsExplained() {
        assertTrue("görüntü" in clipLine(PcClip(ClipboardContent("image"), live = true), watch = true))
        assertTrue("dosyalar" in clipLine(PcClip(ClipboardContent("files"), live = false), watch = false))
        assertTrue("boş" in clipLine(PcClip(ClipboardContent("empty", null, 0), live = false), watch = false))
        assertEquals("merhaba", clipLine(PcClip(ClipboardContent("text", "merhaba", 7), live = false), watch = false))
    }
}
