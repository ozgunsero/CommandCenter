package com.seroteknoloji.commandcenter.share

import android.app.Activity
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import androidx.core.content.IntentCompat
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.notify.Notifier
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch

/** Ekran paylaşılırken çalışan ön plan hizmeti: Android yakalamayı yalnızca böyle bir hizmete verir. "Durdur" düğmeli bildirimi gösterir. */
class ScreenShareService : Service() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private val share by lazy { AppGraph.get(this).screenShare }
    private var projection: MediaProjection? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val r = share.request.value
        if (intent?.action == ACTION_STOP) {
            r?.stopped()
            if (projection == null) stopSelf()
            return START_NOT_STICKY
        }
        try {
            ServiceCompat.startForeground(this, Notifier.ID_SCREEN, Notifier.screenSharing(this, r?.pcName ?: "PC"),
                if (Build.VERSION.SDK_INT >= 29) ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION else 0)
            val permission = intent?.let { IntentCompat.getParcelableExtra(it, EXTRA_PERMISSION, Intent::class.java) }
            if (r == null || permission == null) { stopSelf(); return START_NOT_STICKY }   // PC bu arada vazgeçti
            val p = getSystemService(MediaProjectionManager::class.java).getMediaProjection(Activity.RESULT_OK, permission)
                ?: throw IllegalStateException("ekran yakalama açılamadı")
            projection?.stop()
            projection = p
            // Android'in kendi "durdur" düğmesi, ekran kilidi ya da başka bir paylaşım.
            p.registerCallback(object : MediaProjection.Callback() { override fun onStop() = r.stopped() }, Handler(Looper.getMainLooper()))
            scope.launch {
                share.request.first { it !== r }
                if (projection === p) stopSelf() else p.stop()
            }
            r.projection.complete(p)
        } catch (e: RuntimeException) {   // SecurityException, ForegroundServiceStartNotAllowedException
            r?.failed(e.message)
            stopSelf()
        }
        return START_NOT_STICKY
    }

    override fun onDestroy() {
        projection?.stop()
        scope.cancel()
        super.onDestroy()
    }

    companion object {
        private const val ACTION_STOP = "stop"
        private const val EXTRA_PERMISSION = "permission"
        fun start(context: Context, permission: Intent) =
            ContextCompat.startForegroundService(context, Intent(context, ScreenShareService::class.java).putExtra(EXTRA_PERMISSION, permission))
        fun stopIntent(context: Context): Intent = Intent(context, ScreenShareService::class.java).setAction(ACTION_STOP)
    }
}
