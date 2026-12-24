package com.seroteknoloji.commandcenter.notify

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.widget.RemoteViews
import android.widget.Toast
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.MainActivity
import com.seroteknoloji.commandcenter.R
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.MediaKey
import com.seroteknoloji.commandcenter.protocol.MediaStatus
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.PowerAction
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.protocol.ZELORA_TIMEOUT_MS
import com.seroteknoloji.commandcenter.protocol.ZeloraMode
import com.seroteknoloji.commandcenter.protocol.ZeloraState
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.widgets.zeloraDone
import com.seroteknoloji.commandcenter.ui.widgets.zeloraProblem
import com.seroteknoloji.commandcenter.ui.widgets.zeloraToggle
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

internal val widgetScope = CoroutineScope(SupervisorJob() + Dispatchers.Main)

/** Widget'ta gösterilecek iki satır: başlık ve "sanatçı · oynatıcı". */
internal fun widgetLines(s: MediaStatus?, pcName: String?): Pair<String, String> {
    val now = s?.now
    if (s == null) return "PC medya" to (pcName?.let { "$it · bağlı değil" } ?: "Bağlı değil")
    val title = now?.title ?: "Şu an çalan bir şey yok"
    val sub = listOfNotNull(now?.artist, now?.app ?: s.player?.app ?: pcName).joinToString(" · ")
    return title to sub
}

/**
 * Ana ekran widget'ı: PC'de çalan ve önceki / oynat-duraklat / sonraki.
 * Bildirim paneli denetimi açıksa onun yoklamasıyla canlı güncellenir; değilse düğmeye basınca yenilenir.
 */
class MediaWidget : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) = render(context, manager, ids)

    override fun onReceive(context: Context, intent: Intent) {
        val key = intent.getStringExtra(EXTRA_KEY)
        if (intent.action != ACTION_KEY || key == null) return super.onReceive(context, intent)
        val app = context.applicationContext
        val graph = AppGraph.get(app)
        val pending = goAsync()
        widgetScope.launch {
            try {
                val err = runFromWidget(graph) {
                    connections.call<MediaKey, Empty>(Ops.MEDIA_KEY, MediaKey(key))
                    delay(400)
                    runCatching { connections.call<Empty, MediaStatus>(Ops.MEDIA_GET, Empty) }.getOrNull()
                        ?.let { push(app, it, connections.connected()?.profile?.pcName) }
                }
                if (err != null) Toast.makeText(app, err, Toast.LENGTH_SHORT).show()
            } finally { pending.finish() }
        }
    }

    companion object {
        private const val ACTION_KEY = "com.seroteknoloji.commandcenter.WIDGET_MEDIA_KEY"
        private const val EXTRA_KEY = "key"
        private const val PREFS = "widget_media"

        /** Son durumu saklar ve ekleniyse widget'ları günceller (PcMediaService her yoklamada çağırır). */
        fun push(context: Context, s: MediaStatus?, pcName: String?) {
            val (title, sub) = widgetLines(s, pcName)
            val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            val playing = s?.now?.status == "playing"
            if (prefs.getString("t", null) == title && prefs.getString("s", null) == sub && prefs.getBoolean("p", false) == playing) return
            prefs.edit().putString("t", title).putString("s", sub).putBoolean("p", playing).apply()
            val manager = AppWidgetManager.getInstance(context)
            val ids = manager.getAppWidgetIds(ComponentName(context, MediaWidget::class.java))
            if (ids.isNotEmpty()) render(context, manager, ids)
        }

        private fun render(context: Context, manager: AppWidgetManager, ids: IntArray) {
            val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            val playing = prefs.getBoolean("p", false)
            val v = RemoteViews(context.packageName, R.layout.widget_media).apply {
                setTextViewText(R.id.w_title, prefs.getString("t", null) ?: "PC medya")
                setTextViewText(R.id.w_sub, prefs.getString("s", null) ?: "PC'deki oynatıcıyı yönetir")
                setImageViewResource(R.id.w_play, if (playing) R.drawable.ic_w_pause else R.drawable.ic_w_play)
                setContentDescription(R.id.w_play, if (playing) "Duraklat" else "Oynat")
                setOnClickPendingIntent(R.id.w_open, openApp(context))
                setOnClickPendingIntent(R.id.w_prev, keyIntent(context, "prev", 1))
                setOnClickPendingIntent(R.id.w_play, keyIntent(context, "play_pause", 2))
                setOnClickPendingIntent(R.id.w_next, keyIntent(context, "next", 3))
            }
            manager.updateAppWidget(ids, v)
        }

        private fun keyIntent(context: Context, key: String, code: Int) = PendingIntent.getBroadcast(context, code,
            Intent(context, MediaWidget::class.java).setAction(ACTION_KEY).putExtra(EXTRA_KEY, key),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
    }
}

/**
 * Widget'tan PC'ye tek istek: goAsync süresi (~10 sn) içinde kalır. Başarıda null, aksi halde gösterilecek hata.
 */
internal suspend fun runFromWidget(graph: AppGraph, block: suspend AppGraph.() -> Unit): String? =
    when (val r = withTimeoutOrNull(9_000) { runOnPc(graph, 7_000, block) ?: "" }) {
        null -> "PC'ye bağlanılamadı"
        "" -> null
        else -> r
    }

