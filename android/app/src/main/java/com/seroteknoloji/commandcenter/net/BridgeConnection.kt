package com.seroteknoloji.commandcenter.net

import com.seroteknoloji.commandcenter.protocol.AuthResponse
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Envelope
import com.seroteknoloji.commandcenter.protocol.ErrorBody
import com.seroteknoloji.commandcenter.protocol.Hello
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.PairPending
import com.seroteknoloji.commandcenter.protocol.PairRequest
import com.seroteknoloji.commandcenter.protocol.PairResult
import com.seroteknoloji.commandcenter.protocol.PhoneScreenAck
import com.seroteknoloji.commandcenter.protocol.ProtocolException
import com.seroteknoloji.commandcenter.protocol.ProtocolInfo
import com.seroteknoloji.commandcenter.protocol.ProtocolJson
import com.seroteknoloji.commandcenter.protocol.SessionReady
import com.seroteknoloji.commandcenter.security.Base64Url
import com.seroteknoloji.commandcenter.security.DeviceSigner
import com.seroteknoloji.commandcenter.security.SignaturePayloads
import com.seroteknoloji.commandcenter.security.SpkiPinningTrustManager
import com.seroteknoloji.commandcenter.security.VerifyCode
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.serialization.json.encodeToJsonElement
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okio.ByteString.Companion.toByteString
import java.net.InetAddress
import java.net.Socket
import java.security.SecureRandom
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicLong
import javax.net.SocketFactory

data class Endpoint(val host: String, val port: Int, val certFp: ByteArray) {
    val baseUrl: String get() = "https://${hostForUrl()}:$port"
    val wsUrl: String get() = "wss://${hostForUrl()}:$port/v1/ws"
    private fun hostForUrl() = if (host.contains(':')) "[$host]" else host
    val transport: String get() = when {
        host == "127.0.0.1" || host == "localhost" -> "usb"
        host.startsWith("100.") && (host.split('.').getOrNull(1)?.toIntOrNull() ?: 0) in 64..127 -> "vpn"
        else -> "lan"
    }
    override fun equals(other: Any?) = other is Endpoint && host == other.host && port == other.port && certFp.contentEquals(other.certFp)
    override fun hashCode() = host.hashCode() * 31 + port
}

data class CloseReason(val code: Int, val reason: String, val error: Throwable? = null)

/** Küçük mesajlar bekletilmeden gider (Nagle kapalı); yoksa art arda gelen touchpad hareketleri birikip geç ulaşır. */
private object PromptSockets : SocketFactory() {
    override fun createSocket() = Socket().apply { tcpNoDelay = true }
    override fun createSocket(host: String?, port: Int) = Socket(host, port).apply { tcpNoDelay = true }
    override fun createSocket(host: String?, port: Int, localHost: InetAddress?, localPort: Int) = Socket(host, port, localHost, localPort).apply { tcpNoDelay = true }
    override fun createSocket(host: InetAddress?, port: Int) = Socket(host, port).apply { tcpNoDelay = true }
    override fun createSocket(address: InetAddress?, port: Int, localAddress: InetAddress?, localPort: Int) = Socket(address, port, localAddress, localPort).apply { tcpNoDelay = true }
}

object HttpClients {
    private val base = OkHttpClient.Builder()
        .socketFactory(PromptSockets)
        .connectTimeout(3, TimeUnit.SECONDS)
        .readTimeout(30, TimeUnit.SECONDS)
        .writeTimeout(60, TimeUnit.SECONDS)
        .build()

    /** İnternet (hava durumu): sistemin sertifika denetimiyle, PC bağlantısının ayarları olmadan. */
    val web: OkHttpClient by lazy { OkHttpClient.Builder().callTimeout(20, TimeUnit.SECONDS).build() }

    /** Sertifika parmak izine sabitlenmiş istemci. Ana bilgisayar adı doğrulanmaz: kimlik, IP değil SPKI'dır. */
    fun pinned(certFp: ByteArray, connectTimeoutMs: Long = 3000): OkHttpClient {
        val tm = SpkiPinningTrustManager(certFp)
        return base.newBuilder()
            .sslSocketFactory(tm.socketFactory(), tm)
            .hostnameVerifier { _, _ -> true }
            .connectTimeout(connectTimeoutMs, TimeUnit.MILLISECONDS)
            .build()
    }
}

