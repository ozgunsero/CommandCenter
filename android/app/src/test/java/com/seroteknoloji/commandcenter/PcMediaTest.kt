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

    @Test fun volumeRoundsToFiveSteps() {
        assertEquals(0, stepsOf(0)); assertEquals(8, stepsOf(41)); assertEquals(9, stepsOf(43)); assertEquals(20, stepsOf(100)); assertEquals(20, stepsOf(130))
    }
}