/** Widget düğmelerinin tıklama hedefleri. Kilitle arka planda çalışır; diğerleri parmak izi için uygulamayı açar. */
internal object WidgetIntents {
    const val ACTION_LOCK = "com.seroteknoloji.commandcenter.WIDGET_LOCK"

    fun lock(context: Context): PendingIntent = PendingIntent.getBroadcast(context, 0,
        Intent(context, LockWidget::class.java).setAction(ACTION_LOCK), PendingIntent.FLAG_IMMUTABLE)

    fun inApp(context: Context, kind: String): PendingIntent = PendingIntent.getActivity(context, 100 + kind.hashCode() % 1000,
        Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP).putExtra(MainActivity.EXTRA_WIDGET, kind),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
}

/** Ana ekran widget'ı (1x1): tek dokunuşla PC'yi kilitler. */
class LockWidget : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        val v = RemoteViews(context.packageName, R.layout.widget_lock).apply {
            setOnClickPendingIntent(android.R.id.background, WidgetIntents.lock(context))
        }
        manager.updateAppWidget(ids, v)
    }

    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != WidgetIntents.ACTION_LOCK) return super.onReceive(context, intent)
        val app = context.applicationContext
        val pending = goAsync()
        widgetScope.launch {
            try {
                val err = runFromWidget(AppGraph.get(app)) {
                    connections.call<PowerAction, Empty>(Ops.POWER_ACTION, PowerAction("lock", confirm = true))
                }
                Toast.makeText(app, err ?: "PC kilitlendi", Toast.LENGTH_SHORT).show()
            } finally { pending.finish() }
        }
    }
}

/** Ana ekran widget'ı (1x1): tek dokunuşla PC'de Zelora Tune'un oyun modunu açar, açıksa kapatır. */
class GameModeWidget : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        val v = RemoteViews(context.packageName, R.layout.widget_game).apply {
            setOnClickPendingIntent(android.R.id.background, PendingIntent.getBroadcast(context, 0,
                Intent(context, GameModeWidget::class.java).setAction(ACTION_TOGGLE), PendingIntent.FLAG_IMMUTABLE))
        }
        manager.updateAppWidget(ids, v)
    }

    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != ACTION_TOGGLE) return super.onReceive(context, intent)
        val app = context.applicationContext
        val pending = goAsync()
        // Mod değişimi goAsync süresinden uzun sürebilir: iş ayrı yürür, sonucu gelince söylenir.
        val work = widgetScope.launch {
            var text = ""
            val err = runOnPc(AppGraph.get(app), 7_000) { text = toggle() }
            Toast.makeText(app, err ?: text, Toast.LENGTH_LONG).show()
        }
        widgetScope.launch { try { withTimeoutOrNull(9_000) { work.join() } } finally { pending.finish() } }
    }

    private suspend fun AppGraph.toggle(): String {
        val c = connections.connected() ?: return "PC'ye bağlanılamadı"
        if (Scopes.ZELORA_CONTROL !in c.scopes) return "İzin kapalı. PC'de Cihazlar → İzinler: ${Fmt.scope(Scopes.ZELORA_CONTROL)}"
        if ("zelora" !in c.caps) return "Bunun için PC'deki CommandCenter'ı güncelleyin."
        val now = connections.call<Empty, ZeloraState>(Ops.ZELORA_STATUS, Empty, ZELORA_TIMEOUT_MS)
        zeloraProblem(now)?.let { return it }
        val request = zeloraToggle(now, "game")
        return zeloraDone(connections.call<ZeloraMode, ZeloraState>(Ops.ZELORA_MODE, request, ZELORA_TIMEOUT_MS), request)
    }

    private companion object { const val ACTION_TOGGLE = "com.seroteknoloji.commandcenter.WIDGET_GAME_MODE" }
}

/** Uygulamayı açıp bir işlem başlatan 1x1 widget (PC'yi aç / Kilit aç / Giriş yap). */
abstract class InAppActionWidget(private val layout: Int, private val kind: String) : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        val v = RemoteViews(context.packageName, layout).apply {
            setOnClickPendingIntent(android.R.id.background, WidgetIntents.inApp(context, kind))
        }
        manager.updateAppWidget(ids, v)
    }
}

class WakeWidget : InAppActionWidget(R.layout.widget_wake, "wake")
class UnlockWidget : InAppActionWidget(R.layout.widget_unlock, "unlock")
class SignInWidget : InAppActionWidget(R.layout.widget_signin, "signin")

/** 4x1 şerit: PC'yi aç, Kilitle, Kilit aç, Giriş yap. */
class ShortcutsWidget : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        val v = RemoteViews(context.packageName, R.layout.widget_shortcuts).apply {
            setOnClickPendingIntent(R.id.w_s_wake, WidgetIntents.inApp(context, "wake"))
            setOnClickPendingIntent(R.id.w_s_lock, WidgetIntents.lock(context))
            setOnClickPendingIntent(R.id.w_s_unlock, WidgetIntents.inApp(context, "unlock"))
            setOnClickPendingIntent(R.id.w_s_signin, WidgetIntents.inApp(context, "signin"))
        }
        manager.updateAppWidget(ids, v)
    }
}

private fun openApp(context: Context) = PendingIntent.getActivity(context, 0,
    Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE)
