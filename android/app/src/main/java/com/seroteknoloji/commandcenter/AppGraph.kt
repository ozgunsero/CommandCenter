package com.seroteknoloji.commandcenter

import android.app.Application
import android.content.Context
import android.os.Build
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import androidx.lifecycle.DefaultLifecycleObserver
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.ProcessLifecycleOwner
import com.seroteknoloji.commandcenter.data.ProfileRepository
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.net.ConnectionManager
import com.seroteknoloji.commandcenter.net.PairingFlow
import com.seroteknoloji.commandcenter.notify.MonitorService
import com.seroteknoloji.commandcenter.notify.Notifier
import com.seroteknoloji.commandcenter.protocol.AlertRaised
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.security.KeystoreSigner
import com.seroteknoloji.commandcenter.transfer.TransferRepository
import com.seroteknoloji.commandcenter.transfer.TransferWorker
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch

class CommandCenterApp : Application() {
    override fun onCreate() {
        super.onCreate()
        Notifier.createChannels(this)
        val graph = AppGraph.get(this)
        ProcessLifecycleOwner.get().lifecycle.addObserver(object : DefaultLifecycleObserver {
            override fun onStart(owner: LifecycleOwner) {
                graph.connections.setForeground(true)
                graph.startServicesOnce()
            }
            override fun onStop(owner: LifecycleOwner) = graph.connections.setForeground(false)
        })
        graph.start()
    }
}

private val Context.settingsStore by preferencesDataStore("settings")

/** Kullanıcı tercihleri. */
class SettingsRepository(private val context: Context) {
    private val themeKey = stringPreferencesKey("theme")
    private val monitorKey = booleanPreferencesKey("monitor")
    private val paletteKey = stringPreferencesKey("palette")
    private val mediaPanelKey = booleanPreferencesKey("media_panel")
    val mediaPanel: Flow<Boolean> = context.settingsStore.data.map { it[mediaPanelKey] ?: false }
    suspend fun setMediaPanel(v: Boolean) = context.settingsStore.edit { it[mediaPanelKey] = v }
    val palette: Flow<String> = context.settingsStore.data.map { it[paletteKey] ?: "brand" }
    suspend fun setPalette(v: String) = context.settingsStore.edit { it[paletteKey] = v }
    val theme: Flow<String> = context.settingsStore.data.map { it[themeKey] ?: "system" }
    val monitor: Flow<Boolean> = context.settingsStore.data.map { it[monitorKey] ?: false }
    suspend fun setTheme(v: String) = context.settingsStore.edit { it[themeKey] = v }
    suspend fun setMonitor(v: Boolean) = context.settingsStore.edit { it[monitorKey] = v }
}

/** Basit bağımlılık kabı (uygulama ömrü boyunca tek örnek). */
class AppGraph private constructor(val context: Context) {
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    val signer by lazy { KeystoreSigner() }
    val profiles = ProfileRepository(context)
    val settings = SettingsRepository(context)
    val transfers = TransferRepository(context)
    val appOrder = com.seroteknoloji.commandcenter.data.AppOrderStore(context)
    val connections by lazy { ConnectionManager(context, profiles, signer) }
    val pairing by lazy { PairingFlow(signer) }
    val updater by lazy { com.seroteknoloji.commandcenter.update.AppUpdater(context).also { com.seroteknoloji.commandcenter.update.AppUpdater.instance = it } }

    /** Bağlı PC'nin kilit durumu (session.lock olayı); bağlantı koparsa bilinmez (null). */
    val lockState = kotlinx.coroutines.flow.MutableStateFlow<com.seroteknoloji.commandcenter.protocol.SessionLockEvt?>(null)
    /** Bildirimden gelen "kilidi aç" isteği (pcId); PC bağlanınca kabuk (PcActions) karşılar. */
    val unlockRequest = kotlinx.coroutines.flow.MutableStateFlow<String?>(null)

    private val shared = java.util.concurrent.ConcurrentHashMap<String, Any>()
    /** Uygulama ömrü boyunca tekil nesne (örn. widget'ların paylaştığı PC yoklamaları). */
    @Suppress("UNCHECKED_CAST")
    fun <T : Any> shared(key: String, create: (AppGraph) -> T): T = shared.computeIfAbsent(key) { create(this) } as T

    val deviceName: String get() = android.provider.Settings.Global.getString(context.contentResolver, "device_name") ?: "${Build.MANUFACTURER} ${Build.MODEL}"
    val deviceModel: String get() = "${Build.MANUFACTURER} ${Build.MODEL}".trim()

    private var servicesStarted = false

    /**
     * Ayarlarda açık olan ön plan hizmetlerini başlatır. Yalnızca uygulama görünürken çağrılır: süreç
     * arka planda (widget, kutucuk) başladığında Android ön plan hizmetine izin vermez ve uygulama çöker.
     */
    fun startServicesOnce() {
        if (servicesStarted) return
        servicesStarted = true
        scope.launch {
            if (settings.monitor.first()) runCatching { MonitorService.start(context) }
            if (settings.mediaPanel.first()) runCatching { com.seroteknoloji.commandcenter.notify.PcMediaService.start(context) }
        }
    }

    fun start() {
        scope.launch {
            if (transfers.all().any { it.status.name in setOf("QUEUED", "SENDING") }) TransferWorker.kick(context)
        }
        // PC yeni bir APK sunuyorsa güncelleme önerisi.
        scope.launch { connections.updateInfo.collect { updater.offer(it?.android) } }
        // Eşik uyarıları: uygulama ön planda değilken sistem bildirimi.
        scope.launch {
            connections.events.collect { e ->
                val s = connections.state.value as? ConnState.Connected ?: return@collect
                when (e.op) {
                    Ops.ALERT_RAISED -> runCatching { e.body<AlertRaised>() }.onSuccess { Notifier.alert(context, s.profile.pcName, it) }
                    Ops.ALERT_CLEARED -> runCatching { e.body<com.seroteknoloji.commandcenter.protocol.AlertCleared>() }.onSuccess { Notifier.clearAlert(context, it.ruleId) }
                    Ops.SESSION_LOCK -> runCatching { e.body<com.seroteknoloji.commandcenter.protocol.SessionLockEvt>() }.onSuccess { l ->
                        lockState.value = l
                        if (l.locked && l.canUnlock && com.seroteknoloji.commandcenter.protocol.Scopes.UNLOCK in s.scopes) Notifier.locked(context, s.profile.pcName, s.profile.pcId)
                        else Notifier.clearLocked(context, s.profile.pcId)
                    }
                }
            }
        }
        scope.launch {
            connections.state.collect { s ->
                if (s !is ConnState.Connected) { lockState.value = null; return@collect }
                // PC'de "açılışta telefondan giriş" hazır mı: çevrimdışıyken düğmeyi göstermek için hatırlanır.
                com.seroteknoloji.commandcenter.net.LogonSignIn.remember(context, s.profile.pcId,
                    com.seroteknoloji.commandcenter.net.LogonSignIn.CAP in s.caps && com.seroteknoloji.commandcenter.protocol.Scopes.UNLOCK in s.scopes)
            }
        }
    }

    companion object {
        @Volatile private var instance: AppGraph? = null
        fun get(context: Context): AppGraph = instance ?: synchronized(this) {
            instance ?: AppGraph(context.applicationContext).also { instance = it }
        }
    }
}
