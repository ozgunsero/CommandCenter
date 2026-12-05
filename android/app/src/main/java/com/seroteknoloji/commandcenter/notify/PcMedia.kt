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
import android.support.v4.media.MediaMetadataCompat
import android.support.v4.media.session.MediaSessionCompat
import android.support.v4.media.session.PlaybackStateCompat
import android.widget.Toast
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import androidx.media.VolumeProviderCompat
import androidx.media.app.NotificationCompat.MediaStyle
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.MainActivity
import com.seroteknoloji.commandcenter.R
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.AudioSet
import com.seroteknoloji.commandcenter.protocol.AudioState
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.MediaKey
import com.seroteknoloji.commandcenter.protocol.MediaStatus
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.Scopes
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** Ses adımı: telefonun ses tuşu PC sesini 5'er 5'er değiştirir (0–100 → 0–20 adım). */
internal const val PcVolumeStep = 5

/** Telefon ses tuşunun dokunduğu PC sesi: oynatıcının kendi sesi varsa o, yoksa sistem sesi. */
internal fun volumeTarget(s: MediaStatus): Pair<Boolean, Int> =
    if (s.player != null) true to s.player.volume else false to s.system.volume

/** Çalan parçanın kimliği (oynatıcı + başlık); kapatılan oynatıcı parça değişince geri gelir. */
internal fun trackKey(s: MediaStatus?): String? = s?.now?.let { "${it.app}|${it.title}|${it.artist}" }

internal fun stepsOf(volume: Int) = ((volume.coerceIn(0, 100) + PcVolumeStep / 2) / PcVolumeStep)

/**
 * Bildirim panelinde PC medya denetimi: Android'in kendi medya oynatıcısı (MediaSession) PC'de
 * çalanı gösterir; önceki / oynat-duraklat / sonraki düğmeleri ve telefonun ses tuşları PC'yi yönetir.
 * Bağlantıyı açık tutmak için ön plan hizmetidir; ~2 sn'de bir media.get ile yenilenir.
 */
