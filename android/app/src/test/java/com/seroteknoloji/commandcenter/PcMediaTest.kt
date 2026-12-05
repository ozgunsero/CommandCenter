package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.notify.stepsOf
import com.seroteknoloji.commandcenter.notify.volumeTarget
import com.seroteknoloji.commandcenter.protocol.AudioState
import com.seroteknoloji.commandcenter.protocol.MediaStatus
import com.seroteknoloji.commandcenter.protocol.PlayerVolume
import org.junit.Assert.assertEquals
import org.junit.Test

class PcMediaTest {
    @Test fun volumeKeysPreferPlayerVolume() {
        val s = MediaStatus(player = PlayerVolume(40, false, "Spotify"), system = AudioState(80, false))
        assertEquals(true to 40, volumeTarget(s))
    }

    @Test fun volumeKeysFallBackToSystem() {
        assertEquals(false to 80, volumeTarget(MediaStatus(system = AudioState(80, false))))
    }

    @Test fun widgetLinesDescribeState() {
        assertEquals("PC medya" to "DEV · bağlı değil", com.seroteknoloji.commandcenter.notify.widgetLines(null, "DEV"))
        val s = MediaStatus(now = com.seroteknoloji.commandcenter.protocol.NowPlaying("Şarkı", "Sanatçı", "Spotify", "playing"), system = AudioState(50, false))
        assertEquals("Şarkı" to "Sanatçı · Spotify", com.seroteknoloji.commandcenter.notify.widgetLines(s, "DEV"))
        assertEquals("Şu an çalan bir şey yok" to "DEV", com.seroteknoloji.commandcenter.notify.widgetLines(MediaStatus(system = AudioState(50, false)), "DEV"))
    }

    @Test fun trackKeyChangesWithTrack() {
        val a = MediaStatus(now = com.seroteknoloji.commandcenter.protocol.NowPlaying("A", "X", "Spotify", "playing"), system = AudioState(50, false))
        val b = a.copy(now = a.now!!.copy(title = "B"))
        assertEquals(null, com.seroteknoloji.commandcenter.notify.trackKey(MediaStatus(system = AudioState(50, false))))
        assertEquals(com.seroteknoloji.commandcenter.notify.trackKey(a), com.seroteknoloji.commandcenter.notify.trackKey(a.copy(now = a.now!!.copy(status = "paused"))))
        assert(com.seroteknoloji.commandcenter.notify.trackKey(a) != com.seroteknoloji.commandcenter.notify.trackKey(b))
    }

    @Test fun volumeRoundsToFiveSteps() {
        assertEquals(0, stepsOf(0)); assertEquals(8, stepsOf(41)); assertEquals(9, stepsOf(43)); assertEquals(20, stepsOf(100)); assertEquals(20, stepsOf(130))
    }
}
