package com.seroteknoloji.commandcenter.ui.components

import android.animation.ValueAnimator
import android.os.SystemClock
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.basicMarquee
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Check
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.SliderState
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.seroteknoloji.commandcenter.protocol.AudioDevice
import com.seroteknoloji.commandcenter.protocol.MediaStatus
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlin.math.roundToInt

private const val VolumeStep = 5
/** Gönderilen sesin PC'de oturması için, gelen değerin beklediği süre. */
private const val VolumeHoldMs = 1500L

/** Eski Kontrol sekmesinin kartı; o ekranla birlikte silinecek. Widget'lar aşağıdaki parçaları kullanır. */
@Composable
fun MediaCard(
    status: MediaStatus,
    legacy: Boolean,
    onKey: (String) -> Unit,
    onPlayerVolume: suspend (volume: Int?, muted: Boolean?) -> Unit,
    onSystemVolume: suspend (volume: Int?, muted: Boolean?) -> Unit,
    onDevice: (String) -> Unit,
    modifier: Modifier = Modifier,
) {
    val cs = MaterialTheme.colorScheme
    Surface(modifier.fillMaxWidth(), shape = RoundedCornerShape(28.dp), color = cs.surfaceContainer, border = BorderStroke(1.dp, cs.outlineVariant)) {
        Column(Modifier.padding(16.dp), Arrangement.spacedBy(8.dp), Alignment.CenterHorizontally) {
            val (title, details) = trackLines(status, legacy)
            TrackInfo(title, details, TextAlign.Center)
            Transport(status.now?.status == "playing", onKey)
            val hint = playerHint(status, legacy)
            if (hint != null) Text(hint, style = MaterialTheme.typography.bodySmall, color = cs.onSurfaceVariant)
            else VolumeControl(playerLabel(status), status.player?.volume ?: 0, status.player?.muted ?: false, onPlayerVolume)
            VolumeControl("Sistem sesi", status.system.volume, status.system.muted, onSystemVolume)
            if (!legacy) DeviceButton(status, onDevice, onEmpty = {})
        }
    }
}

// ── Metinler ──

/** Parça satırı ve alt satırı (oynatıcı · durum). */
internal fun trackLines(status: MediaStatus, legacy: Boolean): Pair<String, String> {
    if (legacy) return "PC medya tuşları" to "Parça bilgisi için PC'yi güncelleyin"
    val now = status.now ?: return "Şu an çalan bir şey yok" to "PC'de bir oynatıcı başlatın"
    val title = if (now.title != null && now.artist != null) "${now.title} — ${now.artist}" else now.title ?: now.artist ?: now.app ?: "Bilinmeyen parça"
    val state = when (now.status) { "playing" -> "Çalıyor"; "paused" -> "Duraklatıldı"; else -> "Durduruldu" }
    return title to listOfNotNull(now.app, state).joinToString(" · ")
}

/** Oynatıcının kendi sesi ayarlanamıyorsa nedeni; ayarlanabiliyorsa null. */
internal fun playerHint(status: MediaStatus, legacy: Boolean): String? = when {
    legacy -> "PC'deki CommandCenter'ı güncelleyin."
    status.player != null -> null
    status.now == null -> "Bir şey çalarken ayarlanır."
    else -> "Bu oynatıcıda ayrı ayarlanamıyor."
}

internal fun playerLabel(status: MediaStatus): String = (status.player?.app ?: status.now?.app)?.let { "$it sesi" } ?: "Oynatıcı sesi"

internal fun deviceName(status: MediaStatus): String =
    status.devices.firstOrNull { it.isDefault }?.name ?: status.system.deviceName ?: "Aygıt bilinmiyor"

// ── Parçalar ──

/** Şu an çalan. [details] verilmezse tek ve daha alçak satırdır (dar yer). */
@Composable
fun TrackInfo(title: String, details: String?, align: TextAlign, modifier: Modifier = Modifier) {
    val type = MaterialTheme.typography
    // basicMarquee sistemin "animasyonları kaldır" ayarına kendiliğinden uymaz; kapalıyken başlık "…" ile kesilir.
    val marquee = remember { ValueAnimator.areAnimatorsEnabled() }
    Column(modifier.semantics(mergeDescendants = true) {}) {
        // Uzun başlıklar kayan yazı olur; kısa olanlar sabit durur.
        Text(title, style = if (details != null) type.titleMedium.copy(lineHeight = 20.sp) else type.titleSmall.copy(lineHeight = 16.sp),
            textAlign = align, maxLines = 1, overflow = TextOverflow.Ellipsis,
            modifier = Modifier.fillMaxWidth().then(
                if (marquee) Modifier.basicMarquee(iterations = Int.MAX_VALUE, initialDelayMillis = 1500, repeatDelayMillis = 1500) else Modifier))
        if (details != null) Text(details, style = type.bodySmall.copy(lineHeight = 16.sp), color = MaterialTheme.colorScheme.onSurfaceVariant,
            textAlign = align, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.fillMaxWidth())
    }
}

