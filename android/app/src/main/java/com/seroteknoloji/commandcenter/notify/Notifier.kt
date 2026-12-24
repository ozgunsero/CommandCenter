package com.seroteknoloji.commandcenter.notify

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.app.ServiceCompat
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.MainActivity
import com.seroteknoloji.commandcenter.R
import com.seroteknoloji.commandcenter.protocol.AlertRaised
import com.seroteknoloji.commandcenter.ui.Fmt
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch

object Notifier {
    const val CHANNEL_WARN = "alerts.warn"
    const val CHANNEL_CRITICAL = "alerts.critical"
    const val CHANNEL_TRANSFER = "transfers"
    const val CHANNEL_MONITOR = "monitor"
    const val CHANNEL_LOCK = "pc.lock"
    const val ID_TRANSFER = 10
    const val ID_MONITOR = 11
    const val CHANNEL_SCREEN_REQUEST = "screen.request"
    const val CHANNEL_SCREEN = "screen.share"
    const val ID_SCREEN = 13
    private const val ID_SCREEN_REQUEST = 14

    fun createChannels(context: Context) {
        val nm = context.getSystemService(NotificationManager::class.java)
        nm.createNotificationChannels(listOf(
            NotificationChannel(CHANNEL_WARN, "Eşik uyarıları", NotificationManager.IMPORTANCE_DEFAULT).apply { description = "PC'de sıcaklık/yük sınırı aşıldığında" },
            NotificationChannel(CHANNEL_CRITICAL, "Kritik uyarılar", NotificationManager.IMPORTANCE_HIGH).apply { description = "Kritik eşikler" },
            NotificationChannel(CHANNEL_TRANSFER, "Dosya gönderimi", NotificationManager.IMPORTANCE_LOW),
            NotificationChannel(CHANNEL_MONITOR, "Arka plan bağlantısı", NotificationManager.IMPORTANCE_MIN),
            NotificationChannel(CHANNEL_LOCK, "PC kilidi", NotificationManager.IMPORTANCE_HIGH).apply { description = "PC kilitlendiğinde telefondan kilidi açmak için" },
            NotificationChannel(CHANNEL_SCREEN_REQUEST, "Ekran gösterme isteği", NotificationManager.IMPORTANCE_HIGH).apply { description = "PC telefonun ekranını görmek istediğinde" },
            NotificationChannel(CHANNEL_SCREEN, "Ekran paylaşımı", NotificationManager.IMPORTANCE_DEFAULT).apply {
                description = "Telefonun ekranı PC'de görünürken"
                setSound(null, null)   // ses çıkarmaz ama "Sessiz" bölümünde de kaybolmaz: "Durdur" kolay bulunmalı
            },
        ))
    }

    private fun openApp(context: Context) = PendingIntent.getActivity(context, 0,
        Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE)

    fun alert(context: Context, pcName: String, a: AlertRaised) {
        if (!NotificationManagerCompat.from(context).areNotificationsEnabled()) return
        val critical = a.severity == "critical"
        val n = NotificationCompat.Builder(context, if (critical) CHANNEL_CRITICAL else CHANNEL_WARN)
            .setSmallIcon(R.drawable.ic_stat_alert)
            .setContentTitle("${Fmt.metricName(a.metric)}: ${Fmt.metric(a.metric, a.value)}")
            .setContentText("$pcName · sınır ${Fmt.metric(a.metric, a.threshold)}")
            .setColor(0xFFD9650B.toInt())
            .setCategory(NotificationCompat.CATEGORY_STATUS)
            .setAutoCancel(true)
            .setContentIntent(openApp(context))
            .build()
        runCatching { NotificationManagerCompat.from(context).notify(a.ruleId.hashCode(), n) }
    }

    private fun lockId(pcId: String) = "lock-$pcId".hashCode()

    /** "PC kilitlendi · Kilidi aç": dokununca uygulama açılır ve parmak iziyle kilit açma başlar. */
    fun locked(context: Context, pcName: String, pcId: String) {
        if (!NotificationManagerCompat.from(context).areNotificationsEnabled()) return
        val open = PendingIntent.getActivity(context, lockId(pcId),
            Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP).putExtra(MainActivity.EXTRA_UNLOCK, pcId),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        val n = NotificationCompat.Builder(context, CHANNEL_LOCK)
            .setSmallIcon(R.drawable.ic_stat_alert)
            .setContentTitle("$pcName kilitlendi")
            .setContentText("Kilidi telefondan açmak için dokunun")
            .setColor(0xFF1A66D2.toInt())
            .setCategory(NotificationCompat.CATEGORY_STATUS)
            .setVisibility(NotificationCompat.VISIBILITY_PUBLIC)
            .setOnlyAlertOnce(true)
            .setAutoCancel(true)
            .setContentIntent(open)
            .addAction(0, "Kilidi aç", open)
            .build()
        runCatching { NotificationManagerCompat.from(context).notify(lockId(pcId), n) }
    }

