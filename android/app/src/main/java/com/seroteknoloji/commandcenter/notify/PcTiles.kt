package com.seroteknoloji.commandcenter.notify

import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import android.widget.Toast
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.MediaKey
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.PowerAction
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch

/** Kutucuk işleri uygulama ömrü boyunca sürer (kutucuk hizmeti panel kapanınca bağlantıdan kopar). */
private val tileScope = CoroutineScope(SupervisorJob() + Dispatchers.Main)

/** Bağlantıyı kısa süre tutar, [block]'u çalıştırır. Başarıda null, aksi halde kullanıcıya gösterilecek hata. */
internal suspend fun runOnPc(graph: AppGraph, connectTimeoutMs: Long, block: suspend AppGraph.() -> Unit): String? =
    graph.connections.hold {
        if (graph.connections.awaitConnected(connectTimeoutMs) == null) "PC'ye bağlanılamadı"
        else runCatching { graph.block() }.fold({ null }, { "PC'ye ulaşılamadı: ${it.message ?: "bilinmeyen hata"}" })
    }

/**
 * Hızlı Ayarlar kutucuğu: kısa süre bağlantı kurar, tek bir isteği gönderir, sonucu toast ile bildirir.
 * Kilit ekranında çalışmaz (PC'ye komut göndermek için telefonun açık olması gerekir).
 */
abstract class PcActionTile : TileService() {
    protected abstract val label: String
    protected abstract val doneText: String?
    protected abstract suspend fun AppGraph.run()

    override fun onStartListening() {
        qsTile?.apply { state = Tile.STATE_INACTIVE; this.label = this@PcActionTile.label; updateTile() }
    }

    override fun onClick() {
        if (isLocked) { unlockAndRun { onClick() }; return }
        val app = applicationContext
        val graph = AppGraph.get(app)
        qsTile?.apply { state = Tile.STATE_ACTIVE; updateTile() }
        tileScope.launch {
            val msg = runOnPc(graph, 10_000) { run() } ?: doneText
            msg?.let { Toast.makeText(app, it, Toast.LENGTH_SHORT).show() }
            qsTile?.apply { state = Tile.STATE_INACTIVE; updateTile() }
        }
    }
}

class PlayPauseTile : PcActionTile() {
    override val label = "PC: Oynat/Duraklat"
    override val doneText: String? = null
    override suspend fun AppGraph.run() { connections.call<MediaKey, Empty>(Ops.MEDIA_KEY, MediaKey("play_pause")) }
}

class LockPcTile : PcActionTile() {
    override val label = "PC'yi kilitle"
    override val doneText = "PC kilitlendi"
    override suspend fun AppGraph.run() { connections.call<PowerAction, Empty>(Ops.POWER_ACTION, PowerAction("lock", confirm = true)) }
}
