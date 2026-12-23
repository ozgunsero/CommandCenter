package com.seroteknoloji.commandcenter.ui.widgets

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.BridgeConnection
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.AudioDeviceSet
import com.seroteknoloji.commandcenter.protocol.AudioSet
import com.seroteknoloji.commandcenter.protocol.AudioState
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.ErrorCodes
import com.seroteknoloji.commandcenter.protocol.MediaKey
import com.seroteknoloji.commandcenter.protocol.MediaStatus
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.ProtocolException
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.ui.components.DeviceButton
import com.seroteknoloji.commandcenter.ui.components.DevicePicker
import com.seroteknoloji.commandcenter.ui.components.TrackInfo
import com.seroteknoloji.commandcenter.ui.components.Transport
import com.seroteknoloji.commandcenter.ui.components.VolumeControl
import com.seroteknoloji.commandcenter.ui.components.deviceName
import com.seroteknoloji.commandcenter.ui.components.playerHint
import com.seroteknoloji.commandcenter.ui.components.playerLabel
import com.seroteknoloji.commandcenter.ui.components.spInDp
import com.seroteknoloji.commandcenter.ui.components.trackLines
import com.seroteknoloji.commandcenter.ui.components.volumeLabelSpace
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import kotlinx.coroutines.TimeoutCancellationException
import kotlinx.coroutines.delay

/** Medya ve ses. */
val MediaWidgets: List<WidgetDef> = listOf(
    WidgetDef("media", "Medya ve ses", "Çalan parça, oynatıcı düğmeleri, oynatıcı ve sistem sesi, çıkış aygıtı",
        BrandIconData.media, WidgetCategory.Media, CellSize(4, 3), scope = Scopes.MEDIA_CONTROL) { MediaPanel(MediaPart.entries) },
    WidgetDef("nowplaying", "Şu an çalan", "Çalan parça ve oynatıcı düğmeleri",
        BrandIconData.play, WidgetCategory.Media, CellSize(3, 2), scope = Scopes.MEDIA_CONTROL) { MediaPanel(NowPlayingParts) },
    WidgetDef("volume", "Ses", "Tek ses kaydırıcısı ve sessiz düğmesi",
        BrandIconData.volume, WidgetCategory.Media, CellSize(3, 2), scope = Scopes.MEDIA_CONTROL,
        options = listOf(WidgetOption("target", "Hangi ses", "system", listOf("system" to "Sistem sesi", "player" to "Oynatıcı sesi")))) { VolumeWidget() },
    WidgetDef("audiodevice", "Ses çıkışı", "Etkin çıkış aygıtı; dokununca liste",
        BrandIconData.speaker, WidgetCategory.Media, CellSize(3, 2), scope = Scopes.MEDIA_CONTROL) { AudioDeviceWidget() },
)

// ── PC'deki durum ──

/** [legacy]: eski PC sürümü (media.get yok); yalnızca sistem sesi bilinir. */
internal data class MediaView(val status: MediaStatus, val legacy: Boolean)

/** Eski sürüm sayılması için PC'nin "bu işlem yok" demesi gerekir; geçici bir hata yalnızca hatadır. */
internal suspend fun loadMedia(legacy: Boolean, media: suspend () -> MediaStatus, audio: suspend () -> AudioState): MediaView {
    if (!legacy) try { return MediaView(media(), false) } catch (e: ProtocolException) { if (e.code != ErrorCodes.UNSUPPORTED) throw e }
    return MediaView(MediaStatus(system = audio()), true)
}

private val AppGraph.mediaFeed: PcFeed<MediaView>
    get() = shared("media") { g ->
        var legacyConn: BridgeConnection? = null   // bağlantı değişince PC güncellenmiş olabilir: media.get yeniden denenir
        PcFeed(g, 2_000) { c ->
            loadMedia(c.conn === legacyConn,
                { answered { c.conn.request<Empty, MediaStatus>(Ops.MEDIA_GET, Empty) } },
                { answered { c.conn.request<Empty, AudioState>(Ops.AUDIO_GET, Empty) } },
            ).also { legacyConn = if (it.legacy) c.conn else null }
        }
    }

