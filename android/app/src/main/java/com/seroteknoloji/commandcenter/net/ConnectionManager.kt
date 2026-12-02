package com.seroteknoloji.commandcenter.net

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.data.ProfileRepository
import com.seroteknoloji.commandcenter.protocol.AlertCleared
import com.seroteknoloji.commandcenter.protocol.AlertRaised
import com.seroteknoloji.commandcenter.protocol.AlertsActive
import com.seroteknoloji.commandcenter.protocol.AuthRefreshed
import com.seroteknoloji.commandcenter.protocol.CloseCodes
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Envelope
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.ProtocolException
import com.seroteknoloji.commandcenter.protocol.SystemInfo
import com.seroteknoloji.commandcenter.protocol.TelemetryFrame
import com.seroteknoloji.commandcenter.protocol.TelemetrySubscribe
import com.seroteknoloji.commandcenter.protocol.TelemetrySubscribed
import com.seroteknoloji.commandcenter.protocol.TelemetryUpdate
import com.seroteknoloji.commandcenter.security.DeviceSigner
import com.seroteknoloji.commandcenter.security.PinMismatchException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.coroutines.sync.withLock
import kotlinx.serialization.json.JsonElement

sealed interface ConnState {
    data object NoProfile : ConnState
    data class Connecting(val profile: PcProfile, val detail: String) : ConnState
    data class Connected(val profile: PcProfile, val conn: BridgeConnection, val transport: String, val scopes: List<String>, val caps: List<String>) : ConnState
    data class Offline(val profile: PcProfile, val reason: String, val retryInMs: Long) : ConnState
    /** PC cihazı tanımıyor (iptal edilmiş ya da kimlik sıfırlanmış): yeniden eşleştirme gerekir. */
    data class Rejected(val profile: PcProfile, val reason: String) : ConnState
    data class Paused(val profile: PcProfile) : ConnState
}

/**
 * Etkin PC'ye bağlantıyı yönetir: aday sırası USB (127.0.0.1) → son LAN adresleri → mDNS → elle/VPN;
 * üstel geri çekilmeyle yeniden bağlanır, ağ değişiminde hemen dener (02-baglanti-eslestirme.md §1).
 */
