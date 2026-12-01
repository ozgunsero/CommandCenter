package com.seroteknoloji.commandcenter.net

import android.content.Context
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.os.Build
import com.seroteknoloji.commandcenter.protocol.ProtocolInfo
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.coroutines.flow.firstOrNull
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withTimeoutOrNull
import java.net.Inet4Address
import kotlin.coroutines.resume

/** mDNS / DNS-SD ile `_ccbridge._tcp` keşfi (02-baglanti-eslestirme.md §2). */
class Discovery(context: Context) {
    private val nsd = context.getSystemService(NsdManager::class.java)

    data class Found(val pcId: String, val name: String, val host: String, val port: Int, val fpShort: String?)

    /** pc_id'si eşleşen PC'nin güncel adresini arar (DHCP ile IP değiştiyse). */
    suspend fun find(pcId: String, timeoutMs: Long = 2500): Found? = withTimeoutOrNull(timeoutMs) {
        callbackFlow {
            val listener = object : NsdManager.DiscoveryListener {
                override fun onDiscoveryStarted(serviceType: String) {}
                override fun onDiscoveryStopped(serviceType: String) {}
                override fun onStartDiscoveryFailed(serviceType: String, errorCode: Int) { close() }
                override fun onStopDiscoveryFailed(serviceType: String, errorCode: Int) {}
                override fun onServiceLost(serviceInfo: NsdServiceInfo) {}
                override fun onServiceFound(serviceInfo: NsdServiceInfo) {
                    resolve(serviceInfo) { r -> r?.let { if (it.pcId == pcId) trySend(it) } }
                }
            }
            nsd.discoverServices(ProtocolInfo.SERVICE_TYPE, NsdManager.PROTOCOL_DNS_SD, listener)
            awaitClose { runCatching { nsd.stopServiceDiscovery(listener) } }
        }.firstOrNull()
    }

    @Suppress("DEPRECATION")
    private fun resolve(info: NsdServiceInfo, done: (Found?) -> Unit) {
        val cb = object : NsdManager.ResolveListener {
            override fun onResolveFailed(serviceInfo: NsdServiceInfo, errorCode: Int) = done(null)
            override fun onServiceResolved(s: NsdServiceInfo) {
                val attrs = s.attributes.mapValues { (_, v) -> v?.let { String(it) } }
                val host = if (Build.VERSION.SDK_INT >= 34) s.hostAddresses.firstOrNull { it is Inet4Address }?.hostAddress ?: s.hostAddresses.firstOrNull()?.hostAddress
                           else s.host?.hostAddress
                if (host == null || attrs["id"] == null) { done(null); return }
                done(Found(attrs["id"]!!, s.serviceName, host, s.port, attrs["fp"]))
            }
        }
        runCatching { nsd.resolveService(info, cb) }.onFailure { done(null) }
    }
}
