package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.protocol.AudioState
import com.seroteknoloji.commandcenter.protocol.ErrorCodes
import com.seroteknoloji.commandcenter.protocol.MediaStatus
import com.seroteknoloji.commandcenter.protocol.NowPlaying
import com.seroteknoloji.commandcenter.protocol.PlayerVolume
import com.seroteknoloji.commandcenter.protocol.ProtocolException
import com.seroteknoloji.commandcenter.ui.components.playerHint
import com.seroteknoloji.commandcenter.ui.components.trackLines
import com.seroteknoloji.commandcenter.ui.widgets.MediaPart
import com.seroteknoloji.commandcenter.ui.widgets.MediaView
import com.seroteknoloji.commandcenter.ui.widgets.NowPlayingParts
import com.seroteknoloji.commandcenter.ui.widgets.loadMedia
import com.seroteknoloji.commandcenter.ui.widgets.mediaParts
import kotlinx.coroutines.test.runTest
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class MediaWidgetsTest {
    private val all = MediaPart.entries.toSet()
    private val essential = setOf(MediaPart.Transport, MediaPart.SystemVolume, MediaPart.Track)
    private val system = AudioState(50, false)
    private fun media(w: Int, h: Int, sp: Float = 1f) = mediaParts(MediaPart.entries, w.toFloat(), h.toFloat(), sp)

    @Test fun defaultLayoutShowsEverything() {
        for (sp in listOf(1f, 1.3f)) {
            assertEquals(all, media(342, 242, sp))   // dikey 6×5
            assertEquals(all, media(272, 280, sp))   // yatay 5×6
        }
    }

    @Test fun minimumKeepsTrackButtonsAndSystemVolume() {
        assertEquals(essential + MediaPart.VolumeLabel, media(225, 142))   // dikey 4×3
        assertEquals(essential + MediaPart.VolumeLabel, media(216, 136))   // yatay 4×3
        assertEquals(essential, media(216, 136, 1.3f))
        assertEquals(setOf(MediaPart.Transport, MediaPart.Track), mediaParts(NowPlayingParts, 160f, 88f, 1.3f))
    }

    @Test fun partsDropFromTheLeastImportant() {
        val dropped = (280 downTo 64).flatMap { h -> (media(272, h + 1) - media(272, h)).sortedDescending() }
        assertEquals(MediaPart.entries.drop(1).reversed(), dropped)
    }

    @Test fun legacyOnlyWhenPcDoesNotKnowTheOperation() = runTest {
        fun fail(code: String): suspend () -> MediaStatus = { throw ProtocolException(code, code) }
        assertEquals(MediaView(MediaStatus(system = system), true), loadMedia(false, fail(ErrorCodes.UNSUPPORTED)) { system })
        assertEquals(MediaView(MediaStatus(system = system), false), loadMedia(false, { MediaStatus(system = system) }) { error("gerekmez") })
        assertEquals(true, loadMedia(true, { error("yeniden sorulmaz") }) { system }.legacy)
        val e = runCatching { loadMedia(false, fail("internal")) { system } }.exceptionOrNull()
        assertTrue(e is ProtocolException && e.code == "internal")
    }

    @Test fun textsDescribePlayer() {
        val s = MediaStatus(now = NowPlaying("Şarkı", "Sanatçı", "Spotify", "paused"), system = system)
        assertEquals("Şarkı — Sanatçı" to "Spotify · Duraklatıldı", trackLines(s, false))
        assertEquals("Şu an çalan bir şey yok", trackLines(MediaStatus(system = system), false).first)
        assertNotNull(playerHint(s, false))
        assertNull(playerHint(s.copy(player = PlayerVolume(40, false, "Spotify")), false))
    }
}
