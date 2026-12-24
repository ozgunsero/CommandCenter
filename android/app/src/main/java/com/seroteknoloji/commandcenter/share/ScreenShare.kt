package com.seroteknoloji.commandcenter.share

import android.content.Context
import android.media.projection.MediaProjection
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.ProcessLifecycleOwner
import com.seroteknoloji.commandcenter.net.BridgeConnection
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.net.ConnectionManager
import com.seroteknoloji.commandcenter.notify.Notifier
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.PhoneScreenStart
import com.seroteknoloji.commandcenter.protocol.PhoneScreenState
import com.seroteknoloji.commandcenter.protocol.PhoneScreenStop
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChangedBy
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.mapNotNull
import kotlinx.coroutines.launch

/**
 * Telefonun ekranını PC'ye gönderir (04-protokol.md §8.1). PC ister, izni her seferinde Android'in kendi sorusu verir;
 * görüntü uygulamanın var olan bağlantısından gider. İzni [ScreenShareActivity] sorar, yakalamayı [ScreenShareService] açar.
 */
class ScreenShare(private val context: Context, private val connections: ConnectionManager) {
    /** PC'nin süren isteği. */
    class Request internal constructor(val pcName: String) {
        internal val projection = CompletableDeferred<MediaProjection>()
        internal val ended = CompletableDeferred<PhoneScreenState>()

        fun denied() = end("denied")
        fun stopped() = end("stopped")
        fun failed(message: String?) = end("failed", message)
        private fun end(reason: String, message: String? = null) { ended.complete(PhoneScreenState(0, "ended", reason, message)) }
    }

    private val _request = MutableStateFlow<Request?>(null)
    val request: StateFlow<Request?> = _request

    /** Bağlantı koparsa ya da PC durdurursa süren iş iptal olur. */
    suspend fun listen() {
        var streamId = 0
        connections.state.map { it as? ConnState.Connected }.distinctUntilChangedBy { it?.conn }.collectLatest { c ->
            c?.conn?.events?.mapNotNull { e ->
                when (e.op) {
                    Ops.PHONE_SCREEN_START -> runCatching { e.body<PhoneScreenStart>() }.getOrNull()?.also { streamId = it.streamId }
                    Ops.PHONE_SCREEN_STOP -> runCatching { e.body<PhoneScreenStop>() }.getOrNull()?.takeIf { it.streamId == streamId }
                    else -> null
                }
            }?.collectLatest { m ->
                // Paylaşırken uygulama arka plana geçer; bağlantı açık tutulmazsa görüntü kesilir.
                if (m is PhoneScreenStart) connections.hold { serve(c, m) }
            }
        }
    }

    private suspend fun serve(c: ConnState.Connected, start: PhoneScreenStart) {
        suspend fun tell(s: PhoneScreenState) {
            try { c.conn.request<PhoneScreenState, Empty>(Ops.PHONE_SCREEN_STATE, s.copy(streamId = start.streamId)) }
            catch (e: CancellationException) { throw e }
            catch (_: Exception) { }   // bağlantı koptuysa collectLatest zaten iptal eder
        }
        val r = Request(c.profile.pcName)
        _request.value = r
        try {
            if (ProcessLifecycleOwner.get().lifecycle.currentState.isAtLeast(Lifecycle.State.STARTED)) {
                context.startActivity(ScreenShareActivity.intent(context))
                tell(PhoneScreenState(0, "asking", "app"))
            } else if (Notifier.screenRequest(context, r.pcName)) tell(PhoneScreenState(0, "asking", "notification"))
            else return tell(PhoneScreenState(0, "ended", "hidden"))

            coroutineScope {
                val sharing = launch {
                    val projection = r.projection.await()
                    tell(PhoneScreenState(0, "live"))
                    launch { keepAlive(c.conn) }
                    try { ScreenStreamer(context, projection, start, c.conn).run() }
                    catch (e: CancellationException) { throw e }
                    catch (e: Exception) { r.failed(e.message ?: e.javaClass.simpleName) }
                }
                val end = r.ended.await()
                sharing.cancelAndJoin()
                tell(end)
            }
        } finally {
            _request.value = null   // soru ve ön plan hizmeti bunu görüp kapanır
            Notifier.clearScreenRequest(context)
        }
    }

    /**
     * Durağan ekranda kare gitmediği için kopan ağ kendini belli etmez. PC 10 saniye ses gelmezse paylaşımı biter sayar;
     * telefon da yanıtsız kalan bağlantıyı kapatır ki uygulama yeniden bağlansın.
     */
    private suspend fun keepAlive(conn: BridgeConnection) {
        while (true) {
            delay(3_000)
            try { conn.request<Empty, Empty>(Ops.PING, Empty, timeoutMs = 10_000) }
            catch (e: CancellationException) { throw e }
            catch (_: Exception) { return conn.close(1001, "no answer") }
        }
    }
}