    /** Uygulama arka plandayken PC ekranı isteyince. @return bildirim gösterilemiyorsa false. */
    fun screenRequest(context: Context, pcName: String): Boolean {
        val nm = NotificationManagerCompat.from(context)
        if (!nm.areNotificationsEnabled() || nm.getNotificationChannel(CHANNEL_SCREEN_REQUEST)?.importance == NotificationManager.IMPORTANCE_NONE) return false
        val open = PendingIntent.getActivity(context, ID_SCREEN_REQUEST, com.seroteknoloji.commandcenter.share.ScreenShareActivity.intent(context), PendingIntent.FLAG_IMMUTABLE)
        val n = NotificationCompat.Builder(context, CHANNEL_SCREEN_REQUEST)
            .setSmallIcon(R.drawable.ic_stat_alert)
            .setContentTitle("$pcName ekranınızı görmek istiyor")
            .setContentText("Göstermek için dokunun")
            .setColor(0xFF1A66D2.toInt())
            .setCategory(NotificationCompat.CATEGORY_STATUS)
            .setAutoCancel(true)
            .setContentIntent(open)
            .addAction(0, "Göster", open)
            .build()
        return runCatching { nm.notify(ID_SCREEN_REQUEST, n) }.isSuccess
    }

    fun clearScreenRequest(context: Context) = NotificationManagerCompat.from(context).cancel(ID_SCREEN_REQUEST)

    fun screenSharing(context: Context, pcName: String) = NotificationCompat.Builder(context, CHANNEL_SCREEN)
        .setSmallIcon(R.drawable.ic_stat_alert)
        .setContentTitle("Ekranınız $pcName üzerinde görünüyor")
        .setContentText("Bildirimler ve yazdıklarınız da görünür")
        .setColor(0xFF1A66D2.toInt())
        .setOngoing(true).setOnlyAlertOnce(true).setGroup("screen")
        .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
        .setContentIntent(openApp(context))
        .addAction(0, "Durdur", PendingIntent.getService(context, ID_SCREEN, com.seroteknoloji.commandcenter.share.ScreenShareService.stopIntent(context), PendingIntent.FLAG_IMMUTABLE))
        .build()

    fun clearLocked(context: Context, pcId: String) = NotificationManagerCompat.from(context).cancel(lockId(pcId))

    fun clearAlert(context: Context, ruleId: String) = NotificationManagerCompat.from(context).cancel(ruleId.hashCode())

    fun monitor(context: Context, text: String) = NotificationCompat.Builder(context, CHANNEL_MONITOR)
        .setSmallIcon(R.drawable.ic_stat_alert)
        .setContentTitle("Uyarılar için bağlı")
        .setContentText(text)
        .setOngoing(true).setSilent(true)
        .setContentIntent(openApp(context))
        .build()
}

/** Kullanıcı açarsa: uygulama arka plandayken de bağlantıyı açık tutup eşik uyarılarını alır. */
class MonitorService : Service() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val n = Notifier.monitor(this, "PC'den gelen uyarılar telefonunuza iletilir")
        ServiceCompat.startForeground(this, Notifier.ID_MONITOR, n,
            if (Build.VERSION.SDK_INT >= 34) ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE else 0)
        val graph = AppGraph.get(this)
        graph.connections.setMonitor(true)
        scope.launch {
            graph.connections.state.collect { s ->
                val text = when (s) {
                    is com.seroteknoloji.commandcenter.net.ConnState.Connected -> "${s.profile.pcName} · ${Fmt.transport(s.transport)}"
                    is com.seroteknoloji.commandcenter.net.ConnState.Offline -> "${s.profile.pcName} · bağlantı bekleniyor"
                    else -> "Bağlantı bekleniyor"
                }
                runCatching { NotificationManagerCompat.from(this@MonitorService).notify(Notifier.ID_MONITOR, Notifier.monitor(this@MonitorService, text)) }
            }
        }
        return START_STICKY
    }

    override fun onDestroy() {
        AppGraph.get(this).connections.setMonitor(false)
        scope.cancel()
        super.onDestroy()
    }

    companion object {
        fun start(context: Context) = androidx.core.content.ContextCompat.startForegroundService(context, Intent(context, MonitorService::class.java))
        fun stop(context: Context) = context.stopService(Intent(context, MonitorService::class.java))
    }
}