class ConnectionManager(
    context: Context,
    private val repo: ProfileRepository,
    private val signer: DeviceSigner,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val discovery = Discovery(context)
    private val _state = MutableStateFlow<ConnState>(ConnState.NoProfile)
    private val _telemetry = MutableStateFlow<TelemetryFrame?>(null)
    private val _history = MutableStateFlow<List<TelemetryFrame>>(emptyList())
    private val _alerts = MutableStateFlow<List<AlertRaised>>(emptyList())
    private val _events = MutableSharedFlow<Envelope>(extraBufferCapacity = 32)
    private val _systemInfo = MutableStateFlow<SystemInfo?>(null)
    private val _alertRules = MutableStateFlow<List<com.seroteknoloji.commandcenter.protocol.AlertRule>>(emptyList())
    /** PC'deki eşik kuralları (göstergelerin eşik işaretleri ve kural listesi aynı kaynağı kullanır). */
    val alertRules: StateFlow<List<com.seroteknoloji.commandcenter.protocol.AlertRule>> = _alertRules
    fun setAlertRules(rules: List<com.seroteknoloji.commandcenter.protocol.AlertRule>) { _alertRules.value = rules }
    private val _updateInfo = MutableStateFlow<com.seroteknoloji.commandcenter.protocol.UpdateInfo?>(null)
    /** PC'nin bildirdiği güncelleme durumu (PC sürümü + telefona sunulan APK). */
    val updateInfo: StateFlow<com.seroteknoloji.commandcenter.protocol.UpdateInfo?> = _updateInfo
    private val wake = MutableStateFlow(0)
    private val demand = MutableStateFlow(Demand(foreground = false, holds = 0))
    private var loop: Job? = null
    private var subId: String? = null

    val state: StateFlow<ConnState> = _state.asStateFlow()
    val telemetry: StateFlow<TelemetryFrame?> = _telemetry
    val history: StateFlow<List<TelemetryFrame>> = _history
    val alerts: StateFlow<List<AlertRaised>> = _alerts
    val events: SharedFlow<Envelope> = _events
    val systemInfo: StateFlow<SystemInfo?> = _systemInfo
    var telemetryIntervalMs = 1000

    private data class Demand(val foreground: Boolean, val holds: Int, val monitor: Boolean = false) {
        val wanted get() = foreground || holds > 0 || monitor
    }

    init {
        context.getSystemService(ConnectivityManager::class.java)?.registerDefaultNetworkCallback(object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) { wake.value++ }
            override fun onLost(network: Network) { wake.value++ }
        })
        scope.launch {
            combine(repo.profiles, repo.activePcId, demand) { list, active, d -> Triple(list, active, d) }
                .distinctUntilChanged()
                .collect { (list, active, d) ->
                    val profile = list.firstOrNull { it.pcId == active } ?: list.firstOrNull()
                    restart(profile, d.wanted)
                }
        }
    }

    fun setForeground(fg: Boolean) {
        demand.value = demand.value.copy(foreground = fg)
        val s = _state.value
        if (s is ConnState.Connected) scope.launch { applyTelemetryRate(s.conn, fg) }
    }

    fun setMonitor(enabled: Boolean) { demand.value = demand.value.copy(monitor = enabled) }

    /** Arka plan işi (dosya yükleme) sürerken bağlantıyı açık tutar. */
    suspend fun <T> hold(block: suspend () -> T): T {
        demand.value = demand.value.copy(holds = demand.value.holds + 1)
        try { return block() } finally { demand.value = demand.value.copy(holds = demand.value.holds - 1) }
    }

    suspend fun awaitConnected(timeoutMs: Long): ConnState.Connected? = withTimeoutOrNull(timeoutMs) {
        state.first { it is ConnState.Connected || it is ConnState.Rejected } as? ConnState.Connected
    }

    fun retryNow() { wake.value++ }

    private var current: Pair<String?, Boolean>? = null

    private fun restart(profile: PcProfile?, wanted: Boolean) {
        // Adres listesinin sırası (markHostOk / mDNS güncellemesi) bağlantıyı yeniden başlatmaz.
        val key = profile?.let { "${it.pcId}|${it.deviceId}|${it.manualHost}|${it.port}" } to wanted
        if (current == key) return
        current = key
        loop?.cancel()
        (_state.value as? ConnState.Connected)?.conn?.close()
        _telemetry.value = null; _history.value = emptyList(); _alerts.value = emptyList(); _systemInfo.value = null
        if (profile == null) { _state.value = ConnState.NoProfile; return }
        if (!wanted) { _state.value = ConnState.Paused(profile); return }
        loop = scope.launch { runLoop(profile) }
    }

    private suspend fun runLoop(profile: PcProfile) {
        var backoff = 500L
        var lastWake = wake.value
        while (scope.isActive) {
            val result = connectOnce(profile)
            if (result == null) { backoff = 500L; continue } // bağlantı kuruldu ve kapandı → hemen tekrar dene
            if (_state.value is ConnState.Rejected) return
            _state.value = ConnState.Offline(profile, result, backoff)
            // Geri çekilme süresi boyunca bekle; ağ değişirse beklemeyi kes.
            withTimeoutOrNull(backoff) { wake.first { it != lastWake } }
            lastWake = wake.value
            // Uygulama açıkken en çok 5 sn (PC açılınca / oturum açılınca çabuk bağlansın); arka planda 15 sn.
            backoff = (backoff * 2).coerceAtMost(if (demand.value.foreground) 5_000 else 15_000)
        }
    }

    /** Bağlanır, oturum boyunca bekler. Hata metni döner; oturum normal kapandıysa null. */
    private suspend fun connectOnce(profile: PcProfile): String? {
        // Tüm adresler aynı anda denenir; ilk açılan kazanır. Önceden sırayla ve adres başına 0,9 sn denendiği için
        // VPN (Tailscale/WireGuard) üzerinden ilk el sıkışması bu süreye sığmıyor, uygulama sonsuz döngüde kalıyordu.
        val candidates = buildList {
            add("127.0.0.1" to UsbTimeoutMs)                                   // USB (adb reverse)
            profile.hosts.forEach { add(it.addr to timeoutFor(it.addr, it.kind)) } // son bilinen adresler
            profile.manualHost?.let { add(it to FarTimeoutMs) }                // elle girilen / VPN
        }.distinctBy { it.first }

        var lastError = "PC'ye ulaşılamadı"
        suspend fun attempt(host: String, timeout: Long): BridgeConnection? {
            val conn = BridgeConnection(Endpoint(host, profile.port, profile.certFpBytes), signer, timeout)
            return try { conn.open(timeout + 3000); conn }
            catch (e: Throwable) {
                if (e.findCause<PinMismatchException>() != null) lastError = "Bu adreste farklı bir PC var"
                null
            }
        }

        _state.value = ConnState.Connecting(profile, "Bağlanıyor: " + candidates.filter { it.first != "127.0.0.1" }.joinToString(", ") { it.first }.ifEmpty { "USB" })
        var conn: BridgeConnection? = race(candidates) { (h, t) -> attempt(h, t) }
        if (conn == null) {
            _state.value = ConnState.Connecting(profile, "Ağda aranıyor")
            discovery.find(profile.pcId)?.let { found ->
                conn = attempt(found.host, 1500)
                if (conn != null) repo.updateEndpoints(profile.pcId, listOf(found.host), found.port)
            }
        }
        val c = conn ?: return lastError

        val session = try { c.authenticate(profile.deviceId) }
        catch (e: Throwable) {
            val closed = c.closed.isCompleted
            c.close()
            val code = (e as? ProtocolException)?.code
            if (code == "unauthenticated" || closed && code == "closed") {
                _state.value = ConnState.Rejected(profile, "PC bu cihazı artık tanımıyor. Yeniden eşleştirin.")
                return "reddedildi"
            }
            return e.message ?: "kimlik doğrulanamadı"
        }

        repo.markHostOk(profile.pcId, c.endpoint.host, c.endpoint.transport)
        _state.value = ConnState.Connected(profile, c, c.endpoint.transport, session.scopes, session.caps)

        val sessionJobs = scope.launch {
            launch { c.events.collect { onEvent(it) } }
            launch {
                runCatching { c.request<Empty, SystemInfo>(Ops.SYSTEM_INFO, Empty) }.onSuccess { info ->
                    _systemInfo.value = info
                    if (info.endpoints.isNotEmpty()) runCatching { repo.learnEndpoints(profile.pcId, info.endpoints) }
                    info.wakeMacs.firstOrNull()?.let { mac -> runCatching { repo.learnWakeMac(profile.pcId, mac) } }
                }
                runCatching { _alerts.value = c.request<Empty, AlertsActive>(Ops.ALERTS_ACTIVE, Empty).active }
                runCatching { _alertRules.value = c.request<Empty, com.seroteknoloji.commandcenter.protocol.AlertRules>(Ops.ALERTS_LIST, Empty).rules }
                if ("update" in session.caps) runCatching { _updateInfo.value = c.request<Empty, com.seroteknoloji.commandcenter.protocol.UpdateInfo>(Ops.UPDATE_INFO, Empty) }
                applyTelemetryRate(c, demand.value.foreground)
            }
            // Bekçi: bağlıyken 8 sn'den uzun süre kare gelmezse aboneliği yenile (kendi kendini onarma).
            launch {
                while (isActive) {
                    delay(4000)
                    val expected = if (demand.value.foreground) 8_000 else 20_000
                    if (System.currentTimeMillis() - lastFrameAt > expected) {
                        subMutex.withLock { subId = null; subConn = null }
                        applyTelemetryRate(c, demand.value.foreground)
                    }
                }
            }
            launch {
                while (isActive) {
                    delay(12 * 60_000L) // oturum token'ı 15 dk geçerli
                    runCatching { c.updateSessionToken(c.request<Empty, AuthRefreshed>(Ops.AUTH_REFRESH, Empty).sessionToken) }
                }
            }
        }
        // Yeni bağlantı: eski abonelik kimliği geçersiz.
        val reason = try { c.closed.await() } finally { sessionJobs.cancel(); subId = null; subConn = null }
        if (reason.code == CloseCodes.AUTH_FAILED) {
            _state.value = ConnState.Rejected(profile, "PC bu cihazın erişimini kaldırdı. Yeniden eşleştirin.")
            return "reddedildi"
        }
        return if (reason.code == 1000 || reason.code == 1001) null else BridgeConnection.closeMessage(reason)
    }

    /**
     * Abonelik kimliği bağlantıya özgüdür: yeni bağlantıda (ya da PC "bulunamadı" derse) her zaman yeniden abone olunur.
     * Önceden, iptal edilen bir oturumdan kalan kimlikle "güncelle" gönderilip hata sessizce yutuluyor ve hiç kare gelmiyordu.
     */
    private suspend fun applyTelemetryRate(c: BridgeConnection, foreground: Boolean) = subMutex.withLock {
        val interval = if (foreground) telemetryIntervalMs else 5000
        val existing = subId?.takeIf { subConn === c }
        val updated = existing?.let { id ->
            runCatching { c.request<TelemetryUpdate, TelemetrySubscribed>(Ops.TELEMETRY_UPDATE, TelemetryUpdate(id, interval)).subId }.getOrNull()
        }
        if (updated != null) { subId = updated; return@withLock }
        runCatching { c.request<TelemetrySubscribe, TelemetrySubscribed>(Ops.TELEMETRY_SUBSCRIBE, TelemetrySubscribe(interval, listOf("cpu", "gpu", "ram", "disk", "net"))).subId }
            .onSuccess { subId = it; subConn = c; lastFrameAt = System.currentTimeMillis() }
    }

    private val subMutex = kotlinx.coroutines.sync.Mutex()
    private var subConn: BridgeConnection? = null
    @Volatile private var lastFrameAt = 0L

    private fun onEvent(e: Envelope) {
        when (e.op) {
            Ops.TELEMETRY_FRAME -> runCatching { e.body<TelemetryFrame>() }.onSuccess { f ->
                lastFrameAt = System.currentTimeMillis()
                _telemetry.value = f
                _history.value = (_history.value + f).takeLast(60)
            }
            Ops.ALERT_RAISED -> runCatching { e.body<AlertRaised>() }.onSuccess { a -> _alerts.value = _alerts.value.filterNot { it.ruleId == a.ruleId } + a }
            Ops.ALERT_CLEARED -> runCatching { e.body<AlertCleared>() }.onSuccess { a -> _alerts.value = _alerts.value.filterNot { it.ruleId == a.ruleId } }
        }
        _events.tryEmit(e)
    }

    /** Bağlıysa isteği gönderir; değilse açıklayıcı hata fırlatır. */
    suspend fun requestRaw(op: String, body: JsonElement, timeoutMs: Long = 10_000): Envelope {
        val s = _state.value as? ConnState.Connected ?: throw ProtocolException("offline", "PC'ye bağlı değil")
        return s.conn.requestRaw(op, body, timeoutMs)
    }

    fun connected(): ConnState.Connected? = _state.value as? ConnState.Connected
}

