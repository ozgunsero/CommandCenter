package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.data.PairingLink
import com.seroteknoloji.commandcenter.net.BridgeConnection
import com.seroteknoloji.commandcenter.net.ByteArraySource
import com.seroteknoloji.commandcenter.net.Endpoint
import com.seroteknoloji.commandcenter.net.PairStep
import com.seroteknoloji.commandcenter.net.PairingFlow
import com.seroteknoloji.commandcenter.net.Uploader
import com.seroteknoloji.commandcenter.protocol.AppsList
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.ErrorCodes
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.PowerAction
import com.seroteknoloji.commandcenter.protocol.ProtocolException
import com.seroteknoloji.commandcenter.protocol.TelemetryFrame
import com.seroteknoloji.commandcenter.protocol.TelemetrySubscribe
import com.seroteknoloji.commandcenter.protocol.TelemetrySubscribed
import com.seroteknoloji.commandcenter.protocol.TransferCreate
import com.seroteknoloji.commandcenter.security.PinMismatchException
import com.seroteknoloji.commandcenter.security.SoftwareSigner
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.io.File
import kotlin.random.Random

/**
 * Gerçek PC sunucusuna (tools/CommandCenter.DevAgent) karşı uçtan uca test.
 * DevAgent eşleştirme URI'sini CC_DEVAGENT_FILE dosyasına yazar ve onayları otomatik verir.
 * Ortam değişkeni yoksa test atlanır.
 */
class LiveAgentTest {
    private val uriFile = System.getenv("CC_DEVAGENT_FILE")

    @Test fun pairAuthenticateTelemetryUpload() = runBlocking {
        assumeTrue("DevAgent çalışmıyor (CC_DEVAGENT_FILE yok)", uriFile != null && File(uriFile).exists())
        val link = PairingLink.parse(File(uriFile!!).readText().trim()).getOrThrow() as PairingLink.Pair
        val signer = SoftwareSigner()

        val steps = mutableListOf<PairStep>()
        val profile = PairingFlow(signer).run(link, "JVM Test", "Robo 1", "16") { steps += it }
        assertNotNull("eşleştirme başarısız: $steps", profile)
        assertTrue(steps.any { it is PairStep.AwaitingApproval })
        profile!!

        // Kimlik doğrulama + telemetri
        val conn = BridgeConnection(Endpoint("127.0.0.1", profile.port, profile.certFpBytes), signer)
        conn.open()
        val session = conn.authenticate(profile.deviceId)
        assertTrue(session.scopes.contains("files.write"))
        val sub: TelemetrySubscribed = conn.request(Ops.TELEMETRY_SUBSCRIBE, TelemetrySubscribe(250, listOf("cpu", "ram")))
        val frame = withTimeout(5000) { conn.events.first { it.op == Ops.TELEMETRY_FRAME } }.body<TelemetryFrame>()
        assertEquals(sub.subId, frame.subId)
        assertNotNull(frame.ram?.totalMb)

        val apps: AppsList = conn.request(Ops.APPS_LIST, Empty)
        assertTrue(apps.apps.isNotEmpty())

        // Kapsam dışı (güç) reddedilir
        val denied = runCatching { conn.request<PowerAction, Empty>(Ops.POWER_ACTION, PowerAction("lock", true)) }.exceptionOrNull()
        assertEquals(ErrorCodes.SCOPE_DENIED, (denied as ProtocolException).code)

        // Parçalı yükleme (5 MiB + kesir → iki parça)
        val data = Random.nextBytes(5 * 1024 * 1024 + 321)
        val progress = mutableListOf<Long>()
        val done = Uploader(conn.endpoint) { conn.session!!.sessionToken }.upload(ByteArraySource(data),
            TransferCreate("jvm-${System.nanoTime()}", "VID_TEST.mp4", data.size.toLong(), "video/mp4", null, "video", "2026-11-30T20:00:00+03:00", "camera")) { s, _ -> progress += s }
        assertEquals(data.size.toLong(), done.size)
        assertTrue(done.savedName, done.savedName.startsWith("2026-11-30_200000_"))
        assertTrue(progress.size >= 2)
        conn.close()

        // Yanlış parmak izi → bağlanmaz
        val bad = BridgeConnection(Endpoint("127.0.0.1", profile.port, ByteArray(32)), signer)
        val err = runCatching { bad.open() }.exceptionOrNull()
        var c: Throwable? = err; var pinned = false
        while (c != null) { if (c is PinMismatchException) pinned = true; c = c.cause }
        assertTrue("pin hatası beklenirdi: $err", pinned)
    }
}
