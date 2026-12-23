package com.seroteknoloji.commandcenter

import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import androidx.fragment.app.FragmentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.lifecycle.lifecycleScope
import com.seroteknoloji.commandcenter.ui.AppRoot
import com.seroteknoloji.commandcenter.ui.theme.CommandCenterTheme
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch

/** Uygulamaya dışarıdan gelen istekler (derin bağlantı, paylaşım). */
sealed interface Incoming {
    data class Link(val uri: String) : Incoming
    data class Share(val uris: List<Uri>) : Incoming
    /** "PC kilitlendi" bildiriminden: o PC için kilit açma akışını başlat. */
    data class Unlock(val pcId: String) : Incoming
    /** Ana ekran widget'ından: "wake" (PC'yi aç), "unlock" (kilit aç) ya da "signin" (açılış ekranında giriş). */
    data class WidgetAction(val kind: String) : Incoming
}

/** FragmentActivity: BiometricPrompt (kilit açma şifresini parmak iziyle açmak) bunu gerektirir. */
class MainActivity : FragmentActivity() {
    val incoming = MutableSharedFlow<Incoming>(replay = 1, extraBufferCapacity = 4)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        val graph = AppGraph.get(this)
        setContent {
            val theme by graph.settings.theme.collectAsState(initial = "system")
            val palette by graph.settings.palette.collectAsState(initial = "brand")
            // Durum/gezinme çubuğu simgeleri uygulamanın gündüz/gece seçimine uysun (sistem koyu, uygulama açıksa okunmuyordu).
            val dark = when (theme) { "light" -> false; "dark" -> true; else -> androidx.compose.foundation.isSystemInDarkTheme() }
            // Döndürünce etkinlik yeniden kurulmaz ama çubuk simgeleri sistemin temasına döner; bu yüzden yönle birlikte yinelenir.
            androidx.compose.runtime.LaunchedEffect(dark, androidx.compose.ui.platform.LocalConfiguration.current.orientation) {
                val t = android.graphics.Color.TRANSPARENT
                enableEdgeToEdge(
                    statusBarStyle = if (dark) androidx.activity.SystemBarStyle.dark(t) else androidx.activity.SystemBarStyle.light(t, t),
                    navigationBarStyle = if (dark) androidx.activity.SystemBarStyle.dark(t) else androidx.activity.SystemBarStyle.light(t, t),
                )
            }
            CommandCenterTheme(theme, palette) { AppRoot(graph, incoming) }
        }
        if (savedInstanceState == null) handle(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handle(intent)
    }

    @Suppress("DEPRECATION")
    private fun handle(intent: Intent?) {
        intent ?: return
        intent.getStringExtra(EXTRA_UNLOCK)?.let { pcId ->
            intent.removeExtra(EXTRA_UNLOCK)
            lifecycleScope.launch { incoming.emit(Incoming.Unlock(pcId)) }
            return
        }
        intent.getStringExtra(EXTRA_WIDGET)?.let { kind ->
            intent.removeExtra(EXTRA_WIDGET)
            lifecycleScope.launch { incoming.emit(Incoming.WidgetAction(kind)) }
            return
        }
        val item = when (intent.action) {
            Intent.ACTION_VIEW -> intent.dataString?.let { Incoming.Link(it) }
            Intent.ACTION_SEND -> (if (Build.VERSION.SDK_INT >= 33) intent.getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java) else intent.getParcelableExtra(Intent.EXTRA_STREAM))
                ?.let { Incoming.Share(listOf(it)) }
            Intent.ACTION_SEND_MULTIPLE -> (if (Build.VERSION.SDK_INT >= 33) intent.getParcelableArrayListExtra(Intent.EXTRA_STREAM, Uri::class.java) else intent.getParcelableArrayListExtra(Intent.EXTRA_STREAM))
                ?.let { Incoming.Share(it) }
            else -> null
        } ?: return
        lifecycleScope.launch { incoming.emit(item) }
    }

    companion object {
        const val EXTRA_UNLOCK = "com.seroteknoloji.commandcenter.UNLOCK"
        const val EXTRA_WIDGET = "com.seroteknoloji.commandcenter.WIDGET_ACTION"
    }
}