/** withTimeout'un istisnası bir iptal sayılır: çevrilmezse yoklama sessizce durur, eylemin hatası da gösterilmez. */
private suspend fun <T> answered(request: suspend () -> T): T =
    try { request() } catch (e: TimeoutCancellationException) { throw ProtocolException(ErrorCodes.UNAVAILABLE, "PC yanıt vermedi") }

private fun WidgetScope.press(key: String) = act {
    answered { graph.connections.call<MediaKey, Empty>(Ops.MEDIA_KEY, MediaKey(key)) }
    delay(400)   // oynatıcı yeni parçayı ve durumu Windows'a biraz gecikmeyle bildirir
    graph.mediaFeed.refresh()
}

private suspend fun AppGraph.setVolume(player: Boolean, volume: Int?, muted: Boolean?) {
    val body = AudioSet(volume, muted)
    if (player) mediaFeed.set(MediaView(answered { connections.call<AudioSet, MediaStatus>(Ops.MEDIA_VOLUME, body) }, false))
    else {
        val system = answered { connections.call<AudioSet, AudioState>(Ops.AUDIO_SET, body) }
        mediaFeed.state.value.value?.let { mediaFeed.set(it.copy(status = it.status.copy(system = system))) }
    }
}

private fun WidgetScope.setDevice(id: String) = act("Ses çıkışı değiştirildi") {
    graph.mediaFeed.set(MediaView(answered { graph.connections.call<AudioDeviceSet, MediaStatus>(Ops.AUDIO_DEVICE, AudioDeviceSet(id)) }, false))
}

private fun WidgetScope.noDevices(v: MediaView) =
    toast(if (v.legacy) "Çıkış aygıtını değiştirmek için PC'deki CommandCenter'ı güncelleyin" else "PC'de ses çıkış aygıtı bulunamadı")

// ── Boya göre parçalar ──

/** Önem sırasıyla: yer azaldıkça sondan başlayarak düşer. */
internal enum class MediaPart { Transport, SystemVolume, Track, VolumeLabel, Device, PlayerVolume, Details }

internal val NowPlayingParts = listOf(MediaPart.Transport, MediaPart.Track, MediaPart.Details)

private const val PadV = 4f

/** Yeterince geniş widget'ta parça, düğmelerin üstünde değil yanındadır. */
internal fun trackBeside(width: Float) = width >= 300

/** [parts] içinden bu boydaki (dp) widget'a sığanlar. [sp]: bir sp'nin dp karşılığı (yazı tipi ölçeği). */
internal fun mediaParts(parts: List<MediaPart>, width: Float, height: Float, sp: Float): Set<MediaPart> {
    val beside = trackBeside(width)
    var left = height - 2 * PadV
    return parts.takeWhile { part ->
        left -= when (part) {
            MediaPart.Transport -> 56f
            MediaPart.SystemVolume, MediaPart.Device -> 48f
            MediaPart.VolumeLabel -> volumeLabelSpace(sp)
            MediaPart.PlayerVolume -> 48 + volumeLabelSpace(sp)
            MediaPart.Track -> if (beside) 0f else 16 * sp
            // Alt satırla birlikte başlık da büyür: 16 → 20 + 16 sp.
            MediaPart.Details -> if (beside) (36 * sp - 56).coerceAtLeast(0f) else 20 * sp
        }
        left >= 0
    }.toSet()
}

/** Kaydırıcıya en az 96 dp kalıyorsa − / + düğmeleri de sığar. */
private fun stepsFit(width: Dp) = width >= (3 * 48 + 96).dp

// ── Widget'lar ──

/** Son bilinen durumu çizer; ilk yanıt gelene kadar neyin beklendiğini ya da hatayı söyler. */
@Composable
private fun WidgetScope.WithMedia(content: @Composable (MediaView) -> Unit) {
    val s = graph.mediaFeed.observe()
    val v = s.value
    if (v != null) content(v) else WidgetMessage(def.icon, def.title, s.error ?: "PC'den bilgi bekleniyor…")
}

