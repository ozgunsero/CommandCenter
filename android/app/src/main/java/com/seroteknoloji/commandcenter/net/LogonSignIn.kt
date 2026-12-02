package com.seroteknoloji.commandcenter.net

import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.ProtocolException
import com.seroteknoloji.commandcenter.protocol.SessionUnlockReq
import com.seroteknoloji.commandcenter.security.DeviceSigner
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Açılış ekranındaki PC'ye telefondan giriş. Kimse oturum açmamışken PC'deki "CommandCenterLogon" hizmeti ana portun bir
 * eksiğini dinler; aynı TLS kimliği (parmak izi) ve aynı cihaz imzası kullanılır, yalnızca session.unlock kabul edilir.
 */
object LogonSignIn {
    const val CAP = "logon"

    fun port(profile: PcProfile) = profile.port - 1

    /** Adresleri paralel dener, açılış ekranı hizmetine bağlanır, kimliği doğrular ve şifreyi gönderir. */
    suspend fun unlock(profile: PcProfile, signer: DeviceSigner, password: String) {
        val candidates = buildList {
            add("127.0.0.1" to 1000L)   // USB (adb reverse); açılış ekranında genelde yoktur ama zararsız
            profile.hosts.forEach { add(it.addr to timeoutFor(it.addr, it.kind)) }
            profile.manualHost?.let { add(it to 8000L) }
        }.distinctBy { it.first }
        if (candidates.isEmpty()) throw ProtocolException("offline", "PC'nin adresi bilinmiyor; bir kez aynı ağda bağlanın")

        val conn = coroutineScope {
            val winner = CompletableDeferred<BridgeConnection>()
            val jobs = candidates.map { (host, timeout) ->
                launch {
                    val c = BridgeConnection(Endpoint(host, port(profile), profile.certFpBytes), signer, timeout)
                    val ok = runCatching { c.open(timeout + 3000) }.getOrNull()
                    if (ok == null || !winner.complete(c)) c.close()
                }
            }
            val found = withTimeoutOrNull(candidates.maxOf { it.second } + 4000) { winner.await() }
            jobs.forEach { it.cancel() }
            found
        } ?: throw ProtocolException("offline",
            "PC açılış ekranında bulunamadı. PC açık mı ve PC'de 'Açılışta da telefondan giriş' açık mı?")

        try {
            val hello = conn.hello ?: throw ProtocolException("offline", "PC yanıt vermedi")
            if (hello.pcId != profile.pcId) throw ProtocolException("offline", "Bu adreste başka bir PC var")
            if (CAP !in hello.caps) throw ProtocolException(ALREADY_SIGNED_IN, "PC'de zaten oturum açık; birkaç saniye içinde bağlanılacak")
            conn.authenticate(profile.deviceId)
            conn.request<SessionUnlockReq, Empty>(Ops.SESSION_UNLOCK, SessionUnlockReq(password), timeoutMs = 45_000)
        } finally {
            conn.close()
        }
    }

    private fun prefs(c: android.content.Context) = c.getSharedPreferences("logon_pcs", android.content.Context.MODE_PRIVATE)

    /** PC, bağlıyken "açılışta telefondan giriş hazır" dediyse (logon yeteneği) bu PC için hatırlanır. */
    fun remember(c: android.content.Context, pcId: String, enabled: Boolean) {
        if (prefs(c).getBoolean(pcId, false) != enabled) prefs(c).edit().putBoolean(pcId, enabled).apply()
    }

    fun enabled(c: android.content.Context, pcId: String): Boolean = prefs(c).getBoolean(pcId, false)

    /** Hizmet yerine CommandCenter yanıt verdi: PC'de oturum zaten açık. */
    const val ALREADY_SIGNED_IN = "already_signed_in"
}
