package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.data.PairingLink
import com.seroteknoloji.commandcenter.protocol.Envelope
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.TelemetryFrame
import com.seroteknoloji.commandcenter.protocol.TelemetrySubscribe
import com.seroteknoloji.commandcenter.security.Base64Url
import com.seroteknoloji.commandcenter.security.SignaturePayloads
import com.seroteknoloji.commandcenter.security.VerifyCode
import com.seroteknoloji.commandcenter.transfer.TransferRepository
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.security.MessageDigest

/** C# tarafındaki CrossPlatformVectorTests ile aynı vektörler: iki uygulama aynı baytları üretmeli. */
class CrossPlatformVectorsTest {
    private val token = ByteArray(16) { (it + 1).toByte() }
    private val pub = ByteArray(65) { 4 }
    private val fp = ByteArray(32) { 0xAA.toByte() }
    private val serverNonce = ByteArray(32) { 1 }
    private val clientNonce = ByteArray(32) { 2 }
    private fun sha(b: ByteArray) = MessageDigest.getInstance("SHA-256").digest(b).joinToString("") { "%02x".format(it) }

    @Test fun vpnAddressesGetLongerTimeout() {
        assertEquals(8000L, com.seroteknoloji.commandcenter.net.timeoutFor("100.104.165.115", "lan"))
        assertEquals(8000L, com.seroteknoloji.commandcenter.net.timeoutFor("10.8.0.1", "vpn"))
        assertEquals(2500L, com.seroteknoloji.commandcenter.net.timeoutFor("192.168.1.47", "lan"))
        assertEquals(2500L, com.seroteknoloji.commandcenter.net.timeoutFor("100.200.1.1", "lan"))   // 100.64/10 dışı
    }

    @Test fun verifyCode() = assertEquals("995431", VerifyCode.compute(token, pub, fp))

    @Test fun authPayload() = assertEquals("13fb13c8250b84db8b6fad69879418c4e974687d174a99efcc4ed7ed7486c664",
        sha(SignaturePayloads.auth(serverNonce, clientNonce, fp, "d_TEST", 1764590400123)))

    @Test fun pairPayload() = assertEquals("0c3a4a3b64d030bf46b78e287f377fd9f8336502c3c04497773d343271b4ce74",
        sha(SignaturePayloads.pair(serverNonce, fp, token)))
}

class ProtocolTest {
    @Test fun envelopeUsesSnakeCase() {
        val json = Envelope.req(7, Ops.TELEMETRY_SUBSCRIBE, TelemetrySubscribe(1000, listOf("cpu"))).toJson()
        assertTrue(json, json.contains("\"interval_ms\":1000"))
        assertTrue(json.contains("\"t\":\"req\""))
    }

    @Test fun frameToleratesUnknownFieldsAndNulls() {
        val env = Envelope.parse("""{"t":"evt","op":"telemetry.frame","d":{"sub_id":"tm1","seq":3,"cpu":{"load":12.5,"temp":null,"future_field":1},"ram":{"used_mb":8000,"total_mb":16000}}}""")
        val f = env.body<TelemetryFrame>()
        assertEquals(12.5, f.cpu!!.load!!, 0.0)
        assertNull(f.cpu!!.temp)
        assertEquals(50.0, f.ram!!.usedPct!!, 0.01)
    }
}

class PairingLinkTest {
    private val fp = Base64Url.encode(ByteArray(32) { 7 })
    private val token = Base64Url.encode(ByteArray(16) { 9 })
    private fun exp() = System.currentTimeMillis() / 1000 + 100

    @Test fun parsesPair() {
        val link = PairingLink.parse("ccbridge://pair?v=1&id=K7Q2M4ZRAXW3TB6P&n=OZGUN%20WS&h=192.168.1.20,10.8.0.4&p=47820&fp=$fp&t=$token&e=${exp()}").getOrThrow()
        link as PairingLink.Pair
        assertEquals("OZGUN WS", link.pcName)
        assertEquals(listOf("192.168.1.20", "10.8.0.4"), link.hosts)
    }

    @Test fun rejectsExpiredWrongVersionAndForeignCodes() {
        assertTrue(PairingLink.parse("ccbridge://pair?v=1&id=K7Q2M4ZRAXW3TB6P&h=1.2.3.4&p=1&fp=$fp&t=$token&e=1").isFailure)
        assertTrue(PairingLink.parse("ccbridge://pair?v=2&id=K7Q2M4ZRAXW3TB6P&h=1.2.3.4&p=1&fp=$fp&t=$token&e=${exp()}").isFailure)
        assertTrue(PairingLink.parse("https://example.com").isFailure)
        assertTrue(PairingLink.parse("ccbridge://pair?v=1&id=K7Q2M4ZRAXW3TB6P&h=1.2.3.4&p=1&fp=short&t=$token&e=${exp()}").isFailure)
    }

    @Test fun parsesEndpointUpdate() {
        val link = PairingLink.parse("ccbridge://endpoint?v=1&id=K7Q2M4ZRAXW3TB6P&n=PC&h=10.0.0.5&p=47821&fp=$fp").getOrThrow()
        assertTrue(link is PairingLink.EndpointUpdate)
        assertEquals(47821, link.port)
    }
}

class CategoryTest {
    @Test fun categories() {
        assertEquals("image", TransferRepository.category("image/jpeg", "a.jpg"))
        assertEquals("video", TransferRepository.category("video/mp4", "a.mp4"))
        assertEquals("document", TransferRepository.category("application/pdf", "a.pdf"))
        assertEquals("archive", TransferRepository.category("application/octet-stream", "x.zip"))
        assertEquals("other", TransferRepository.category(null, "x.bin"))
    }
}

class AppOrderTest {
    private val ids = listOf("a", "b", "c", "d")
    @Test fun appliesSavedOrderAndKeepsNewAppsAtEnd() =
        assertEquals(listOf("c", "a", "b", "d"), com.seroteknoloji.commandcenter.data.AppOrderStore.apply(ids, listOf("c", "x", "a")) { it })
    @Test fun emptySavedOrderKeepsServerOrder() =
        assertEquals(ids, com.seroteknoloji.commandcenter.data.AppOrderStore.apply(ids, emptyList()) { it })
    @Test fun movesItem() {
        assertEquals(listOf("b", "c", "a", "d"), com.seroteknoloji.commandcenter.data.AppOrderStore.move(ids, 0, 2))
        assertEquals(listOf("d", "a", "b", "c"), com.seroteknoloji.commandcenter.data.AppOrderStore.move(ids, 3, 0))
        assertEquals(ids, com.seroteknoloji.commandcenter.data.AppOrderStore.move(ids, 1, 9))
    }
}
