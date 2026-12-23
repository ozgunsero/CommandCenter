package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.protocol.Envelope
import com.seroteknoloji.commandcenter.protocol.MacroDone
import com.seroteknoloji.commandcenter.protocol.MacroProgress
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.ProtocolException
import com.seroteknoloji.commandcenter.protocol.ProtocolJson
import com.seroteknoloji.commandcenter.ui.widgets.MacroStep
import com.seroteknoloji.commandcenter.ui.widgets.followMacro
import com.seroteknoloji.commandcenter.ui.widgets.tileHeight
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import kotlinx.serialization.json.encodeToJsonElement
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class ControlWidgetsTest {
    private val events = MutableSharedFlow<Envelope>(extraBufferCapacity = 64)
    private val closed = CompletableDeferred<Unit>()
    private val steps = mutableListOf<MacroStep>()

    private fun step(runId: String, step: Int, total: Int) =
        assertTrue(events.tryEmit(Envelope(Envelope.EVT, op = Ops.MACRO_PROGRESS, d = ProtocolJson.encodeToJsonElement(MacroProgress(runId, step, total)))))
    private fun done(runId: String, ok: Boolean = true, error: String? = null) =
        assertTrue(events.tryEmit(Envelope(Envelope.EVT, op = Ops.MACRO_DONE, d = ProtocolJson.encodeToJsonElement(MacroDone(runId, ok, error)))))

    /** Kısa makro: bütün olaylar MACROS_RUN yanıtından önce gelir. */
    @Test fun eventsBeforeTheResponseCount() = runTest {
        val r = followMacro(events, closed, start = { step("a", 1, 2); step("a", 2, 2); done("a"); "a" }, onStep = steps::add)
        assertEquals(MacroDone("a", true), r)
        assertEquals(listOf(MacroStep(1, 2), MacroStep(2, 2)), steps)
    }

    @Test fun otherRunsAreIgnored() = runTest {
        val r = async { followMacro(events, closed, start = { "a" }, onStep = steps::add) }
        runCurrent()
        step("b", 3, 9); done("b", ok = false, error = "x")
        runCurrent()
        assertFalse(r.isCompleted)
        assertEquals(emptyList<MacroStep>(), steps)
        done("a", ok = false, error = "uygulama bulunamadı")
        assertEquals("uygulama bulunamadı", r.await()?.error)
    }

    @Test fun lostConnectionEndsTheRun() = runTest {
        val r = async { followMacro(events, closed, start = { "a" }, onStep = steps::add) }
        runCurrent()
        step("a", 1, 3)
        closed.complete(Unit)
        assertNull(r.await())
        assertEquals(0, currentTime)
        assertEquals(0, events.subscriptionCount.value)
    }

    @Test fun silenceEndsTheRunButProgressExtendsIt() = runTest {
        val r = async { followMacro(events, closed, silenceMs = 1_000, start = { "a" }, onStep = steps::add) }
        testScheduler.advanceTimeBy(900); step("a", 2, 3)
        assertNull(r.await())
        assertEquals(1_900, currentTime)
    }

    @Test fun startErrorIsReported() = runTest {
        val e = runCatching { followMacro(events, closed, start = { throw ProtocolException("not_found", "makro bulunamadı") }, onStep = steps::add) }
        assertEquals("makro bulunamadı", e.exceptionOrNull()?.message)
        assertEquals(0, events.subscriptionCount.value)
    }

    @Test fun progressFraction() {
        assertNull(MacroStep().fraction)
        assertNull(MacroStep(1, 1).fraction)
        assertEquals(0.4f, MacroStep(2, 5).fraction!!, 1e-6f)
        assertEquals(1f, MacroStep(9, 5).fraction!!, 0f)
        assertEquals("Çalışıyor", MacroStep().label)
        assertEquals("Adım 2/5", MacroStep(2, 5).label)
    }

    @Test fun tilesFillTheSpaceWithWholeRows() {
        assertEquals(56f, tileHeight(120f, items = 9, columns = 2, min = 48f, max = 96f), 0f)   // iki tam satır, gerisi kayar
        assertEquals(72f, tileHeight(72f, items = 9, columns = 3, min = 48f, max = 96f), 0f)    // yatay hazır düzen: tek satır
        assertEquals(96f, tileHeight(300f, items = 2, columns = 2, min = 48f, max = 96f), 0f)   // az öğe
        assertEquals(48f, tileHeight(20f, items = 5, columns = 1, min = 48f, max = 96f), 0f)    // dokunma hedefi küçülmez
        assertEquals(96f, tileHeight(300f, items = 0, columns = 3, min = 48f, max = 96f), 0f)
    }
}
