package com.seroteknoloji.commandcenter.share

import android.content.Context
import android.graphics.Point
import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaFormat
import android.media.projection.MediaProjection
import android.os.PowerManager
import android.view.Display
import android.view.Surface
import com.seroteknoloji.commandcenter.net.BridgeConnection
import com.seroteknoloji.commandcenter.protocol.PhoneScreenFrame
import com.seroteknoloji.commandcenter.protocol.PhoneScreenStart
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import java.io.IOException

internal data class VideoSize(val width: Int, val height: Int) {
    companion object {
        /** Ekranı uzun kenarı [maxSide]'ı geçmeyecek biçimde küçültür (büyütmez) ve 8'in katına yuvarlar (H.264 için güvenli). */
        fun fit(width: Int, height: Int, maxSide: Int): VideoSize {
            val scale = minOf(1.0, maxSide.toDouble() / maxOf(width, height))
            fun side(v: Int) = ((v * scale / 8).toInt() * 8).coerceAtLeast(16)
            return VideoSize(side(width), side(height))
        }
    }
}

/**
 * Yolda olan, PC'nin henüz göstermediği kareler. Yer kalmayınca kodlayıcı bekletilir ve Android o arada kare üretmez:
 * yavaş ağda görüntü seyrekleşir ama geride kalmaz.
 */
internal class SendWindow {
    private val sent = ArrayDeque<Pair<Long, Int>>()
    private var bytes = 0

    val hasRoom get() = sent.size < MaxFrames && bytes < MaxBytes
    fun sent(seq: Long, size: Int) { sent.addLast(seq to size); bytes += size }
    fun acked(seq: Long) { while (sent.isNotEmpty() && sent.first().first <= seq) bytes -= sent.removeFirst().second }

    private companion object { const val MaxFrames = 8; const val MaxBytes = 512 * 1024 }
}

/** Ekranı H.264 olarak [conn]'a akıtır; iptal edilene ya da hata çıkana kadar sürer. */
internal class ScreenStreamer(
    private val context: Context,
    private val projection: MediaProjection,
    private val start: PhoneScreenStart,
    private val conn: BridgeConnection,
) {
    private val screen = context.getSystemService(DisplayManager::class.java).getDisplay(Display.DEFAULT_DISPLAY)
    private val window = SendWindow()
    private var display: VirtualDisplay? = null
    private var seq = 0L

    suspend fun run() = withContext(Dispatchers.IO) {
        // Ekran kendiliğinden kapanırsa Android 15 ve üstü paylaşımı bitirir ve izin baştan istenir.
        @Suppress("DEPRECATION") val awake = context.getSystemService(PowerManager::class.java)
            .newWakeLock(PowerManager.SCREEN_DIM_WAKE_LOCK, "CommandCenter:screen-share")
        try {
            @Suppress("WakelockTimeout") awake.acquire()
            var maxSide = start.maxSide
            while (true) {
                val before = seq
                try { streamUntilResized(maxSide) }
                catch (e: Exception) {
                    // Bazı telefonların kodlayıcısı büyük boyutları reddeder: hiç kare çıkmadıysa küçüğü denenir.
                    val smaller = Smaller.firstOrNull { it < maxSide }
                    if (e is CancellationException || e is IOException || seq != before || smaller == null) throw e
                    maxSide = smaller
                }
            }
        } finally {
            display?.release()
            if (awake.isHeld) awake.release()
        }
    }

    private fun size(maxSide: Int): VideoSize {
        val p = Point()
        @Suppress("DEPRECATION") screen.getRealSize(p)
        return VideoSize.fit(p.x, p.y, maxSide)
    }

    /** Telefon dönünce döner; yeni boyut yeni bir kodlayıcı ister. */
    private suspend fun streamUntilResized(maxSide: Int) {
        val size = size(maxSide)
        val codec = MediaCodec.createEncoderByType(MediaFormat.MIMETYPE_VIDEO_AVC)
        var surface: Surface? = null
        try {
            codec.configure(format(size), null, null, MediaCodec.CONFIGURE_FLAG_ENCODE)
            surface = codec.createInputSurface()
            codec.start()
            show(size, surface)
            val info = MediaCodec.BufferInfo()
            var config = ByteArray(0)
            while (size(maxSide) == size) {
                awaitRoom()
                currentCoroutineContext().ensureActive()
                val i = codec.dequeueOutputBuffer(info, 100_000)
                if (i < 0) continue
                val data = codec.getOutputBuffer(i)!!.apply { position(info.offset); limit(info.offset + info.size) }
                if (info.flags and MediaCodec.BUFFER_FLAG_CODEC_CONFIG != 0) config = ByteArray(info.size).also { data.get(it) }
                else if (info.size > 0) send(size, info, config, data)
                codec.releaseOutputBuffer(i, false)
            }
        } finally {
            display?.surface = null
            runCatching { codec.stop() }   // kodlayıcı hatalıysa atar; bırakmak yine gerekir
            codec.release()
            surface?.release()
        }
    }

    private fun format(size: VideoSize) = MediaFormat.createVideoFormat(MediaFormat.MIMETYPE_VIDEO_AVC, size.width, size.height).apply {
        setInteger(MediaFormat.KEY_COLOR_FORMAT, MediaCodecInfo.CodecCapabilities.COLOR_FormatSurface)
        setInteger(MediaFormat.KEY_COLOR_RANGE, MediaFormat.COLOR_RANGE_LIMITED)
        setInteger(MediaFormat.KEY_BIT_RATE, start.bitRate)
        setInteger(MediaFormat.KEY_FRAME_RATE, start.fps)
        setFloat("max-fps-to-encoder", start.fps.toFloat())   // MediaFormat.KEY_MAX_FPS_TO_ENCODER (API 29)
        setInteger(MediaFormat.KEY_I_FRAME_INTERVAL, 10)
        setInteger(MediaFormat.KEY_PRIORITY, 0)               // gerçek zamanlı
        setLong(MediaFormat.KEY_REPEAT_PREVIOUS_FRAME_AFTER, 100_000)   // ekran durunca son kare netleşir
    }

    /** Android 14 ve üstü bir izinle yalnızca bir sanal ekran açar; dönüşte aynısı yeniden boyutlanır. */
    private fun show(size: VideoSize, surface: Surface) {
        val dpi = context.resources.displayMetrics.densityDpi
        val d = display
        if (d == null) {
            display = projection.createVirtualDisplay("CommandCenter", size.width, size.height, dpi, DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR, surface, null, null)
                ?: throw IllegalStateException("sanal ekran açılamadı")
        } else {
            d.resize(size.width, size.height, dpi)
            d.surface = surface
        }
    }

    private suspend fun awaitRoom() {
        fun room(): Boolean {
            conn.screenAck.value.let { if (it.streamId == start.streamId) window.acked(it.seq) }
            return window.hasRoom
        }
        if (!room()) withTimeoutOrNull(NoAckMs) { conn.screenAck.first { room() } } ?: throw IOException("PC görüntüyü almıyor")
    }

    private fun send(size: VideoSize, info: MediaCodec.BufferInfo, config: ByteArray, data: java.nio.ByteBuffer) {
        val key = info.flags and MediaCodec.BUFFER_FLAG_KEY_FRAME != 0
        val frame = PhoneScreenFrame.encode(start.streamId, ++seq, info.presentationTimeUs, size.width, size.height, key, config, data)
        window.sent(seq, frame.size)
        if (!conn.sendFrame(frame)) throw IOException("bağlantı kapandı")
    }

    private companion object {
        val Smaller = listOf(1600, 1280, 1024, 800)
        const val NoAckMs = 15_000L
    }
}
