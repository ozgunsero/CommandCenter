package com.seroteknoloji.commandcenter.transfer

import android.content.ContentResolver
import android.content.Context
import android.content.pm.ServiceInfo
import android.net.Uri
import android.os.Build
import android.provider.MediaStore
import android.provider.OpenableColumns
import androidx.core.app.NotificationCompat
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import androidx.work.BackoffPolicy
import androidx.work.CoroutineWorker
import androidx.work.ExistingWorkPolicy
import androidx.work.ForegroundInfo
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.OutOfQuotaPolicy
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.R
import com.seroteknoloji.commandcenter.net.UploadException
import com.seroteknoloji.commandcenter.net.UploadSource
import com.seroteknoloji.commandcenter.net.Uploader
import com.seroteknoloji.commandcenter.notify.Notifier
import com.seroteknoloji.commandcenter.protocol.ProtocolJson
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.protocol.TransferCreate
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.serialization.Serializable
import kotlinx.serialization.builtins.ListSerializer
import java.io.InputStream
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.UUID
import java.util.concurrent.TimeUnit

@Serializable
enum class TransferStatus { QUEUED, SENDING, DONE, FAILED, CANCELLED }

@Serializable
data class TransferItem(
    val id: String,
    val pcId: String,
    val uri: String,
    val name: String,
    val size: Long,
    val mime: String?,
    val category: String,
    val capturedAt: String?,
    val source: String,
    val status: TransferStatus = TransferStatus.QUEUED,
    val sent: Long = 0,
    val error: String? = null,
    val savedName: String? = null,
    val savedFolder: String? = null,
    val createdAt: Long = System.currentTimeMillis(),
) {
    val progress: Float get() = if (size <= 0) 1f else (sent.toFloat() / size).coerceIn(0f, 1f)
}

private val Context.transferStore by preferencesDataStore("transfers")

/** Aktarım kuyruğu (kalıcı). Uygulama kapansa da WorkManager kaldığı yerden sürdürür. */
class TransferRepository(private val context: Context) {
    private val key = stringPreferencesKey("queue.v1")
    private val ser = ListSerializer(TransferItem.serializer())

    val items: Flow<List<TransferItem>> = context.transferStore.data.map { p ->
        p[key]?.let { runCatching { ProtocolJson.decodeFromString(ser, it) }.getOrNull() } ?: emptyList()
    }

    suspend fun all() = items.first()

    suspend fun enqueue(uris: List<Uri>, pcId: String, source: String): Int {
        val resolver = context.contentResolver
        val added = uris.mapNotNull { uri ->
            runCatching {
                // Paylaşım izni kalıcı değilse işçi sonradan okuyamaz; okunabilirken kalıcı izin alınır.
                runCatching { resolver.takePersistableUriPermission(uri, android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION) }
                val meta = describe(resolver, uri)
                TransferItem(UUID.randomUUID().toString(), pcId, uri.toString(), meta.name, meta.size, meta.mime, category(meta.mime, meta.name), meta.captured, source)
            }.getOrNull()
        }
        if (added.isEmpty()) return 0
        mutate { it + added }
        TransferWorker.kick(context)
        return added.size
    }

    suspend fun update(id: String, f: (TransferItem) -> TransferItem) = mutate { list -> list.map { if (it.id == id) f(it) else it } }

    suspend fun retry(id: String) { update(id) { it.copy(status = TransferStatus.QUEUED, error = null) }; TransferWorker.kick(context) }
    suspend fun cancel(id: String) = update(id) { if (it.status == TransferStatus.DONE) it else it.copy(status = TransferStatus.CANCELLED) }
    suspend fun clearFinished() = mutate { list -> list.filter { it.status == TransferStatus.QUEUED || it.status == TransferStatus.SENDING || it.status == TransferStatus.FAILED } }

    private suspend fun mutate(f: (List<TransferItem>) -> List<TransferItem>) {
        context.transferStore.edit { p ->
            val cur = p[key]?.let { runCatching { ProtocolJson.decodeFromString(ser, it) }.getOrNull() } ?: emptyList()
            p[key] = ProtocolJson.encodeToString(ser, f(cur).takeLast(200))
        }
    }

    data class Meta(val name: String, val size: Long, val mime: String?, val captured: String?)

    private fun describe(r: ContentResolver, uri: Uri): Meta {
        var name = uri.lastPathSegment ?: "dosya"
        var size = -1L
        var taken: Long? = null
        r.query(uri, null, null, null, null)?.use { c ->
            if (c.moveToFirst()) {
                c.getColumnIndex(OpenableColumns.DISPLAY_NAME).takeIf { it >= 0 }?.let { c.getString(it)?.let { n -> name = n } }
                c.getColumnIndex(OpenableColumns.SIZE).takeIf { it >= 0 }?.let { if (!c.isNull(it)) size = c.getLong(it) }
                c.getColumnIndex(MediaStore.MediaColumns.DATE_TAKEN).takeIf { it >= 0 }?.let { if (!c.isNull(it)) taken = c.getLong(it) }
            }
        }
        if (size < 0) size = r.openAssetFileDescriptor(uri, "r")?.use { it.length } ?: 0
        val captured = taken?.takeIf { it > 0 }?.let { DateTimeFormatter.ISO_OFFSET_DATE_TIME.format(Instant.ofEpochMilli(it).atZone(ZoneId.systemDefault())) }
        return Meta(name, size, r.getType(uri), captured)
    }

