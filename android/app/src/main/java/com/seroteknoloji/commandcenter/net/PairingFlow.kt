package com.seroteknoloji.commandcenter.net

import com.seroteknoloji.commandcenter.data.HostEntry
import com.seroteknoloji.commandcenter.data.PairingLink
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.protocol.ProtocolException
import com.seroteknoloji.commandcenter.security.Base64Url
import com.seroteknoloji.commandcenter.security.DeviceSigner
import com.seroteknoloji.commandcenter.security.PinMismatchException

sealed interface PairStep {
    data class Connecting(val host: String) : PairStep
    data class AwaitingApproval(val verifyCode: String) : PairStep
    data class Done(val profile: PcProfile) : PairStep
    data class Failed(val message: String) : PairStep
}

/** QR'dan gelen bilgiyle eşleştirme (02-baglanti-eslestirme.md §3.2). Android'e bağımlı değildir. */
class PairingFlow(private val signer: DeviceSigner) {

    suspend fun run(
        link: PairingLink.Pair,
        deviceName: String, deviceModel: String, osVersion: String?,
        onStep: (PairStep) -> Unit,
    ): PcProfile? {
        val fp = Base64Url.decode(link.certFp)
        var lastError = "PC'ye ulaşılamadı. Telefon ve PC aynı ağda mı?"
        // USB önce; sonra QR'daki adresler sırayla.
        for (host in listOf("127.0.0.1") + link.hosts) {
            onStep(PairStep.Connecting(host))
            val conn = BridgeConnection(Endpoint(host, link.port, fp), signer, if (host == "127.0.0.1") 400 else 2500)
            try {
                val hello = conn.open()
                if (hello.pcId != link.pcId) { conn.close(); lastError = "Bu adreste farklı bir PC yanıt verdi"; continue }
                val result = conn.pair(link.token, deviceName, deviceModel, osVersion) { code -> onStep(PairStep.AwaitingApproval(code)) }
                conn.close()
                val profile = PcProfile(
                    pcId = link.pcId,
                    pcName = result.pcName,
                    certFp = link.certFp,
                    deviceId = result.deviceId,
                    hosts = (listOf(HostEntry(host, conn.endpoint.transport, System.currentTimeMillis())) +
                        (result.endpoints.map { HostEntry(it.addr, it.kind) }) + link.hosts.map { HostEntry(it, "lan") })
                        .filterNot { it.addr == "127.0.0.1" }.distinctBy { it.addr }.take(6),
                    port = link.port,
                    scopes = result.scopes,
                )
                onStep(PairStep.Done(profile))
                return profile
            } catch (e: Throwable) {
                conn.close()
                val reason = conn.closed.takeIf { it.isCompleted }?.let { runCatching { it.await() }.getOrNull() }
                when {
                    e.hasCause<PinMismatchException>() -> lastError = "Bu adresteki PC'nin kimliği QR kodla eşleşmiyor. Bağlantı güvenli değil."
                    reason?.code == 4403 -> { onStep(PairStep.Failed("Kodun süresi dolmuş ya da kullanılmış. PC'de 'Yeni kod'a basıp tekrar tarayın.")); return null }
                    e is ProtocolException && e.code == "unauthenticated" -> { onStep(PairStep.Failed(e.message ?: "PC eşleştirmeyi onaylamadı")); return null }
                    e is ProtocolException && e.code == "closed" && conn.hello != null -> { onStep(PairStep.Failed("Doğrulama kodu eşleşmedi ya da bağlantı kesildi. Tekrar deneyin.")); return null }
                    e is ProtocolException && e.code == "conflict" -> { onStep(PairStep.Failed("PC'de başka bir eşleştirme onay bekliyor")); return null }
                    conn.hello != null -> { onStep(PairStep.Failed(e.message ?: "Eşleştirme tamamlanamadı")); return null }
                }
            }
        }
        onStep(PairStep.Failed(lastError))
        return null
    }
}

private inline fun <reified T : Throwable> Throwable.hasCause(): Boolean {
    var c: Throwable? = this
    while (c != null) { if (c is T) return true; c = c.cause }
    return false
}
