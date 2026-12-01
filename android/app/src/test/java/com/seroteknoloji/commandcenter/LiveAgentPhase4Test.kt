package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.data.PairingLink
import com.seroteknoloji.commandcenter.net.BridgeConnection
import com.seroteknoloji.commandcenter.net.Endpoint
import com.seroteknoloji.commandcenter.net.PairingFlow
import com.seroteknoloji.commandcenter.protocol.ClipboardContent
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.ScreenAck
import com.seroteknoloji.commandcenter.protocol.ScreenSources
import com.seroteknoloji.commandcenter.protocol.ScreenStreamStart
import com.seroteknoloji.commandcenter.protocol.ScreenStreamStarted
import com.seroteknoloji.commandcenter.protocol.ScreenStreamStop
import com.seroteknoloji.commandcenter.security.SoftwareSigner
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.take
import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.io.File

/**
 * Faz 4 canlı testi: Kotlin ikili kare ayrıştırıcısı C# kodlayıcısının ürettiği çerçeveleri okuyabilmeli.
 * DevAgent `--all-scopes` ile çalışmalı (güç izni hariç).
 */
class LiveAgentPhase4Test {
    private val uriFile = System.getenv("CC_DEVAGENT_FILE")

    @Test fun screenStreamAndClipboard() = runBlocking {
        assumeTrue(uriFile != null && File(uriFile).exists())
        // Önceki test token'ı kullanmış olabilir; DevAgent yenisini yazana kadar bekle.
        var link: PairingLink.Pair? = null
        repeat(20) {
            val l = PairingLink.parse(File(uriFile!!).readText().trim()).getOrNull() as? PairingLink.Pair
            if (l != null) link = l
            if (link != null) return@repeat
            Thread.sleep(250)
        }
        val signer = SoftwareSigner()
        val profile = PairingFlow(signer).run(link!!, "JVM Faz4", "Robo 2", "16") { }
        if (profile == null) { Thread.sleep(800); }
        val p = profile ?: PairingFlow(signer).run(PairingLink.parse(File(uriFile!!).readText().trim()).getOrThrow() as PairingLink.Pair, "JVM Faz4", "Robo 2", "16") { }
        assertNotNull(p); p!!
        assumeTrue("DevAgent --all-scopes ile çalışmıyor", p.scopes.contains("screen.view"))

        val conn = BridgeConnection(Endpoint("127.0.0.1", p.port, p.certFpBytes), signer)
        conn.open(); conn.authenticate(p.deviceId)

        val sources: ScreenSources = conn.request(Ops.SCREEN_SOURCES, Empty)
        val monitor = sources.sources.first { it.primary }

        val started: ScreenStreamStarted = conn.request(Ops.SCREEN_STREAM_START, ScreenStreamStart(monitor.sourceId, fps = 5, maxW = 640, quality = 50))
        val first = withTimeout(5000) { conn.frames.first() }
        assertEquals(started.streamId, first.streamId)
        assertEquals(1L, first.seq)
        assertTrue(first.width in 1..640)
        assertEquals(0xFF.toByte(), first.jpeg[0]); assertEquals(0xD8.toByte(), first.jpeg[1])
        conn.request<ScreenAck, Empty>(Ops.SCREEN_ACK, ScreenAck(first.streamId, first.seq))
        val more = withTimeout(5000) { conn.frames.take(2).toList() }
        assertTrue(more.all { it.seq > first.seq })
        conn.request<ScreenStreamStop, Empty>(Ops.SCREEN_STREAM_STOP, ScreenStreamStop(started.streamId))

        val clip: ClipboardContent = conn.request(Ops.CLIPBOARD_GET, Empty)
        assertTrue(clip.kind in setOf("text", "url", "image", "files", "empty"))
        conn.close()
    }
}