    companion object {
        fun category(mime: String?, name: String): String {
            val m = mime.orEmpty()
            val ext = name.substringAfterLast('.', "").lowercase()
            return when {
                m.startsWith("image/") -> "image"
                m.startsWith("video/") -> "video"
                m.startsWith("audio/") -> "audio"
                ext in setOf("zip", "rar", "7z", "tar", "gz") -> "archive"
                m.startsWith("text/") || m.contains("pdf") || m.contains("document") || m.contains("sheet") || m.contains("presentation") ||
                    ext in setOf("pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "md", "csv") -> "document"
                else -> "other"
            }
        }
    }
}

/** Kuyruktaki dosyaları sırayla etkin PC'ye yükler; ön plan bildirimiyle ilerleme gösterir. */
class TransferWorker(ctx: Context, params: WorkerParameters) : CoroutineWorker(ctx, params) {
    private val graph get() = AppGraph.get(applicationContext)

    override suspend fun doWork(): Result {
        val repo = graph.transfers
        return graph.connections.hold {
            while (true) {
                val next = repo.all().firstOrNull { it.status == TransferStatus.QUEUED || it.status == TransferStatus.SENDING } ?: return@hold Result.success()
                val conn = graph.connections.awaitConnected(20_000)
                if (conn == null || conn.profile.pcId != next.pcId) {
                    // PC'ye şu an ulaşılamıyor: daha sonra yeniden denenecek.
                    repo.update(next.id) { it.copy(status = TransferStatus.QUEUED, error = "PC'ye bağlanılamadı, yeniden denenecek") }
                    return@hold if (runAttemptCount < 20) Result.retry() else Result.failure()
                }
                if (Scopes.FILES_WRITE !in conn.scopes) {
                    repo.update(next.id) { it.copy(status = TransferStatus.FAILED, error = "Bu cihazın PC'ye dosya gönderme izni yok") }
                    continue
                }
                setForeground(foreground(next, 0f))
                repo.update(next.id) { it.copy(status = TransferStatus.SENDING, error = null) }
                val uploader = Uploader(conn.conn.endpoint) { conn.conn.session?.sessionToken.orEmpty() }
                try {
                    var lastNotify = 0L
                    val done = uploader.upload(UriSource(applicationContext.contentResolver, Uri.parse(next.uri), next.size),
                        TransferCreate(next.id, next.name, next.size, next.mime, null, next.category, next.capturedAt, next.source)) { sent, total ->
                        val now = System.currentTimeMillis()
                        if (now - lastNotify > 400 || sent == total) {
                            lastNotify = now
                            kotlinx.coroutines.runBlocking { repo.update(next.id) { it.copy(sent = sent) } }
                            setForegroundAsync(foreground(next, if (total > 0) sent.toFloat() / total else 1f))
                        }
                    }
                    repo.update(next.id) { it.copy(status = TransferStatus.DONE, sent = it.size, savedName = done.savedName, savedFolder = done.finalPathDisplay.substringBeforeLast('\\', "")) }
                } catch (e: UploadException) {
                    if (e.retryable) {
                        repo.update(next.id) { it.copy(status = TransferStatus.QUEUED, error = e.message) }
                        return@hold Result.retry()
                    }
                    repo.update(next.id) { it.copy(status = TransferStatus.FAILED, error = e.message) }
                } catch (e: java.io.IOException) {
                    repo.update(next.id) { it.copy(status = TransferStatus.QUEUED, error = "Bağlantı koptu, kaldığı yerden devam edecek") }
                    return@hold Result.retry()
                } catch (e: SecurityException) {
                    repo.update(next.id) { it.copy(status = TransferStatus.FAILED, error = "Dosyaya erişim izni kalmadı; yeniden seçin") }
                }
            }
            @Suppress("UNREACHABLE_CODE") Result.success()
        }
    }

    override suspend fun getForegroundInfo(): ForegroundInfo = foreground(null, 0f)

    private fun foreground(item: TransferItem?, progress: Float): ForegroundInfo {
        val n = NotificationCompat.Builder(applicationContext, Notifier.CHANNEL_TRANSFER)
            .setSmallIcon(R.drawable.ic_stat_transfer)
            .setContentTitle(item?.let { "PC'ye gönderiliyor: ${it.name}" } ?: "Dosyalar PC'ye gönderiliyor")
            .setProgress(100, (progress * 100).toInt(), item == null)
            .setOngoing(true).setOnlyAlertOnce(true).setSilent(true)
            .build()
        return if (Build.VERSION.SDK_INT >= 29) ForegroundInfo(Notifier.ID_TRANSFER, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)
               else ForegroundInfo(Notifier.ID_TRANSFER, n)
    }

    companion object {
        fun kick(context: Context) {
            val req = OneTimeWorkRequestBuilder<TransferWorker>()
                .setExpedited(OutOfQuotaPolicy.RUN_AS_NON_EXPEDITED_WORK_REQUEST)
                .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 15, TimeUnit.SECONDS)
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork("transfers", ExistingWorkPolicy.KEEP, req)
        }
    }
}

private class UriSource(private val r: ContentResolver, private val uri: Uri, override val size: Long) : UploadSource {
    override fun open(): InputStream = r.openInputStream(uri) ?: throw java.io.FileNotFoundException(uri.toString())
}