/** Önceki · oynat/duraklat · sonraki. En az 152 dp ister; düğme aralığı verilen ene göre açılır. */
@Composable
fun Transport(playing: Boolean, onKey: (String) -> Unit, modifier: Modifier = Modifier) {
    Row(modifier.widthIn(max = 232.dp).fillMaxWidth(), Arrangement.SpaceEvenly, Alignment.CenterVertically) {
        GlyphButton(BrandIconData.prev, "Önceki parça") { onKey("prev") }
        val label = if (playing) "Duraklat" else "Oynat"
        FilledIconButton(onClick = { onKey("play_pause") }, modifier = Modifier.size(56.dp).semantics { contentDescription = label }) {
            BrandIcon(if (playing) BrandIconData.pause else BrandIconData.play, size = 24.dp, tint = MaterialTheme.colorScheme.onPrimary)
        }
        GlyphButton(BrandIconData.next, "Sonraki parça") { onKey("next") }
    }
}

/** Dolgusuz ikon düğmesi: 48 dp dokunma alanı, 22 dp ikon; yan yana gelince aradaki boşluğu ikonun çevresi verir. */
@Composable
private fun GlyphButton(icon: BrandIconDef, label: String, modifier: Modifier = Modifier, onClick: () -> Unit) {
    IconButton(onClick = onClick, modifier = modifier.size(48.dp).semantics { contentDescription = label }) { BrandIcon(icon, size = 22.dp) }
}

/** Etiket ikonlara ve kaydırıcı düğmesine değmesin diye ses satırına eklenen boy (dp). [sp]: bir sp'nin dp karşılığı. */
internal fun volumeLabelSpace(sp: Float): Float = (16 * sp - 13).coerceAtLeast(8f)

/** Bir sp'nin şu anki yazı tipi ölçeğinde kaç dp olduğu. */
@Composable
internal fun spInDp(): Float = with(LocalDensity.current) { 16.sp.toDp().value / 16 }

/**
 * Ses satırı: [−] kaydırıcı [+] [sessiz]; [labelled] ise etiket ve değer satırın üstünde, değilse değer kaydırıcının yanındadır.
 * [steps] dar yerde kapatılır; kaydırıcının herhangi bir yerine dokunmak da sesi ayarlar.
 */