/**
 * Tek bir WSS bağlantısı (04-protokol.md). Android'e bağımlı değildir; JVM testlerinde gerçek PC sunucusuna karşı çalışır.
 */
class BridgeConnection(
    val endpoint: Endpoint,
    private val signer: DeviceSigner,
    connectTimeoutMs: Long = 3000,
) {
    private val client = HttpClients.pinned(endpoint.certFp, connectTimeoutMs)
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val ids = AtomicLong(0)
    private val pending = ConcurrentHashMap<Long, CompletableDeferred<Envelope>>()
    private val helloDeferred = CompletableDeferred<Hello>()
    private val _events = MutableSharedFlow<Envelope>(extraBufferCapacity = 64)
    private val _frames = MutableSharedFlow<com.seroteknoloji.commandcenter.protocol.ScreenFrameData>(extraBufferCapacity = 2, onBufferOverflow = kotlinx.coroutines.channels.BufferOverflow.DROP_OLDEST)
    /** Ekran önizleme kareleri (ikili WS çerçeveleri). */
    val frames: SharedFlow<com.seroteknoloji.commandcenter.protocol.ScreenFrameData> = _frames
    private val _screenAck = MutableStateFlow(PhoneScreenAck(0, 0))
    /** PC'nin gösterdiği son telefon ekranı karesi. Durum akışıdır: [events]'in aksine en son onay hiç kaybolmaz. */
    val screenAck: StateFlow<PhoneScreenAck> = _screenAck
    private var ws: WebSocket? = null

    val events: SharedFlow<Envelope> = _events
    val closed = CompletableDeferred<CloseReason>()
    var hello: Hello? = null; private set
    var session: SessionReady? = null; private set

    /** Bağlanır ve sunucunun hello mesajını bekler. Parmak izi tutmazsa PinMismatchException fırlar. */
    suspend fun open(timeoutMs: Long = 5000): Hello {
        val req = Request.Builder().url(endpoint.wsUrl).build()
        ws = client.newWebSocket(req, Listener())
        return try {
            withTimeout(timeoutMs) {
                val h = helloDeferred.await()
                if (ProtocolInfo.VERSION !in h.proto.min..h.proto.max) throw ProtocolException("unsupported", "PC protokol sürümü uyumsuz (${h.proto.min}-${h.proto.max})")
                hello = h
                h
            }
        } catch (e: Throwable) {
            close(); throw (closed.takeIf { it.isCompleted }?.getCompleted()?.error ?: e)
        }
    }

    /** QR'daki token ile eşleştirme. [onPending], PC onayı beklerken doğrulama koduyla çağrılır. */
    suspend fun pair(token: String, deviceName: String, deviceModel: String, osVersion: String?, onPending: (String) -> Unit): PairResult {
        val h = hello ?: error("önce open()")
        val tokenBytes = Base64Url.decode(token)
        val nonce = Base64Url.decode(h.serverNonce)
        val pub = signer.publicKeySpki
        val sig = signer.sign(SignaturePayloads.pair(nonce, endpoint.certFp, tokenBytes))
        val expectedCode = VerifyCode.compute(tokenBytes, pub, endpoint.certFp)

        val job = scope.launch {
            events.collect { e ->
                if (e.op == Ops.PAIR_PENDING) {
                    val code = e.body<PairPending>().verifyCode
                    // Kod yerel olarak da hesaplanır: PC'den gelen farklıysa araya giren biri vardır.
                    if (code != expectedCode) { close(); return@collect }
                    onPending(code)
                }
            }
        }
        try {
            return request(Ops.PAIR_REQUEST, PairRequest(token, Base64Url.encode(pub), deviceName, deviceModel, osVersion, Base64Url.encode(sig)), timeoutMs = 75_000)
        } finally { job.cancel() }
    }

    suspend fun authenticate(deviceId: String): SessionReady {
        val h = hello ?: error("önce open()")
        val clientNonce = ByteArray(32).also { SecureRandom().nextBytes(it) }
        val ts = System.currentTimeMillis()
        val sig = signer.sign(SignaturePayloads.auth(Base64Url.decode(h.serverNonce), clientNonce, endpoint.certFp, deviceId, ts))
        val s: SessionReady = request(Ops.AUTH_RESPONSE, AuthResponse(deviceId, Base64Url.encode(clientNonce), ts, Base64Url.encode(sig), ProtocolInfo.VERSION))
        session = s
        startKeepAlive()
        return s
    }

    fun updateSessionToken(token: String) { session = session?.copy(sessionToken = token) }

    suspend inline fun <reified Req, reified Res> request(op: String, body: Req, timeoutMs: Long = 10_000): Res {
        val env = requestRaw(op, ProtocolJson.encodeToJsonElement(body), timeoutMs)
        return env.body()
    }

    suspend fun requestRaw(op: String, body: kotlinx.serialization.json.JsonElement, timeoutMs: Long = 10_000): Envelope {
        val id = ids.incrementAndGet()
        val deferred = CompletableDeferred<Envelope>()
        pending[id] = deferred
        val socket = ws ?: throw ProtocolException("closed", "bağlantı yok")
        val text = Envelope(Envelope.REQ, id, op, System.currentTimeMillis(), body).toJson()
        if (!socket.send(text)) { pending.remove(id); throw ProtocolException("closed", "bağlantı kapalı") }
        try {
            // withTimeout'un istisnası bir CancellationException'dır: çağıranı hata yerine sessizce iptal ederdi.
            val res = withTimeoutOrNull(timeoutMs) { deferred.await() } ?: throw ProtocolException("timeout", "PC yanıt vermedi")
            if (res.t == Envelope.ERR) {
                val err = res.body<ErrorBody>()
                throw ProtocolException(err.code, err.message ?: err.code)
            }
            return res
        } finally { pending.remove(id) }
    }

    /** Sunucu 45 sn mesajsız kalan bağlantıyı kapatır; uygulama düzeyinde ping gönderilir. */
    private fun startKeepAlive() = scope.launch {
        while (isActive && !closed.isCompleted) {
            delay(15_000)
            runCatching { requestRaw(Ops.PING, ProtocolJson.encodeToJsonElement(Empty), 10_000) }
        }
    }

    /** Telefon ekranının bir karesini kuyruğa koyar; bağlantı kapalıysa false. */
    fun sendFrame(frame: ByteArray): Boolean = ws?.send(frame.toByteString()) ?: false

    fun close(code: Int = 1000, reason: String = "bye") {
        ws?.close(code, reason)
        finish(CloseReason(code, reason))
    }

    private fun finish(r: CloseReason) {
        if (closed.complete(r)) {
            pending.values.forEach { it.completeExceptionally(ProtocolException("closed", closeMessage(r))) }
            pending.clear()
            helloDeferred.completeExceptionally(r.error ?: ProtocolException("closed", closeMessage(r)))
            scope.cancel()
        }
    }

    private inner class Listener : WebSocketListener() {
        override fun onMessage(webSocket: WebSocket, text: String) {
            val env = runCatching { Envelope.parse(text) }.getOrNull() ?: return
            when {
                env.op == Ops.HELLO && env.t == Envelope.EVT -> runCatching { helloDeferred.complete(env.body<Hello>()) }
                env.id != null && (env.t == Envelope.RES || env.t == Envelope.ERR) -> pending[env.id]?.complete(env)
                env.op == Ops.PHONE_SCREEN_ACK -> runCatching { _screenAck.value = env.body() }
                else -> _events.tryEmit(env)
            }
        }
        override fun onMessage(webSocket: WebSocket, bytes: okio.ByteString) {
            com.seroteknoloji.commandcenter.protocol.ScreenFrameData.parse(bytes.toByteArray())?.let { _frames.tryEmit(it) }
        }
        override fun onClosing(webSocket: WebSocket, code: Int, reason: String) { webSocket.close(1000, null); finish(CloseReason(code, reason)) }
        override fun onClosed(webSocket: WebSocket, code: Int, reason: String) = finish(CloseReason(code, reason))
        override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) = finish(CloseReason(-1, t.message ?: "hata", t))
    }

    companion object {
        fun closeMessage(r: CloseReason): String = when (r.code) {
            4401 -> "PC bu cihazı tanımıyor veya erişimini kaldırdı"
            4403 -> "PC'de eşleştirme penceresi kapalı — QR kodu yenileyin"
            4408 -> "El sıkışma zaman aşımı"
            4426 -> "Protokol sürümü uyumsuz — uygulamaları güncelleyin"
            4429 -> "Çok fazla başarısız deneme — biraz sonra tekrar deneyin"
            -1 -> r.error?.message ?: "Bağlantı hatası"
            else -> r.reason.ifBlank { "Bağlantı kapandı" }
        }
    }
}