@Composable
private fun WidgetScope.MediaPanel(wanted: List<MediaPart>) = WithMedia { v ->
    WidgetCard(padding = 0.dp) {
        BoxWithConstraints(Modifier.fillMaxSize()) {
            val parts = mediaParts(wanted, maxWidth.value, maxHeight.value, spInDp())
            val padH = if (maxWidth < 200.dp) 4.dp else 8.dp   // en dar boyda üç düğme (152 dp) sığsın
            val steps = stepsFit(maxWidth - padH * 2)
            val beside = trackBeside(maxWidth.value)
            Column(Modifier.fillMaxSize().padding(horizontal = padH, vertical = PadV.dp), Arrangement.SpaceEvenly, Alignment.CenterHorizontally) {
                val (title, details) = trackLines(v.status, v.legacy)
                val shownDetails = details.takeIf { MediaPart.Details in parts }
                val playing = v.status.now?.status == "playing"
                if (beside) Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                    TrackInfo(title, shownDetails, TextAlign.Start, Modifier.weight(1f).padding(horizontal = 12.dp))
                    Transport(playing, { press(it) }, Modifier.width(168.dp))
                } else {
                    if (MediaPart.Track in parts) TrackInfo(title, shownDetails, TextAlign.Center, Modifier.padding(horizontal = 8.dp))
                    if (MediaPart.Transport in parts) Transport(playing, { press(it) })
                }
                if (MediaPart.PlayerVolume in parts) PlayerVolume(v, steps)
                if (MediaPart.SystemVolume in parts) SystemVolume(v, MediaPart.VolumeLabel in parts, steps)
                if (MediaPart.Device in parts) DeviceButton(v.status, { setDevice(it) }, { noDevices(v) })
            }
        }
    }
}

@Composable
private fun WidgetScope.SystemVolume(v: MediaView, labelled: Boolean, steps: Boolean) =
    VolumeControl("Sistem sesi", v.status.system.volume, v.status.system.muted, { vol, mute -> graph.setVolume(false, vol, mute) },
        labelled = labelled, steps = steps, onError = this::toast)

/** Oynatıcının sesi ayarlanamıyorsa ölü bir kaydırıcı yerine aynı yerde nedeni yazar; altındakiler kaymaz. */
@Composable
private fun WidgetScope.PlayerVolume(v: MediaView, steps: Boolean) {
    val p = v.status.player
    if (p != null) VolumeControl(playerLabel(v.status), p.volume, p.muted, { vol, mute -> graph.setVolume(true, vol, mute) }, steps = steps, onError = this::toast)
    else Column(Modifier.fillMaxWidth().height((48 + volumeLabelSpace(spInDp())).dp).padding(horizontal = 12.dp), Arrangement.Center) {
        val cs = MaterialTheme.colorScheme
        Text(playerLabel(v.status), style = MaterialTheme.typography.labelMedium, color = cs.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
        Text(playerHint(v.status, v.legacy).orEmpty(), style = MaterialTheme.typography.bodySmall, color = cs.onSurfaceVariant,
            maxLines = 2, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
    }
}

@Composable
private fun WidgetScope.VolumeWidget() = WithMedia { v ->
    val player = option("target") == "player"
    val hint = if (player) playerHint(v.status, v.legacy) else null
    if (hint != null) WidgetMessage(def.icon, playerLabel(v.status), hint)
    else WidgetCard(padding = 0.dp) {
        BoxWithConstraints(Modifier.fillMaxSize().padding(horizontal = 8.dp), contentAlignment = Alignment.Center) {
            val steps = stepsFit(maxWidth)
            if (player) PlayerVolume(v, steps) else SystemVolume(v, labelled = true, steps = steps)
        }
    }
}

@Composable
private fun WidgetScope.AudioDeviceWidget() = WithMedia { v ->
    WidgetCard(padding = 0.dp) {
        DevicePicker(v.status.devices, { setDevice(it) }, { noDevices(v) }, Modifier.fillMaxSize()) {
            Column(Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 8.dp), Arrangement.spacedBy(4.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    BrandIcon(def.icon, size = 18.dp)
                    Text(def.title, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.weight(1f).padding(start = 8.dp))
                    Icon(Icons.Filled.ArrowDropDown, contentDescription = null, tint = MaterialTheme.colorScheme.onSurfaceVariant)
                }
                Text(deviceName(v.status), style = MaterialTheme.typography.bodyMedium, maxLines = 2, overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f, fill = false))
            }
        }
    }
}
