package com.seroteknoloji.commandcenter.ui.components

import android.os.SystemClock
import androidx.compose.foundation.background
import androidx.compose.foundation.basicMarquee
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Check
import androidx.compose.foundation.layout.heightIn
import androidx.compose.material3.HorizontalDivider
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
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.protocol.MediaStatus
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import kotlinx.coroutines.launch
import kotlin.math.roundToInt

private val MediaShape = RoundedCornerShape(28.dp)
private const val VolumeStep = 5

/**
 * Medya ve ses kartı: şu an çalan (kayan yazı), oynatıcı düğmeleri, oynatıcının kendi sesi;
 * altında PC'nin ses çıkış aygıtı ve sistem sesi. [legacy] eski PC sürümleri içindir (yalnızca sistem sesi).
 */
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
    Surface(modifier.fillMaxWidth(), shape = MediaShape, color = cs.surfaceContainer,
        border = androidx.compose.foundation.BorderStroke(1.dp, cs.outlineVariant)) {
        Column(Modifier.padding(horizontal = 16.dp, vertical = 14.dp)) {
            if (!legacy) NowPlayingHeader(status)
            Transport(playing = status.now?.status == "playing", onKey = onKey,
                modifier = Modifier.padding(top = if (legacy) 0.dp else 10.dp))

            if (!legacy) {
                val p = status.player
                val app = p?.app ?: status.now?.app
                VolumeBlock(
                    label = if (app != null) "$app sesi" else "Oynatıcı sesi",
                    value = p?.volume ?: 0, muted = p?.muted ?: false, enabled = p != null,
                    hint = when {
                        status.now == null -> "Şu an çalan bir oynatıcı yok."
                        p == null -> "Bu oynatıcının sesi ayrı ayarlanamıyor; aşağıdaki sistem sesini kullanın."
                        else -> null
                    },
                    onChange = onPlayerVolume,
                    modifier = Modifier.padding(top = 10.dp),
                )
                HorizontalDivider(Modifier.padding(vertical = 12.dp), color = cs.outlineVariant)
                Text("PC ses çıkışı", style = MaterialTheme.typography.labelLarge, color = cs.onSurfaceVariant)
                if (status.devices.isNotEmpty()) DevicePicker(status, onDevice, Modifier.padding(top = 8.dp))
            }
            VolumeBlock(
                label = "Sistem sesi", value = status.system.volume, muted = status.system.muted, enabled = true,
                hint = if (legacy) status.system.deviceName else null,
                onChange = onSystemVolume, modifier = Modifier.padding(top = if (legacy) 10.dp else 6.dp),
            )
        }
    }
}