@Composable
fun VolumeControl(
    label: String, value: Int, muted: Boolean, onChange: suspend (volume: Int?, muted: Boolean?) -> Unit,
    modifier: Modifier = Modifier, labelled: Boolean = true, steps: Boolean = true, onError: (String) -> Unit = {},
) {
    val cs = MaterialTheme.colorScheme
    val brand = LocalStatus.current
    val scope = rememberCoroutineScope()
    var local by remember { mutableFloatStateOf(value.toFloat()) }
    var dragging by remember { mutableStateOf(false) }
    var sending by remember { mutableIntStateOf(0) }
    var lastSent by remember { mutableLongStateOf(0L) }
    var holdUntil by remember { mutableLongStateOf(0L) }
    // PC'den gelen değer, sürüklerken ya da az önce değiştirilmişken yerel değerin üstüne yazmaz; süre dolunca PC'deki gösterilir.
    LaunchedEffect(value, dragging, sending) {
        if (dragging || sending > 0) return@LaunchedEffect
        delay(holdUntil - SystemClock.uptimeMillis())
        local = value.toFloat()
    }

    fun send(volume: Int?, mute: Boolean?, report: Boolean = true) {
        sending++
        scope.launch {
            val r = runCatching { onChange(volume, mute) }
            holdUntil = if (r.isSuccess) SystemClock.uptimeMillis() + VolumeHoldMs else 0
            sending--
            r.onFailure { if (report && it !is CancellationException) onError(it.message ?: "İşlem başarısız") }
        }
    }
    fun step(delta: Int) { val v = (local.roundToInt() + delta).coerceIn(0, 100); local = v.toFloat(); send(v, null) }

    val number = "${local.roundToInt()}"
    val numberStyle = MaterialTheme.typography.titleSmall.merge(NumberStyle).copy(lineHeight = 16.sp)
    Box(modifier.fillMaxWidth().height((48 + if (labelled) volumeLabelSpace(spInDp()) else 0f).dp)) {
        Row(Modifier.align(Alignment.BottomCenter), verticalAlignment = Alignment.CenterVertically) {
            if (steps) GlyphButton(BrandIconData.volumeDown, "$label: kıs") { step(-VolumeStep) }
            val sliderState = remember { SliderState(local, 0, 0f..100f) }
            sliderState.value = local
            Slider(
                state = sliderState,
                onValueChange = {
                    dragging = true; local = it
                    val now = SystemClock.uptimeMillis()
                    // Ara değerlerin hatası bildirilmez; bırakınca giden son değer bildirir.
                    if (now - lastSent >= 120) { lastSent = now; send(it.roundToInt(), null, report = false) }
                },
                onValueChangeFinished = { dragging = false; send(local.roundToInt(), null) },
                thumb = { _: SliderState ->
                    Box(Modifier.size(22.dp).clip(CircleShape).background(brand.brandAccent).border(3.dp, brand.brandPrimary, CircleShape))
                },
                track = { st: SliderState ->
                    SliderDefaults.Track(
                        sliderState = st, modifier = Modifier.height(6.dp),
                        colors = SliderDefaults.colors(activeTrackColor = brand.brandPrimary, inactiveTrackColor = cs.surfaceContainerHighest),
                        drawStopIndicator = null, thumbTrackGapSize = 0.dp,
                    )
                },
                modifier = Modifier.weight(1f).height(48.dp).padding(horizontal = 4.dp).semantics { contentDescription = label },
            )
            if (steps) GlyphButton(BrandIconData.volumeUp, "$label: aç") { step(VolumeStep) }
            // Kaydırıcı adını ve değerini zaten okutur; yazılar ikinci kez okunmasın.
            if (!labelled) Text(number, style = numberStyle, maxLines = 1, textAlign = TextAlign.End, modifier = Modifier.widthIn(min = 28.dp).clearAndSetSemantics {})
            GlyphButton(if (muted) BrandIconData.volumeMute else BrandIconData.volume, if (muted) "$label: sesi aç" else "$label: sessize al",
                Modifier.semantics { stateDescription = if (muted) "Sessiz" else "Açık" }) { send(null, !muted) }
        }
        // Etiket bütün satırın üstündedir: dar widget'ta yalnız kaydırıcının üstüne sığmaz. İkonlar kendi alanlarının ortasında, altında kalır.
        if (labelled) Row(Modifier.fillMaxWidth().padding(horizontal = 12.dp).clearAndSetSemantics {}) {
            Text(label, style = MaterialTheme.typography.labelMedium, color = cs.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f).padding(end = 8.dp))
            Text(number, style = numberStyle, maxLines = 1)
        }
    }
}

/** Dokununca çıkış aygıtlarını listeler; görünümü [content] verir. Aygıt listesi yoksa [onEmpty] nedenini söyler. */
@Composable
fun DevicePicker(devices: List<AudioDevice>, onDevice: (String) -> Unit, onEmpty: () -> Unit, modifier: Modifier = Modifier, content: @Composable () -> Unit) {
    val cs = MaterialTheme.colorScheme
    var open by remember { mutableStateOf(false) }
    Box(
        modifier.clickable(role = Role.Button, onClickLabel = "Çıkış aygıtını değiştir") { if (devices.isEmpty()) onEmpty() else open = true },
        contentAlignment = Alignment.Center,
    ) {
        content()
        DropdownMenu(expanded = open, onDismissRequest = { open = false }, shape = RoundedCornerShape(16.dp)) {
            devices.forEach { d ->
                DropdownMenuItem(
                    text = { Text(d.name, maxLines = 2, overflow = TextOverflow.Ellipsis) },
                    leadingIcon = { BrandIcon(BrandIconData.speaker, size = 20.dp, tint = if (d.isDefault) null else cs.onSurfaceVariant) },
                    trailingIcon = if (d.isDefault) ({ Icon(Icons.Filled.Check, contentDescription = "Etkin", tint = cs.primary) }) else null,
                    onClick = { open = false; if (!d.isDefault) onDevice(d.id) },
                )
            }
        }
    }
}

/** Etkin çıkış aygıtını gösteren 48 dp'lik tek satır düğme. */
@Composable
fun DeviceButton(status: MediaStatus, onDevice: (String) -> Unit, onEmpty: () -> Unit, modifier: Modifier = Modifier) {
    val cs = MaterialTheme.colorScheme
    val shape = RoundedCornerShape(12.dp)
    val name = deviceName(status)
    DevicePicker(status.devices, onDevice, onEmpty, modifier.fillMaxWidth().height(48.dp).clip(shape).border(1.dp, cs.outline, shape)) {
        Row(Modifier.fillMaxWidth().padding(horizontal = 12.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
            BrandIcon(BrandIconData.speaker, size = 20.dp)
            Text(name, style = MaterialTheme.typography.bodyMedium, maxLines = 1, overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f).semantics { contentDescription = "Çıkış aygıtı: $name" })
            Icon(Icons.Filled.ArrowDropDown, contentDescription = null, tint = cs.onSurfaceVariant)
        }
    }
}
