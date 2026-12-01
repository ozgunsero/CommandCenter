package com.seroteknoloji.commandcenter.update

import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.net.Uri
import android.os.Build
import android.provider.Settings
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.net.HttpClients
import com.seroteknoloji.commandcenter.protocol.AndroidUpdateInfo
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.withContext
import okhttp3.Request
import java.io.File
import java.security.MessageDigest

sealed interface UpdateUiState {
    data object None : UpdateUiState
    data class Available(val info: AndroidUpdateInfo) : UpdateUiState
    data class Downloading(val info: AndroidUpdateInfo, val progress: Float) : UpdateUiState
    data class Installing(val info: AndroidUpdateInfo) : UpdateUiState
    data class Failed(val info: AndroidUpdateInfo?, val message: String) : UpdateUiState
}

/** Sürüm karşılaştırma (0.5.0 > 0.4.1; ön sürüm, kararlı sürümden küçük). */
object VersionCompare {
    fun parse(v: String): List<Int> = v.trim().trimStart('v', 'V').substringBefore('-').split('.').map { it.toIntOrNull() ?: 0 }.let { it + List(3 - it.size.coerceAtMost(3)) { 0 } }
    fun isNewer(candidate: String, current: String): Boolean {
        val a = parse(candidate); val b = parse(current)
        for (i in 0 until 3) if (a[i] != b[i]) return a[i] > b[i]
        return !candidate.contains('-') && current.contains('-')
    }
}

/**
 * Telefon güncellemesi PC üzerinden gelir (private GitHub deposu; token yalnızca PC'de).
 * APK, eşleşmiş PC'den mevcut TLS + SPKI sabitlemeli bağlantıyla indirilir, SHA-256 ile doğrulanır ve
 * Android PackageInstaller ile kullanıcı onayıyla kurulur. Android imza uyuşmazsa kurulumu zaten reddeder.
 */
class AppUpdater(private val context: Context) {
    private val _state = MutableStateFlow<UpdateUiState>(UpdateUiState.None)
    val state: StateFlow<UpdateUiState> = _state

    val currentVersion: String = runCatching { context.packageManager.getPackageInfo(context.packageName, 0).versionName }.getOrNull() ?: "0.0.0"

    fun offer(info: AndroidUpdateInfo?) {
        val s = _state.value
        if (s is UpdateUiState.Downloading || s is UpdateUiState.Installing) return
        _state.value = if (info != null && VersionCompare.isNewer(info.version, currentVersion)) UpdateUiState.Available(info) else UpdateUiState.None
    }

    fun canInstall(): Boolean = context.packageManager.canRequestPackageInstalls()

    /** "Bilinmeyen uygulamaları yükle" izni ekranı (Android 8+, uygulama başına). */
    fun installPermissionIntent(): Intent =
        Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${context.packageName}")).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)

    suspend fun downloadAndInstall(conn: ConnState.Connected, info: AndroidUpdateInfo) {
        try {
            _state.value = UpdateUiState.Downloading(info, 0f)
            val file = withContext(Dispatchers.IO) { download(conn, info) }
            _state.value = UpdateUiState.Installing(info)
            withContext(Dispatchers.IO) { install(file) }
        } catch (e: Exception) {
            _state.value = UpdateUiState.Failed(info, e.message ?: "Güncelleme başarısız")
        }
    }

    private fun download(conn: ConnState.Connected, info: AndroidUpdateInfo): File {
        val dir = File(context.cacheDir, "updates").apply { mkdirs() }
        dir.listFiles()?.forEach { it.delete() }
        val out = File(dir, "CommandCenter-${info.version}.apk")
        val req = Request.Builder().url(conn.conn.endpoint.baseUrl + info.url)
            .header("Authorization", "Bearer ${conn.conn.session?.sessionToken}").build()
        val md = MessageDigest.getInstance("SHA-256")
        HttpClients.pinned(conn.conn.endpoint.certFp, 5000).newCall(req).execute().use { r ->
            if (!r.isSuccessful) error("PC güncellemeyi veremedi (HTTP ${r.code})")
            val total = r.body.contentLength().takeIf { it > 0 } ?: info.size
            r.body.byteStream().use { input ->
                out.outputStream().use { output ->
                    val buf = ByteArray(64 * 1024)
                    var done = 0L
                    while (true) {
                        val n = input.read(buf); if (n < 0) break
                        output.write(buf, 0, n); md.update(buf, 0, n); done += n
                        _state.value = UpdateUiState.Downloading(info, (done.toFloat() / total).coerceIn(0f, 1f))
                    }
                }
            }
        }
        val sha = md.digest().joinToString("") { "%02x".format(it) }
        if (sha != info.sha256.lowercase()) { out.delete(); error("İndirilen dosya doğrulanamadı (SHA-256 uyuşmuyor)") }
        return out
    }

    private fun install(apk: File) {
        val installer = context.packageManager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
            setAppPackageName(context.packageName)
            if (Build.VERSION.SDK_INT >= 31) setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED)
        }
        val id = installer.createSession(params)
        installer.openSession(id).use { session ->
            session.openWrite("base.apk", 0, apk.length()).use { out -> apk.inputStream().use { it.copyTo(out) }; session.fsync(out) }
            val intent = Intent(context, InstallResultReceiver::class.java)
            val pi = PendingIntent.getBroadcast(context, id, intent, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_MUTABLE)
            session.commit(pi.intentSender)
        }
    }

    internal fun onResult(status: Int, message: String?) {
        val info = (state.value as? UpdateUiState.Installing)?.info
        _state.value = when (status) {
            PackageInstaller.STATUS_SUCCESS -> UpdateUiState.None
            PackageInstaller.STATUS_FAILURE_ABORTED -> info?.let { UpdateUiState.Available(it) } ?: UpdateUiState.None
            PackageInstaller.STATUS_FAILURE_CONFLICT, PackageInstaller.STATUS_FAILURE_INCOMPATIBLE ->
                UpdateUiState.Failed(info, "Kurulum reddedildi: yeni APK farklı bir anahtarla imzalanmış olabilir. ${message.orEmpty()}")
            else -> UpdateUiState.Failed(info, "Kurulum başarısız: ${message.orEmpty()}")
        }
    }

    companion object {
        @Volatile var instance: AppUpdater? = null
    }
}

/** PackageInstaller sonucu: kullanıcı onayı gerekiyorsa sistem onay ekranını açar. */
class InstallResultReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)
        if (status == PackageInstaller.STATUS_PENDING_USER_ACTION) {
            @Suppress("DEPRECATION")
            val confirm = if (Build.VERSION.SDK_INT >= 33) intent.getParcelableExtra(Intent.EXTRA_INTENT, Intent::class.java) else intent.getParcelableExtra(Intent.EXTRA_INTENT)
            confirm?.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)?.let { context.startActivity(it) }
            return
        }
        AppUpdater.instance?.onResult(status, intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE))
    }
}
