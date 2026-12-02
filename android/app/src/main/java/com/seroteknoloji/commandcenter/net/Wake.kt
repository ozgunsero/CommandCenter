package com.seroteknoloji.commandcenter.net

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonObject
import okhttp3.Cookie
import okhttp3.CookieJar
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.security.MessageDigest
import java.util.concurrent.TimeUnit

/** Wake-on-LAN: PC kapalıyken açmak. */
object Wake {
    private val MacRegex = Regex("^([0-9a-f]{2}[:-]){5}[0-9a-f]{2}$", RegexOption.IGNORE_CASE)

    /** "F0-2F-74-1C-2C-2B" ya da "f02f741c2c2b" → "f0:2f:74:1c:2c:2b"; geçersizse null. */
    fun normalizeMac(input: String): String? {
        val t = input.trim()
        val hex = t.filter { it.isLetterOrDigit() }.lowercase()
        if (hex.length != 12 || hex.any { it !in "0123456789abcdef" }) return null
        if (t.length != 12 && !MacRegex.matches(t)) return null
        return hex.chunked(2).joinToString(":")
    }

    /** 6×0xFF + MAC'in 16 tekrarı (102 bayt). */
    fun magicPacket(mac: String): ByteArray {
        val m = (normalizeMac(mac) ?: throw IllegalArgumentException("geçersiz MAC adresi")).split(':').map { it.toInt(16).toByte() }
        return ByteArray(102).also { b ->
            for (i in 0 until 6) b[i] = 0xFF.toByte()
            for (r in 0 until 16) for (i in 0 until 6) b[6 + r * 6 + i] = m[i]
        }
    }

    /**
     * Aynı yerel ağdaysa (evdeki Wi-Fi) doğrudan uyandırma paketi gönderir. Dışarıdayken hiçbir yere ulaşmaz
     * ama zararsızdır; bu yüzden her zaman denenir. [subnetBroadcasts]: ör. 192.168.1.255.
     */
    suspend fun sendMagicPacket(mac: String, subnetBroadcasts: List<String> = emptyList()) = withContext(Dispatchers.IO) {
        val payload = magicPacket(mac)
        val targets = (listOf("255.255.255.255") + subnetBroadcasts).distinct()
        DatagramSocket().use { s ->
            s.broadcast = true
            repeat(3) {
                for (t in targets) for (port in intArrayOf(9, 7)) {
                    runCatching { s.send(DatagramPacket(payload, payload.size, InetAddress.getByName(t), port)) }
                }
            }
        }
    }

    /** "192.168.1.47" → "192.168.1.255" (ev ağları için /24 varsayımı). */
    fun broadcastFor(ipv4: String): String? {
        val p = ipv4.split('.').mapNotNull { it.toIntOrNull() }
        if (p.size != 4 || p[0] == 100 || p[0] == 127) return null
        return "${p[0]}.${p[1]}.${p[2]}.255"
    }
}

class RouterException(message: String) : Exception(message)

/**
 * Keenetic modem: web arayüzünün kullandığı RCI API'si üzerinden Wake-on-LAN.
 * Giriş: GET /auth → 401 + X-NDM-Realm / X-NDM-Challenge;
 *        parola özeti = sha256(challenge + md5("kullanıcı:realm:şifre")); POST /auth {login, password}.
 * Uyandırma: POST /rci/ {"ip":{"hotspot":{"wake":{"mac":"..."}}}} (CLI'daki "ip hotspot wake <mac>").
 */
class KeeneticClient(baseUrl: String, private val login: String, private val password: String) {
    private val base: HttpUrl = normalizeUrl(baseUrl) ?: throw RouterException("Modem adresi geçersiz")
    private val cookies = mutableMapOf<String, Cookie>()
    private val client = OkHttpClient.Builder()
        .connectTimeout(8, TimeUnit.SECONDS)
        .readTimeout(15, TimeUnit.SECONDS)
        .followRedirects(false)
        .cookieJar(object : CookieJar {
            override fun saveFromResponse(url: HttpUrl, cookies: List<Cookie>) { cookies.forEach { this@KeeneticClient.cookies[it.name] = it } }
            override fun loadForRequest(url: HttpUrl): List<Cookie> = cookies.values.toList()
        })
        .build()
    private val json = "application/json".toMediaType()

