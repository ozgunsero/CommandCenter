package com.seroteknoloji.commandcenter.share

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.media.projection.MediaProjectionConfig
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Bundle
import android.widget.Toast
import com.seroteknoloji.commandcenter.AppGraph
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch

/** Saydam etkinlik: Android'in "ekran paylaşılsın mı?" sorusunu açar ve izni [ScreenShareService]'e verir. */
class ScreenShareActivity : Activity() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private val share by lazy { AppGraph.get(this).screenShare }
    private var request: ScreenShare.Request? = null
    private var answered = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val r = share.request.value
        if (r == null) { finish(); return }   // eski bildirim: PC bu arada vazgeçti
        request = r
        if (savedInstanceState == null) {
            Toast.makeText(this, "${r.pcName} bu telefonun ekranını görmek istiyor", Toast.LENGTH_LONG).show()
            val manager = getSystemService(MediaProjectionManager::class.java)
            @Suppress("DEPRECATION")
            startActivityForResult(if (Build.VERSION.SDK_INT >= 34) manager.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay())
                else manager.createScreenCaptureIntent(), ASK)
        }
        // PC vazgeçerse ya da bağlantı koparsa soru ekranda kalmasın.
        scope.launch { share.request.first { it !== r }; finishActivity(ASK); finish() }
    }

    @Deprecated("Deprecated in Java")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        if (requestCode != ASK) return
        answered = true
        // Hizmet, bu etkinlik görünürken başlatılır; arka planda Android ön plan hizmetine izin vermez.
        if (resultCode == RESULT_OK && data != null) ScreenShareService.start(this, data) else request?.denied()
        finish()
    }

    override fun onDestroy() {
        scope.cancel()
        if (isFinishing && !answered) request?.denied()
        super.onDestroy()
    }

    companion object {
        private const val ASK = 1
        fun intent(context: Context): Intent = Intent(context, ScreenShareActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    }
}