class PcMediaService : Service() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private lateinit var session: MediaSessionCompat
    private var last: MediaStatus? = null
    private var pcName: String? = null
    private var connected = false
    private var volumeJob: Job? = null
    /** Kullanıcı oynatıcıyı kapattığında çalan parçanın anahtarı; parça değişince oynatıcı geri gelir. */
    private var dismissedKey: String? = null
    private var dismissedWhilePlaying = false
    /** Kullanıcı ses tuşuna bastıktan sonra kısa süre yoklamadaki eski değeri yok say. */
    private var volumeTouchedAt = 0L

    private val graph get() = AppGraph.get(this)

    private val volume = object : VolumeProviderCompat(VOLUME_CONTROL_ABSOLUTE, 100 / PcVolumeStep, 0) {
        override fun onSetVolumeTo(volume: Int) = sendVolume(volume.coerceIn(0, maxVolume))
        override fun onAdjustVolume(direction: Int) {
            if (direction != 0) sendVolume((currentVolume + direction).coerceIn(0, maxVolume))
        }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        createChannel(this)
        session = MediaSessionCompat(this, "CommandCenterPC").apply {
            setCallback(object : MediaSessionCompat.Callback() {
                override fun onPlay() = key("play_pause")
                override fun onPause() = key("play_pause")
                override fun onSkipToNext() = key("next")
                override fun onSkipToPrevious() = key("prev")
                // Bildirimdeki oynatıcı kapatılınca (kaydırma / X) yalnızca gizle; PC'de çalan sürsün.
                override fun onStop() = dismiss()
            })
            setSessionActivity(openApp(this@PcMediaService))
            setPlaybackToRemote(volume)
            isActive = false
        }
        ServiceCompat.startForeground(this, ID_MEDIA, idleNotification(),
            if (Build.VERSION.SDK_INT >= 34) ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE else 0)
        // Hizmet açık kaldıkça bağlantıyı tut.
        scope.launch { graph.connections.hold { awaitCancellation() } }
        scope.launch { graph.connections.state.collect { s ->
            val c = s as? ConnState.Connected
            connected = c != null && Scopes.MEDIA_CONTROL in c.scopes
            pcName = when (s) {
                is ConnState.Connected -> s.profile.pcName
                is ConnState.Offline -> s.profile.pcName
                is ConnState.Connecting -> s.profile.pcName
                else -> pcName
            }
            if (!connected) { last = null; render() }
        } }
        scope.launch { poll() }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_KEY -> intent.getStringExtra(EXTRA_KEY)?.let(::key)
            ACTION_DISMISS -> dismiss()
        }
        return START_STICKY
    }

    private suspend fun poll() {
        while (true) {
            if (connected) refresh()
            delay(2_000)
        }
    }

    private suspend fun refresh() {
        val c = graph.connections
        val s = runCatching { c.call<Empty, MediaStatus>(Ops.MEDIA_GET, Empty) }.getOrNull()
            ?: runCatching { MediaStatus(system = c.call<Empty, AudioState>(Ops.AUDIO_GET, Empty)) }.getOrNull()
        if (s != null) { last = s; render() }
    }

    private fun key(k: String) {
        scope.launch {
            val r = runCatching { graph.connections.call<MediaKey, Empty>(Ops.MEDIA_KEY, MediaKey(k)) }
            if (r.isFailure) { toast("PC'ye ulaşılamadı"); return@launch }
            delay(400); refresh()
        }
    }

    private fun dismiss() {
        dismissedKey = trackKey(last) ?: ""
        dismissedWhilePlaying = last?.now?.status == "playing"
        render()
    }

    private fun sendVolume(steps: Int) {
        val s = last ?: return
        volume.currentVolume = steps
        volumeTouchedAt = System.currentTimeMillis()
        val (player, _) = volumeTarget(s)
        val v = steps * PcVolumeStep
        volumeJob?.cancel()
        volumeJob = scope.launch {
            delay(120) // hızlı basışları tek isteğe topla
            runCatching {
                last = if (player) graph.connections.call<AudioSet, MediaStatus>(Ops.MEDIA_VOLUME, AudioSet(volume = v))
                else s.copy(system = graph.connections.call<AudioSet, AudioState>(Ops.AUDIO_SET, AudioSet(volume = v)))
            }
        }
    }

    private fun render() {
        val s = last
        val now = s?.now
        val playing = now?.status == "playing"
        val key = trackKey(s)
        // Yeni parça başladıysa ya da duraklatılmışken kapatılan parça yeniden çalıyorsa oynatıcı geri gelir.
        if (dismissedKey != null && ((key != null && key != dismissedKey) || (playing && !dismissedWhilePlaying))) dismissedKey = null
        val showPlayer = connected && now != null && dismissedKey == null
        runCatching { MediaWidget.push(this, if (connected) s else null, pcName) }
        if (!showPlayer) {
            // Çalan yok ya da kullanıcı kapattı: medya kartı gizlenir, bağlantı için küçük sessiz bildirim kalır.
            session.isActive = false
            session.setPlaybackState(PlaybackStateCompat.Builder().setState(PlaybackStateCompat.STATE_NONE, 0, 0f).build())
            runCatching { NotificationManagerCompat.from(this).notify(ID_MEDIA, idleNotification()) }
            return
        }
        session.isActive = true
        val title = now?.title ?: "Bilinmeyen parça"
        val artist = now?.artist.orEmpty()
        val app = listOfNotNull(pcName, now?.app ?: s?.player?.app).joinToString(" · ")
        session.setMetadata(MediaMetadataCompat.Builder()
            .putString(MediaMetadataCompat.METADATA_KEY_TITLE, title)
            .putString(MediaMetadataCompat.METADATA_KEY_ARTIST, artist)
            .putString(MediaMetadataCompat.METADATA_KEY_ALBUM, app)
            .build())
        session.setPlaybackState(PlaybackStateCompat.Builder()
            .setActions(PlaybackStateCompat.ACTION_PLAY or PlaybackStateCompat.ACTION_PAUSE or PlaybackStateCompat.ACTION_PLAY_PAUSE or
                PlaybackStateCompat.ACTION_SKIP_TO_NEXT or PlaybackStateCompat.ACTION_SKIP_TO_PREVIOUS or PlaybackStateCompat.ACTION_STOP)
            .setState(if (playing) PlaybackStateCompat.STATE_PLAYING else PlaybackStateCompat.STATE_PAUSED,
                PlaybackStateCompat.PLAYBACK_POSITION_UNKNOWN, if (playing) 1f else 0f)
            .build())
        if (s != null && System.currentTimeMillis() - volumeTouchedAt > 1_500) volume.currentVolume = stepsOf(volumeTarget(s).second)
        runCatching { NotificationManagerCompat.from(this).notify(ID_MEDIA, buildNotification(title, artist, app, playing)) }
    }

    /** Medya kartı gizliyken hizmetin ön plan bildirimi: en düşük önem, durum çubuğunda simge yok. */
    private fun idleNotification() = NotificationCompat.Builder(this, CHANNEL_IDLE)
        .setSmallIcon(R.drawable.ic_cc_media)
        .setContentTitle("PC medya denetimi hazır")
        .setContentText(if (connected) "PC'de bir şey çalınca oynatıcı burada görünür" else "${pcName ?: "PC"} · bağlantı bekleniyor")
        .setContentIntent(openApp(this))
        .setSilent(true).setShowWhen(false)
        .setPriority(NotificationCompat.PRIORITY_MIN)
        .build()

    private fun buildNotification(title: String = "PC medya denetimi", text: String = "", sub: String = "", playing: Boolean = false) =
        NotificationCompat.Builder(this, CHANNEL_MEDIA)
            .setSmallIcon(R.drawable.ic_cc_media)
            .setContentTitle(title)
            .setContentText(text.ifEmpty { sub })
            .setSubText(if (text.isEmpty()) null else sub)
            .setContentIntent(openApp(this))
            .setOngoing(playing).setSilent(true).setShowWhen(false)
            .setDeleteIntent(PendingIntent.getService(this, 4, Intent(this, PcMediaService::class.java).setAction(ACTION_DISMISS),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT))
            .setVisibility(NotificationCompat.VISIBILITY_PUBLIC)
            .setCategory(NotificationCompat.CATEGORY_TRANSPORT)
            .addAction(R.drawable.ic_cc_prev, "Önceki parça", keyIntent("prev", 1))
            .addAction(if (playing) R.drawable.ic_cc_pause else R.drawable.ic_cc_play,
                if (playing) "Duraklat" else "Oynat", keyIntent("play_pause", 2))
            .addAction(R.drawable.ic_cc_next, "Sonraki parça", keyIntent("next", 3))
            .setStyle(MediaStyle().setMediaSession(session.sessionToken).setShowActionsInCompactView(0, 1, 2))
            .build()

    private fun keyIntent(k: String, code: Int) = PendingIntent.getService(this, code,
        Intent(this, PcMediaService::class.java).setAction(ACTION_KEY).putExtra(EXTRA_KEY, k),
        PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)

    private fun toast(msg: String) = Toast.makeText(this, msg, Toast.LENGTH_SHORT).show()

    override fun onDestroy() {
        scope.cancel()
        session.isActive = false
        session.release()
        super.onDestroy()
    }

    companion object {
        const val CHANNEL_MEDIA = "pc.media"
        const val CHANNEL_IDLE = "pc.media.idle"
        const val ID_MEDIA = 12
        private const val ACTION_DISMISS = "com.seroteknoloji.commandcenter.MEDIA_DISMISS"
        private const val ACTION_KEY = "com.seroteknoloji.commandcenter.MEDIA_KEY"
        private const val EXTRA_KEY = "key"

        fun createChannel(context: Context) = context.getSystemService(NotificationManager::class.java)
            .createNotificationChannel(NotificationChannel(CHANNEL_MEDIA, "PC medya denetimi", NotificationManager.IMPORTANCE_LOW)
                .apply { description = "Bildirim panelinde PC'de çalanı ve oynatıcı düğmelerini gösterir"; setShowBadge(false) })
            .also {
                context.getSystemService(NotificationManager::class.java).createNotificationChannel(
                    NotificationChannel(CHANNEL_IDLE, "PC medya denetimi (beklemede)", NotificationManager.IMPORTANCE_MIN)
                        .apply { description = "Çalan bir şey yokken bağlantıyı açık tutan sessiz bildirim"; setShowBadge(false) })
            }

        private fun openApp(context: Context) = PendingIntent.getActivity(context, 0,
            Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE)

        fun start(context: Context) = ContextCompat.startForegroundService(context, Intent(context, PcMediaService::class.java))
        fun stop(context: Context) = context.stopService(Intent(context, PcMediaService::class.java))
    }
}