    suspend fun wake(mac: String) = withContext(Dispatchers.IO) {
        val m = Wake.normalizeMac(mac) ?: throw RouterException("MAC adresi geçersiz")
        authenticate()
        val body = buildJsonObject { putJsonObject("ip") { putJsonObject("hotspot") { putJsonObject("wake") { put("mac", m) } } } }
        val req = Request.Builder().url(base.newBuilder().addPathSegment("rci").addPathSegment("").build())
            .post(body.toString().toRequestBody(json)).build()
        client.newCall(req).execute().use { r ->
            if (r.code == 401 || r.code == 403) throw RouterException("Modem bu kullanıcıya uyandırma izni vermiyor")
            if (!r.isSuccessful) throw RouterException("Modem uyandırma komutunu kabul etmedi (HTTP ${r.code})")
            rciError(r.body.string())?.let { throw RouterException("Modem: $it") }
        }
    }

    private fun authenticate() {
        val authUrl = base.newBuilder().addPathSegment("auth").build()
        val challenge = client.newCall(Request.Builder().url(authUrl).get().build()).execute().use { r ->
            when (r.code) {
                200 -> return                                      // oturum zaten açık
                401 -> {
                    val realm = r.header("X-NDM-Realm") ?: throw RouterException("Bu adres bir Keenetic modem gibi görünmüyor")
                    val ch = r.header("X-NDM-Challenge") ?: throw RouterException("Bu adres bir Keenetic modem gibi görünmüyor")
                    realm to ch
                }
                in 300..399 -> throw RouterException("Modem yönlendirme yaptı; adresin https:// ile başladığından emin olun")
                else -> throw RouterException("Modeme ulaşıldı ama giriş sayfası yanıt vermedi (HTTP ${r.code})")
            }
        }
        val (realm, ch) = challenge
        val hash = hex(sha256((ch + hex(md5("$login:$realm:$password"))).toByteArray()))
        val body = buildJsonObject { put("login", login); put("password", hash) }
        client.newCall(Request.Builder().url(authUrl).post(body.toString().toRequestBody(json)).build()).execute().use { r ->
            if (r.code == 401) throw RouterException("Modem kullanıcı adı ya da şifresi yanlış")
            if (!r.isSuccessful) throw RouterException("Modeme giriş yapılamadı (HTTP ${r.code})")
        }
    }

    companion object {
        /** "ozgunsero.keenetic.link" → https://ozgunsero.keenetic.link/ */
        fun normalizeUrl(input: String): HttpUrl? {
            val t = input.trim().trimEnd('/')
            if (t.isEmpty()) return null
            val withScheme = if (t.startsWith("http://") || t.startsWith("https://")) t else "https://$t"
            return withScheme.toHttpUrlOrNull()?.newBuilder()?.encodedPath("/")?.build()
        }

        /** RCI yanıtındaki ilk "error" durum mesajı (yoksa null). */
        internal fun rciError(body: String): String? {
            val root = runCatching { Json.parseToJsonElement(body) }.getOrNull() ?: return null
            fun walk(e: JsonElement): String? = when (e) {
                is JsonObject -> {
                    val status = e["status"]
                    val own = (status as? JsonArray)?.firstNotNullOfOrNull { s ->
                        val o = s as? JsonObject ?: return@firstNotNullOfOrNull null
                        if (o["status"]?.jsonPrimitive?.content == "error") o["message"]?.jsonPrimitive?.content ?: "hata" else null
                    }
                    own ?: e.values.firstNotNullOfOrNull { walk(it) }
                }
                is JsonArray -> e.firstNotNullOfOrNull { walk(it) }
                else -> null
            }
            return walk(root)
        }

        private fun md5(s: String) = MessageDigest.getInstance("MD5").digest(s.toByteArray())
        private fun sha256(b: ByteArray) = MessageDigest.getInstance("SHA-256").digest(b)
        private fun hex(b: ByteArray) = b.joinToString("") { "%02x".format(it) }
    }
}
