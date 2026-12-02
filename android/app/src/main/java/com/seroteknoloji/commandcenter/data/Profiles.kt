package com.seroteknoloji.commandcenter.data

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import com.seroteknoloji.commandcenter.protocol.ProtocolInfo
import com.seroteknoloji.commandcenter.protocol.ProtocolJson
import com.seroteknoloji.commandcenter.security.Base64Url
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.serialization.Serializable
import kotlinx.serialization.builtins.ListSerializer
import java.net.URLDecoder
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

@Serializable
data class HostEntry(val addr: String, val kind: String, val lastOk: Long? = null)

/** Eşleşmiş bir PC (02-baglanti-eslestirme.md §3.3). Kimlik IP'ye değil pc_id + sertifika parmak izine bağlıdır. */
@Serializable
data class PcProfile(
    val pcId: String,
    val pcName: String,
    val certFp: String,
    val deviceId: String,
    val hosts: List<HostEntry>,
    val port: Int = ProtocolInfo.DEFAULT_PORT,
    val scopes: List<String> = emptyList(),
    val manualHost: String? = null,
    val pairedAt: Long = System.currentTimeMillis(),
    /** Wake-on-LAN için PC'nin Ethernet MAC adresi (PC bildirir ya da elle girilir). */
    val wakeMac: String? = null,
    /** Dışarıdan açma için modem (Keenetic) adresi ve kullanıcı adı; şifre UnlockVault'ta parmak iziyle saklanır. */
    val routerUrl: String? = null,
    val routerLogin: String? = null,
) {
    val certFpBytes: ByteArray get() = Base64Url.decode(certFp)
}

/** QR / derin bağlantı içeriği. */
sealed interface PairingLink {
    val pcId: String; val pcName: String; val hosts: List<String>; val port: Int; val certFp: String

    data class Pair(
        override val pcId: String, override val pcName: String, override val hosts: List<String>, override val port: Int,
        override val certFp: String, val token: String, val expiresAt: Long,
    ) : PairingLink

    data class EndpointUpdate(
        override val pcId: String, override val pcName: String, override val hosts: List<String>, override val port: Int,
        override val certFp: String,
    ) : PairingLink

    companion object {
        /** `ccbridge://pair?...` veya `ccbridge://endpoint?...`; geçersizse açıklayıcı hata. */
        fun parse(uri: String): Result<PairingLink> = runCatching {
            require(uri.startsWith("ccbridge://")) { "Bu bir CommandCenter kodu değil" }
            val kind = uri.removePrefix("ccbridge://").substringBefore('?')
            val q = uri.substringAfter('?', "").split('&').filter { it.contains('=') }
                .associate { it.substringBefore('=') to URLDecoder.decode(it.substringAfter('='), "UTF-8") }
            val v = q["v"]?.toIntOrNull() ?: 0
            require(v == ProtocolInfo.VERSION) { "Kod farklı bir sürüm için (v$v) — uygulamaları güncelleyin" }
            val id = q["id"].orEmpty()
            require(Regex("^[A-Z2-7]{16}$").matches(id)) { "PC kimliği geçersiz" }
            val fp = q["fp"].orEmpty()
            require(runCatching { Base64Url.decode(fp).size == 32 }.getOrDefault(false)) { "Sertifika parmak izi geçersiz" }
            val hosts = q["h"].orEmpty().split(',').map { it.trim() }.filter { it.isNotEmpty() }.take(4)
            require(hosts.isNotEmpty()) { "Kodda PC adresi yok" }
            val port = q["p"]?.toIntOrNull()?.takeIf { it in 1..65535 } ?: ProtocolInfo.DEFAULT_PORT
            val name = q["n"].orEmpty().ifBlank { "PC" }
            when (kind) {
                "pair" -> {
                    val token = q["t"].orEmpty()
                    require(runCatching { Base64Url.decode(token).size == 16 }.getOrDefault(false)) { "Eşleştirme kodu geçersiz" }
                    val exp = (q["e"]?.toLongOrNull() ?: 0) * 1000
                    require(exp > System.currentTimeMillis() - 5_000) { "Kodun süresi dolmuş — PC'de 'Yeni kod'a basın" }
                    Pair(id, name, hosts, port, fp, token, exp)
                }
                "endpoint" -> EndpointUpdate(id, name, hosts, port, fp)
                else -> throw IllegalArgumentException("Bilinmeyen kod türü: $kind")
            }
        }
    }
}

private val Context.store by preferencesDataStore("profiles")

/**
 * Profiller Keystore'daki AES-GCM anahtarıyla şifrelenmiş olarak DataStore'da tutulur
 * (yedeklemeye dahil edilmez; cihaz anahtarı zaten taşınamaz).
 */
private const val MaxHosts = 8