@Composable
private fun NowPlayingHeader(status: MediaStatus) {
    val cs = MaterialTheme.colorScheme
    val now = status.now
    val title = when {
        now == null -> "Şu an çalan bir şey yok"
        now.title != null && now.artist != null -> "${now.title} — ${now.artist}"
        else -> now.title ?: now.artist ?: (now.app ?: "Bilinmeyen parça")
    }
    val state = when (now?.status) { "playing" -> "Çalıyor"; "paused" -> "Duraklatıldı"; null -> null; else -> "Durduruldu" }
    Row(verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(40.dp).clip(CircleShape).background(cs.surfaceContainerHighest), contentAlignment = Alignment.Center) {
            BrandIcon(BrandIconData.media, size = 20.dp)
        }
        Column(Modifier.weight(1f).padding(start = 12.dp)) {
            // Uzun başlıklar kayan yazı olur; kısa olanlar sabit durur.
            Text(title, style = MaterialTheme.typography.titleMedium, maxLines = 1,
                modifier = Modifier.fillMaxWidth().basicMarquee(iterations = Int.MAX_VALUE, initialDelayMillis = 1500, repeatDelayMillis = 1500))
            Text(listOfNotNull(now?.app, state).joinToString(" · ").ifEmpty { "PC'de bir oynatıcı başlatın" },
                style = MaterialTheme.typography.bodySmall, color = cs.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
    }
}

@Composable
private fun Transport(playing: Boolean, onKey: (String) -> Unit, modifier: Modifier = Modifier) {
    val cs = MaterialTheme.colorScheme
    Row(modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(20.dp, Alignment.CenterHorizontally), verticalAlignment = Alignment.CenterVertically) {
        RoundButton(BrandIconData.prev, "Önceki parça", 48, cs.surfaceContainerHighest, null) { onKey("prev") }
        RoundButton(if (playing) BrandIconData.pause else BrandIconData.play, if (playing) "Duraklat" else "Oynat",
            56, cs.primary, cs.onPrimary) { onKey("play_pause") }
        RoundButton(BrandIconData.next, "Sonraki parça", 48, cs.surfaceContainerHighest, null) { onKey("next") }
    }
}

@Composable
private fun RoundButton(icon: BrandIconDef, label: String, size: Int, bg: androidx.compose.ui.graphics.Color, tint: androidx.compose.ui.graphics.Color?, onClick: () -> Unit) {
    Box(
        Modifier.size(size.dp).clip(CircleShape).background(bg)
            .clickable(role = Role.Button, onClickLabel = label, onClick = onClick)
            .semantics { contentDescription = label },
        contentAlignment = Alignment.Center,
    ) { BrandIcon(icon, size = (size * 0.42f).dp, tint = tint) }
}

/** Etiket + değer + sessiz düğmesi; altında "hoparlör −" · kaydırıcı · "hoparlör +". */
@Composable
private fun VolumeBlock(
    label: String, value: Int, muted: Boolean, enabled: Boolean, hint: String?,
    onChange: suspend (Int?, Boolean?) -> Unit, modifier: Modifier = Modifier,
) {
    val cs = MaterialTheme.colorScheme
    val brand = LocalStatus.current
    val scope = rememberCoroutineScope()
    var local by remember { mutableFloatStateOf(value.toFloat()) }
    var dragging by remember { mutableStateOf(false) }
    var lastSent by remember { mutableLongStateOf(0L) }
    var holdUntil by remember { mutableLongStateOf(0L) }
    // PC'den gelen değer, sürüklerken ya da az önce değiştirilmişken yerel değerin üstüne yazmaz.
    LaunchedEffect(value) { if (!dragging && SystemClock.uptimeMillis() > holdUntil) local = value.toFloat() }

    fun send(v: Int) { holdUntil = SystemClock.uptimeMillis() + 1500; scope.launch { runCatching { onChange(v, null) } } }
    fun step(delta: Int) { val v = (local.roundToInt() + delta).coerceIn(0, 100); local = v.toFloat(); send(v) }

    Column(modifier) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(label, style = MaterialTheme.typography.labelLarge, color = cs.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
            Text(if (enabled) "${local.roundToInt()}" else "—", style = MaterialTheme.typography.titleSmall.merge(NumberStyle))
            IconButton(onClick = { scope.launch { runCatching { onChange(null, !muted) } } }, enabled = enabled,
                modifier = Modifier.semantics { stateDescription = if (muted) "Sessiz" else "Açık" }) {
                BrandIcon(if (muted) BrandIconData.volumeMute else BrandIconData.volume, size = 20.dp,
                    tint = if (!enabled) cs.onSurface.copy(alpha = 0.38f) else null)
                Box(Modifier.semantics { contentDescription = if (muted) "$label: sesi aç" else "$label: sessize al" })
            }
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            StepButton(BrandIconData.volumeDown, "$label: kıs", enabled) { step(-VolumeStep) }
            val sliderState = remember { SliderState(local, 0, 0f..100f) }
            sliderState.value = local
            Slider(
                state = sliderState, enabled = enabled,
                onValueChange = {
                    dragging = true; local = it
                    val now = SystemClock.uptimeMillis()
                    if (now - lastSent >= 120) { lastSent = now; send(it.roundToInt()) }
                },
                onValueChangeFinished = { dragging = false; send(local.roundToInt()) },
                thumb = { _: SliderState ->
                    Box(Modifier.size(22.dp).clip(CircleShape)
                        .background(if (enabled) brand.brandAccent else cs.onSurface.copy(alpha = 0.38f))
                        .border(3.dp, if (enabled) brand.brandPrimary else cs.surfaceContainer, CircleShape))
                },
                track = { st: SliderState ->
                    SliderDefaults.Track(
                        sliderState = st, modifier = Modifier.height(6.dp), enabled = enabled,
                        colors = SliderDefaults.colors(activeTrackColor = brand.brandPrimary, inactiveTrackColor = cs.surfaceContainerHighest),
                        drawStopIndicator = null, thumbTrackGapSize = 0.dp,
                    )
                },
                modifier = Modifier.weight(1f).padding(horizontal = 4.dp).semantics { contentDescription = label },
            )
            StepButton(BrandIconData.volumeUp, "$label: aç", enabled) { step(VolumeStep) }
        }
        hint?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = cs.onSurfaceVariant) }
    }
}

@Composable
private fun StepButton(icon: BrandIconDef, label: String, enabled: Boolean, onClick: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    Box(
        Modifier.size(44.dp).clip(CircleShape).background(cs.surfaceContainerHigh)
            .clickable(enabled = enabled, role = Role.Button, onClickLabel = label, onClick = onClick)
            .semantics { contentDescription = label },
        contentAlignment = Alignment.Center,
    ) { BrandIcon(icon, size = 22.dp, tint = if (enabled) null else cs.onSurface.copy(alpha = 0.38f)) }
}

@Composable
private fun DevicePicker(status: MediaStatus, onDevice: (String) -> Unit, modifier: Modifier = Modifier) {
    val cs = MaterialTheme.colorScheme
    var open by remember { mutableStateOf(false) }
    val current = status.devices.firstOrNull { it.isDefault } ?: status.devices.first()
    Box(modifier.fillMaxWidth()) {
        Row(
            Modifier.fillMaxWidth().heightIn(min = 52.dp).clip(RoundedCornerShape(16.dp))
                .border(1.dp, cs.outline, RoundedCornerShape(16.dp))
                .clickable(role = Role.Button, onClickLabel = "Çıkış aygıtını değiştir") { open = true }
                .padding(horizontal = 12.dp, vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            BrandIcon(BrandIconData.speaker, size = 22.dp)
            Column(Modifier.weight(1f).padding(start = 12.dp)) {
                Text("Çıkış aygıtı", style = MaterialTheme.typography.labelSmall, color = cs.onSurfaceVariant)
                Text(current.name, style = MaterialTheme.typography.bodyLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            Icon(Icons.Filled.ArrowDropDown, contentDescription = null, tint = cs.onSurfaceVariant)
        }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }, shape = RoundedCornerShape(16.dp)) {
            status.devices.forEach { d ->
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
