package com.seroteknoloji.commandcenter.net

import com.seroteknoloji.commandcenter.protocol.ProtocolJson
import com.seroteknoloji.commandcenter.protocol.TransferCompleted
import com.seroteknoloji.commandcenter.protocol.TransferCreate
import com.seroteknoloji.commandcenter.protocol.TransferCreated
import com.seroteknoloji.commandcenter.security.Base64Url
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonPrimitive
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.Request
import okhttp3.RequestBody
import okhttp3.RequestBody.Companion.toRequestBody
import okio.BufferedSink
import java.io.InputStream
import java.security.MessageDigest
import kotlin.coroutines.coroutineContext

/** Yüklenecek içerik: Android'de ContentResolver URI'si, testte bayt dizisi. */
interface UploadSource {
    val size: Long
    fun open(): InputStream
}

class ByteArraySource(private val data: ByteArray) : UploadSource {
    override val size: Long get() = data.size.toLong()
    override fun open(): InputStream = data.inputStream()
}

class UploadException(val status: Int, val code: String?, message: String, val retryable: Boolean) : Exception(message)

/**
 * Parçalı, devam ettirilebilir yükleme (04-protokol.md §6). Aynı [clientRef] ile tekrar çağrıldığında
 * sunucudaki ofsetten devam eder; kesinti sonrası yeniden deneme güvenlidir.
 */
class Uploader(private val endpoint: Endpoint, private val sessionToken: () -> String) {
    private val http = HttpClients.pinned(endpoint.certFp, 5000)
    private val json = "application/json".toMediaType()
    private val octet = "application/octet-stream".toMediaType()

    suspend fun upload(
        source: UploadSource,
        meta: TransferCreate,
        onProgress: (sent: Long, total: Long) -> Unit,
    ): TransferCompleted = withContext(Dispatchers.IO) {
        val withHash = if (meta.sha256 == null) meta.copy(sha256 = sha256(source)) else meta
        val created = create(withHash)
        var offset = created.offset
        onProgress(offset, source.size)

        source.open().use { input ->
            skipFully(input, offset)
            val buffer = ByteArray(created.chunkSize)
            while (offset < source.size) {
                coroutineContext.ensureActive()
                val want = minOf(created.chunkSize.toLong(), source.size - offset).toInt()
                val n = readFully(input, buffer, want)
                if (n <= 0) throw UploadException(0, null, "dosya okunamadı", retryable = false)
                offset = putChunk(created.transferId, offset, buffer, n)
                onProgress(offset, source.size)
            }
        }
        complete(created.transferId)
    }

    private fun create(meta: TransferCreate): TransferCreated {
        val req = Request.Builder().url("${endpoint.baseUrl}/v1/transfers").auth()
            .post(ProtocolJson.encodeToString(TransferCreate.serializer(), meta).toRequestBody(json)).build()
        http.newCall(req).execute().use { r ->
            val body = r.body.string()
            if (r.code !in 200..201) throw error(r.code, body)
            return ProtocolJson.decodeFromString(TransferCreated.serializer(), body)
        }
    }

    private fun putChunk(id: String, offset: Long, data: ByteArray, len: Int): Long {
        val req = Request.Builder().url("${endpoint.baseUrl}/v1/transfers/$id").auth()
            .header("Upload-Offset", offset.toString())
            .put(object : RequestBody() {
                override fun contentType() = octet
                override fun contentLength() = len.toLong()
                override fun writeTo(sink: BufferedSink) { sink.write(data, 0, len) }
            }).build()
        http.newCall(req).execute().use { r ->
            val serverOffset = r.header("Upload-Offset")?.toLongOrNull()
            return when {
                r.code == 204 && serverOffset != null -> serverOffset
                r.code == 409 && serverOffset != null -> throw UploadException(409, "conflict", "ofset uyuşmadı ($serverOffset)", retryable = true)
                else -> throw error(r.code, r.body.string())
            }
        }
    }

    private fun complete(id: String): TransferCompleted {
        val req = Request.Builder().url("${endpoint.baseUrl}/v1/transfers/$id/complete").auth()
            .post(ByteArray(0).toRequestBody(null)).build()
        http.newCall(req).execute().use { r ->
            val body = r.body.string()
            if (r.code != 200) throw error(r.code, body)
            return ProtocolJson.decodeFromString(TransferCompleted.serializer(), body)
        }
    }

    private fun Request.Builder.auth() = header("Authorization", "Bearer ${sessionToken()}")

    private fun error(status: Int, body: String): UploadException {
        val obj = runCatching { ProtocolJson.parseToJsonElement(body) as JsonObject }.getOrNull()
        val code = obj?.get("code")?.jsonPrimitive?.content
        val msg = obj?.get("message")?.jsonPrimitive?.content ?: "HTTP $status"
        // 401: oturum yenilenir; 409/5xx/ağ: tekrar denenir; 4xx diğerleri kalıcı hata.
        return UploadException(status, code, msg, retryable = status == 401 || status == 409 || status >= 500)
    }

    companion object {
        fun sha256(source: UploadSource): String {
            val md = MessageDigest.getInstance("SHA-256")
            source.open().use { s ->
                val buf = ByteArray(256 * 1024)
                while (true) { val n = s.read(buf); if (n < 0) break; md.update(buf, 0, n) }
            }
            return Base64Url.encode(md.digest())
        }

        private fun skipFully(input: InputStream, n: Long) {
            var left = n
            while (left > 0) {
                val s = input.skip(left)
                if (s <= 0) { if (input.read() < 0) return; left-- } else left -= s
            }
        }

        private fun readFully(input: InputStream, buf: ByteArray, len: Int): Int {
            var read = 0
            while (read < len) { val n = input.read(buf, read, len - read); if (n < 0) break; read += n }
            return read
        }
    }
}
