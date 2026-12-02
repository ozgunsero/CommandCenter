package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.net.KeeneticClient
import com.seroteknoloji.commandcenter.net.Wake
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class WakeTest {
    @Test fun normalizesMacFormats() {
        assertEquals("f0:2f:74:1c:2c:2b", Wake.normalizeMac("F0-2F-74-1C-2C-2B"))
        assertEquals("f0:2f:74:1c:2c:2b", Wake.normalizeMac(" f0:2f:74:1c:2c:2b "))
        assertEquals("f0:2f:74:1c:2c:2b", Wake.normalizeMac("f02f741c2c2b"))
        assertNull(Wake.normalizeMac("f0:2f:74:1c:2c"))
        assertNull(Wake.normalizeMac("zz:2f:74:1c:2c:2b"))
    }

    @Test fun magicPacketLayout() {
        val p = Wake.magicPacket("f0:2f:74:1c:2c:2b")
        assertEquals(102, p.size)
        for (i in 0 until 6) assertEquals(0xFF.toByte(), p[i])
        assertEquals(0xF0.toByte(), p[6]); assertEquals(0x2B.toByte(), p[11]); assertEquals(0x2B.toByte(), p[101])
    }

    @Test fun broadcastAddress() {
        assertEquals("192.168.1.255", Wake.broadcastFor("192.168.1.47"))
        assertNull(Wake.broadcastFor("100.104.165.115"))
    }

    @Test fun routerUrl() {
        assertEquals("https://ozgunsero.keenetic.link/", KeeneticClient.normalizeUrl("ozgunsero.keenetic.link")?.toString())
        assertEquals("http://192.168.1.1/", KeeneticClient.normalizeUrl("http://192.168.1.1/dashboard")?.toString())
        assertNull(KeeneticClient.normalizeUrl(" "))
    }

    @Test fun rciErrors() {
        assertNull(KeeneticClient.rciError("""{"ip":{"hotspot":{"wake":{"status":[{"status":"message","message":"sent"}]}}}}"""))
        assertEquals("unknown host", KeeneticClient.rciError("""{"ip":{"hotspot":{"wake":{"status":[{"status":"error","message":"unknown host"}]}}}}"""))
    }
}