private const val UsbTimeoutMs = 1000L
private const val LanTimeoutMs = 2500L
/** VPN / uzak adresler: mobil veri + WireGuard el sıkışması birkaç saniye sürebilir. */
private const val FarTimeoutMs = 8000L

private fun isCgnat(addr: String): Boolean {
    val p = addr.split('.').mapNotNull { it.toIntOrNull() }
    return p.size == 4 && p[0] == 100 && p[1] in 64..127
}

internal fun timeoutFor(addr: String, kind: String?): Long =
    if (kind == "vpn" || isCgnat(addr)) FarTimeoutMs else LanTimeoutMs

/** Adayları paralel dener; ilk başarılı sonucu döndürür, geç gelen başarılıları kapatır. */
private suspend fun race(candidates: List<Pair<String, Long>>, attempt: suspend (Pair<String, Long>) -> BridgeConnection?): BridgeConnection? =
    kotlinx.coroutines.coroutineScope {
        val winner = kotlinx.coroutines.CompletableDeferred<BridgeConnection?>()
        val jobs = candidates.map { cand ->
            launch {
                val c = attempt(cand)
                if (c != null && !winner.complete(c)) c.close()
            }
        }
        launch { jobs.forEach { it.join() }; winner.complete(null) }
        val w = winner.await()
        jobs.forEach { it.cancel() }
        w
    }

private inline fun <reified T : Throwable> Throwable.findCause(): T? {
    var c: Throwable? = this
    while (c != null) { if (c is T) return c; c = c.cause }
    return null
}

/** Bağlı PC'ye tipli istek. */
suspend inline fun <reified Req, reified Res> ConnectionManager.call(op: String, body: Req, timeoutMs: Long = 10_000): Res =
    requestRaw(op, com.seroteknoloji.commandcenter.protocol.ProtocolJson.encodeToJsonElement(kotlinx.serialization.serializer<Req>(), body), timeoutMs).body()