class ProfileRepository(private val context: Context) {
    private val profilesKey = stringPreferencesKey("profiles.v1")
    private val activeKey = stringPreferencesKey("active.v1")
    private val serializer = ListSerializer(PcProfile.serializer())

    val profiles: Flow<List<PcProfile>> = context.store.data.map { p ->
        p[profilesKey]?.let { enc -> runCatching { ProtocolJson.decodeFromString(serializer, SecretBox.open(enc)) }.getOrNull() } ?: emptyList()
    }
    val activePcId: Flow<String?> = context.store.data.map { it[activeKey] }

    suspend fun all(): List<PcProfile> = profiles.first()

    suspend fun upsert(profile: PcProfile) = mutate { list -> list.filterNot { it.pcId == profile.pcId } + profile }

    suspend fun remove(pcId: String) {
        mutate { list -> list.filterNot { it.pcId == pcId } }
        context.store.edit { if (it[activeKey] == pcId) it.remove(activeKey) }
    }

    suspend fun setActive(pcId: String) { context.store.edit { it[activeKey] = pcId } }

    /** Başarılı bağlantıda adres listesini öne alır (son çalışan ilk denenir). */
    suspend fun markHostOk(pcId: String, addr: String, kind: String) = mutate { list ->
        list.map { p ->
            if (p.pcId != pcId) p else {
                val rest = p.hosts.filterNot { it.addr == addr }
                p.copy(hosts = (listOf(HostEntry(addr, kind, System.currentTimeMillis())) + rest).take(MaxHosts))
            }
        }
    }

    suspend fun updateEndpoints(pcId: String, hosts: List<String>, port: Int, pcName: String? = null) = mutate { list ->
        list.map { p ->
            if (p.pcId != pcId) p else p.copy(
                hosts = (hosts.map { HostEntry(it, if (it.startsWith("100.")) "vpn" else "lan") } + p.hosts).distinctBy { it.addr }.take(6),
                port = port, pcName = pcName ?: p.pcName,
            )
        }
    }

    /**
     * Bağlıyken PC'nin bildirdiği adresleri ekler (sırayı bozmadan). Böylece evde Wi-Fi ile bağlanan telefon,
     * PC'nin Tailscale/VPN adresini de öğrenir ve dışarıdayken onu dener. VPN adresleri listeden düşmez.
     */
    suspend fun learnEndpoints(pcId: String, endpoints: List<com.seroteknoloji.commandcenter.protocol.EndpointInfo>) = mutate { list ->
        list.map { p ->
            if (p.pcId != pcId) p else {
                val known = p.hosts.map { it.addr }.toSet()
                val added = endpoints.filter { it.addr !in known }.map { HostEntry(it.addr, it.kind) }
                val all = p.hosts + added
                val vpn = all.filter { it.kind == "vpn" }.take(2)
                p.copy(hosts = (all.filterNot { it in vpn }.take(MaxHosts - vpn.size) + vpn))
            }
        }
    }

    /** PC'nin bildirdiği MAC'i, kullanıcı elle bir şey girmemişse kaydeder. */
    suspend fun learnWakeMac(pcId: String, mac: String) = mutate { list -> list.map { if (it.pcId == pcId && it.wakeMac == null) it.copy(wakeMac = mac) else it } }

    suspend fun setWake(pcId: String, mac: String?, routerUrl: String?, routerLogin: String?) = mutate { list ->
        list.map { if (it.pcId == pcId) it.copy(wakeMac = mac?.ifBlank { null }, routerUrl = routerUrl?.ifBlank { null }, routerLogin = routerLogin?.ifBlank { null }) else it }
    }

    suspend fun setManualHost(pcId: String, host: String?) = mutate { list -> list.map { if (it.pcId == pcId) it.copy(manualHost = host?.ifBlank { null }) else it } }

    private suspend fun mutate(f: (List<PcProfile>) -> List<PcProfile>) {
        context.store.edit { p ->
            val cur = p[profilesKey]?.let { runCatching { ProtocolJson.decodeFromString(serializer, SecretBox.open(it)) }.getOrNull() } ?: emptyList()
            p[profilesKey] = SecretBox.seal(ProtocolJson.encodeToString(serializer, f(cur)))
        }
    }
}

/** Keystore'daki AES-256-GCM anahtarıyla yerel şifreleme. */
object SecretBox {
    private const val ALIAS = "ccbridge-store"

    private fun key(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        val gen = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        gen.init(KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).setKeySize(256).build())
        return gen.generateKey()
    }

    fun seal(plain: String): String {
        val c = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.ENCRYPT_MODE, key()) }
        return Base64Url.encode(c.iv) + "." + Base64Url.encode(c.doFinal(plain.toByteArray()))
    }

    fun open(sealed: String): String {
        val (iv, ct) = sealed.split('.').let { Base64Url.decode(it[0]) to Base64Url.decode(it[1]) }
        val c = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, iv)) }
        return String(c.doFinal(ct))
    }
}
