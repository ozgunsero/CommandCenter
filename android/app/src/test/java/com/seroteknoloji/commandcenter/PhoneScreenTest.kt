package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.protocol.AuthResponse
import com.seroteknoloji.commandcenter.protocol.Envelope
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.PhoneScreenFrame
import com.seroteknoloji.commandcenter.protocol.PhoneScreenStart
import com.seroteknoloji.commandcenter.protocol.PhoneScreenState
import com.seroteknoloji.commandcenter.protocol.ProtocolJson
import com.seroteknoloji.commandcenter.share.SendWindow
import com.seroteknoloji.commandcenter.share.VideoSize
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.nio.ByteBuffer
import java.nio.ByteOrder

/** Telefonun ekranını PC'ye gönderme (04-protokol.md §8.1). */
class PhoneScreenTest {
    @Test fun frameHeaderMatchesTheContract() {
        val f = PhoneScreenFrame.encode(40_000, 7, 123_456_789_012, 576, 1280, true, byteArrayOf(9, 8), ByteBuffer.wrap(byteArrayOf(1, 2, 3)))
        val b = ByteBuffer.wrap(f).order(ByteOrder.LITTLE_ENDIAN)
        assertEquals(0xCB.toByte(), f[0]); assertEquals(0x02.toByte(), f[1])
        assertEquals(40_000, b.getShort(2).toInt() and 0xFFFF)
        assertEquals(7, b.getInt(4)); assertEquals(123_456_789_012, b.getLong(8))
        assertEquals(576, b.getShort(16).toInt()); assertEquals(1280, b.getShort(18).toInt())
        assertEquals(3.toByte(), f[20]); assertEquals(1.toByte(), f[21])
        assertArrayEquals(byteArrayOf(9, 8, 1, 2, 3), f.copyOfRange(24, f.size))   // anahtar karede SPS/PPS önde
        val delta = PhoneScreenFrame.encode(1, 8, 0, 576, 1280, false, byteArrayOf(9, 8), ByteBuffer.wrap(byteArrayOf(1, 2, 3)))
        assertEquals(0.toByte(), delta[21])
        assertArrayEquals(byteArrayOf(1, 2, 3), delta.copyOfRange(24, delta.size))
    }

    @Test fun messagesUseTheContractNames() {
        val start = Envelope.parse("""{"t":"evt","op":"phone.screen.start","d":{"stream_id":5,"max_side":1280,"fps":60,"bit_rate":4000000}}""").body<PhoneScreenStart>()
        assertEquals(PhoneScreenStart(5, 1280, 60, 4_000_000), start)
        assertEquals("""{"stream_id":5,"state":"ended","reason":"denied"}""", ProtocolJson.encodeToString(PhoneScreenState(5, "ended", "denied")))
        assertTrue(ProtocolJson.encodeToString(AuthResponse("d", "n", 1, "s", 1)).contains(""""caps":["phone.screen"]"""))
        assertEquals("phone.screen.state", Ops.PHONE_SCREEN_STATE)
    }

    @Test fun videoFitsTheLongSideAndNeverGrows() {
        assertEquals(VideoSize(576, 1280), VideoSize.fit(1080, 2400, 1280))
        assertEquals(VideoSize(1280, 576), VideoSize.fit(2400, 1080, 1280))
        assertEquals(VideoSize(720, 1280), VideoSize.fit(720, 1280, 1920))
        assertEquals(VideoSize(1080, 1080), VideoSize.fit(1084, 1084, 1920))
    }

    @Test fun windowHoldsEightFramesOrHalfAMegabyte() {
        val w = SendWindow()
        for (i in 1L..8) { assertTrue(w.hasRoom); w.sent(i, 1000) }
        assertFalse(w.hasRoom)
        w.acked(3)
        assertTrue(w.hasRoom)
        w.acked(8); w.acked(2)                 // eski onay geri almaz
        w.sent(9, 900_000)                     // tek bir büyük anahtar kare gidebilir ama arkasından beklenir
        assertFalse(w.hasRoom)
        w.acked(9)
        assertTrue(w.hasRoom)
    }
}
