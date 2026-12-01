package com.seroteknoloji.commandcenter.ui.screens

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.VolumeOff
import androidx.compose.material.icons.automirrored.filled.VolumeUp
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Minimize
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.material.icons.filled.SkipPrevious
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Slider
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.net.HttpClients
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.AppInfo
import com.seroteknoloji.commandcenter.protocol.AppsLaunch
import com.seroteknoloji.commandcenter.protocol.AppsList
import com.seroteknoloji.commandcenter.protocol.AudioSet
import com.seroteknoloji.commandcenter.protocol.AudioState
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.LaunchResult
import com.seroteknoloji.commandcenter.protocol.MacroDone
import com.seroteknoloji.commandcenter.protocol.MacroInfo
import com.seroteknoloji.commandcenter.protocol.MacroProgress
import com.seroteknoloji.commandcenter.protocol.MacroRunStarted
import com.seroteknoloji.commandcenter.protocol.MacrosList
import com.seroteknoloji.commandcenter.protocol.MacrosRun
import com.seroteknoloji.commandcenter.protocol.MediaKey
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.PowerAction
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.protocol.WindowAction
import com.seroteknoloji.commandcenter.protocol.WindowFocus
import com.seroteknoloji.commandcenter.protocol.WindowInfo
import com.seroteknoloji.commandcenter.protocol.WindowsList
import com.seroteknoloji.commandcenter.ui.components.EmptyState
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.ListRow
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.Request
import java.util.concurrent.ConcurrentHashMap
import kotlin.math.roundToInt

private data class PowerChoice(val action: String, val label: String, val icon: BrandIconDef, val confirm: String?)

private val PowerChoices = listOf(
    PowerChoice("lock", "Kilitle", BrandIconData.lock, null),
    PowerChoice("sleep", "Uyku", BrandIconData.sleep, "PC uyku moduna geçsin mi? Açık işler kaybolmaz ama bağlantı kopar."),
    PowerChoice("restart", "Yeniden başlat", BrandIconData.restart, "PC 10 saniye sonra yeniden başlatılacak. Kaydedilmemiş işler kaybolabilir. PC'de 'shutdown /a' ile iptal edilebilir."),
    PowerChoice("shutdown", "Kapat", BrandIconData.power, "PC 10 saniye sonra kapatılacak. Kaydedilmemiş işler kaybolabilir."),
    PowerChoice("signout", "Oturumu kapat", BrandIconData.signout, "Windows oturumu hemen kapatılacak. Açık uygulamalar kapanır."),
)

@Composable
fun ControlTab(graph: AppGraph, state: ConnState, snackbar: SnackbarHostState) {
    val c = state as? ConnState.Connected
    if (c == null) { OfflineNotice(state, graph); return }
    val scope = rememberCoroutineScope()
    val scopes = c.scopes
    var reload by remember { mutableStateOf(0) }
    var apps by remember { mutableStateOf<List<AppInfo>?>(null) }
    var macros by remember { mutableStateOf<List<MacroInfo>?>(null) }
    var windows by remember { mutableStateOf<List<WindowInfo>?>(null) }
    var audio by remember { mutableStateOf<AudioState?>(null) }
    var confirm by remember { mutableStateOf<PowerChoice?>(null) }
    var closeWindow by remember { mutableStateOf<WindowInfo?>(null) }
    val running = remember { mutableStateMapOf<String, Float>() }   // macroId → ilerleme

    fun act(success: String? = null, block: suspend () -> Unit) = scope.launch {
        runCatching { block() }.onSuccess { success?.let { snackbar.showSnackbar(it) } }.onFailure { snackbar.showSnackbar(it.message ?: "İşlem başarısız") }
    }

    LaunchedEffect(c.conn, reload) {
        if (Scopes.APPS_LAUNCH in scopes) {
            runCatching { apps = graph.connections.call<Empty, AppsList>(Ops.APPS_LIST, Empty, 30_000).apps }
            runCatching { windows = graph.connections.call<Empty, WindowsList>(Ops.WINDOWS_LIST, Empty).windows }
        }
        if (Scopes.MACROS_RUN in scopes) runCatching { macros = graph.connections.call<Empty, MacrosList>(Ops.MACROS_LIST, Empty).macros }
        if (Scopes.MEDIA_CONTROL in scopes) runCatching { audio = graph.connections.call<Empty, AudioState>(Ops.AUDIO_GET, Empty) }
    }
    LaunchedEffect(c.conn) {
        graph.connections.events.collect { e ->
            when (e.op) {
                Ops.MACRO_PROGRESS -> runCatching { e.body<MacroProgress>() }
                Ops.MACRO_DONE -> runCatching { e.body<MacroDone>() }.onSuccess { d ->
                    running.clear()
                    snackbar.showSnackbar(if (d.ok) "Makro tamamlandı" else "Makro hata verdi: ${d.error}")
                }
            }
        }
    }

    val columns = when (widthLevel()) { 3 -> 4; 2 -> 3; else -> 2 }
    val full = GridItemSpan(columns)
    LazyVerticalGrid(GridCells.Fixed(columns), contentPadding = PaddingValues(16.dp), horizontalArrangement = GridSpacing, verticalArrangement = GridSpacing, modifier = Modifier.fillMaxSize()) {

        // ── Medya ve ses (tek elle erişim için en üstte) ──
        if (Scopes.MEDIA_CONTROL in scopes) {
            item(span = { full }) { SectionHeader("Medya ve ses") }
            item(span = { full }) {
                FlatCard {
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceEvenly, verticalAlignment = Alignment.CenterVertically) {
                        FilledTonalIconButton(onClick = { act { graph.connections.call<MediaKey, Empty>(Ops.MEDIA_KEY, MediaKey("prev")) } }, Modifier.size(56.dp)) {
                            Icon(Icons.Filled.SkipPrevious, "Önceki parça") }
                        Button(onClick = { act { graph.connections.call<MediaKey, Empty>(Ops.MEDIA_KEY, MediaKey("play_pause")) } }, Modifier.size(width = 88.dp, height = 56.dp),
                            contentPadding = PaddingValues(0.dp)) {
                            BrandIcon(BrandIconData.media, size = 26.dp, tint = MaterialTheme.colorScheme.onPrimary)
                            Box(Modifier.semantics { contentDescription = "Oynat veya duraklat" })
                        }
                        FilledTonalIconButton(onClick = { act { graph.connections.call<MediaKey, Empty>(Ops.MEDIA_KEY, MediaKey("next")) } }, Modifier.size(56.dp)) {
                            Icon(Icons.Filled.SkipNext, "Sonraki parça") }
                    }
                    audio?.let { a ->
                        var vol by remember(a.volume) { mutableFloatStateOf(a.volume.toFloat()) }
                        Row(Modifier.padding(top = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                            IconButton(onClick = { act { audio = graph.connections.call<AudioSet, AudioState>(Ops.AUDIO_SET, AudioSet(muted = !a.muted)) } },
                                modifier = Modifier.semantics { stateDescription = if (a.muted) "Sessiz" else "Açık" }) {
                                Icon(if (a.muted) Icons.AutoMirrored.Filled.VolumeOff else Icons.AutoMirrored.Filled.VolumeUp, if (a.muted) "Sesi aç" else "Sessize al")
                            }
                            Slider(value = vol, onValueChange = { vol = it }, valueRange = 0f..100f,
                                colors = androidx.compose.material3.SliderDefaults.colors(inactiveTrackColor = MaterialTheme.colorScheme.surfaceVariant),
                                modifier = Modifier.weight(1f)
                                .semantics { contentDescription = "Ses düzeyi" },
                                onValueChangeFinished = { act { audio = graph.connections.call<AudioSet, AudioState>(Ops.AUDIO_SET, AudioSet(volume = vol.roundToInt())) } })
                            Text("${vol.roundToInt()}", style = MaterialTheme.typography.titleMedium.merge(NumberStyle), modifier = Modifier.width(40.dp).padding(start = 8.dp))
                        }
                        a.deviceName?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1) }
                    }
                }
            }
        }

        // ── Makro kartları ──
        if (Scopes.MACROS_RUN in scopes) {
            item(span = { full }) { SectionHeader("Makrolar") }
            val list = macros
            if (list.isNullOrEmpty()) item(span = { full }) {
                Text(if (list == null) "Yükleniyor…" else "PC'de makro tanımlanmamış. PC'de Uygulamalar ve makrolar → Yeni makro.",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            }
            else list.forEach { m ->
                item(key = "m-${m.macroId}") {
                    MacroCard(m, running[m.macroId]) {
                        act {
                            running[m.macroId] = 0f
                            graph.connections.call<MacrosRun, MacroRunStarted>(Ops.MACROS_RUN, MacrosRun(m.macroId))
                        }
                    }
                }
            }
        }

        // ── Uygulamalar ──
        if (Scopes.APPS_LAUNCH in scopes) {
            item(span = { full }) {
                SectionHeader("Uygulamalar") {
                    IconButton(onClick = { reload++ }) { Icon(Icons.Filled.Refresh, "Listeyi yenile") }
                }
            }
            val list = apps
            if (list == null) item(span = { full }) { LinearProgressIndicator(Modifier.fillMaxWidth()) }
            else if (list.isEmpty()) item(span = { full }) { EmptyState(BrandIconData.apps, "Uygulama yok", "PC'de Uygulamalar ve makrolar → Uygulama ekle.") }
            else list.take(if (columns == 2) 40 else 80).forEach { a ->
                item(key = "a-${a.appId}") {
                    AppTile(graph, c, a) { act("${a.name} açılıyor") { graph.connections.call<AppsLaunch, LaunchResult>(Ops.APPS_LAUNCH, AppsLaunch(a.appId)) } }
                }
            }

            item(span = { full }) { SectionHeader("Açık pencereler") }
            item(span = { full }) {
                FlatCard {
                    val w = windows.orEmpty()
                    if (w.isEmpty()) Text("Pencere yok", style = MaterialTheme.typography.bodySmall)
                    w.take(15).forEachIndexed { i, win ->
                        if (i > 0) HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant)
                        ListRow(BrandIconData.window, win.title, if (win.minimized) "Simge durumunda" else null,
                            Modifier.heightIn(min = 56.dp)) {
                            Row {
                                TextButton(onClick = { act { graph.connections.call<WindowFocus, Empty>(Ops.WINDOWS_FOCUS, WindowFocus(win.hwnd)) } }) { Text("Öne getir") }
                                IconButton(onClick = { act { graph.connections.call<WindowAction, Empty>(Ops.WINDOWS_ACTION, WindowAction(win.hwnd, "minimize")) } }) {
                                    Icon(Icons.Filled.Minimize, "Küçült") }
                                IconButton(onClick = { closeWindow = win }) { Icon(Icons.Filled.Close, "Kapat") }
                            }
                        }
                    }
                }
            }
        }

        // ── Güç ──
        item(span = { full }) { SectionHeader("Güç") }
        if (Scopes.POWER_CONTROL in scopes) {
            PowerChoices.forEach { p ->
                item(key = "p-${p.action}") {
                    OutlinedButton(onClick = { if (p.confirm == null) act("PC kilitlendi") { power(graph, p.action) } else confirm = p },
                        modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp), shape = RoundedCornerShape(8.dp)) {
                        BrandIcon(p.icon, size = 20.dp); Spacer(Modifier.width(8.dp)); Text(p.label, maxLines = 1)
                    }
                }
            }
        } else item(span = { full }) {
            Text("Güç komutları bu cihaz için kapalı. PC'de Cihazlar → İzinler'den açılabilir.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
    }

    confirm?.let { p ->
        AlertDialog(
            onDismissRequest = { confirm = null },
            icon = { BrandIcon(p.icon, size = 28.dp) },
            title = { Text("${p.label}?") },
            text = { Text(p.confirm!!) },
            confirmButton = {
                Button(onClick = { confirm = null; act("${p.label} komutu gönderildi") { power(graph, p.action) } },
                    colors = ButtonDefaults.buttonColors(containerColor = LocalStatus.current.warn)) { Text(p.label) }
            },
            dismissButton = { TextButton(onClick = { confirm = null }) { Text("Vazgeç") } },
        )
    }
    closeWindow?.let { w ->
        AlertDialog(
            onDismissRequest = { closeWindow = null },
            title = { Text("Pencere kapatılsın mı?") },
            text = { Text("“${w.title}” kapatılacak. Uygulama kaydetmek isteyip istemediğinizi PC'de sorabilir.") },
            confirmButton = { Button(onClick = { closeWindow = null; act { graph.connections.call<WindowAction, Empty>(Ops.WINDOWS_ACTION, WindowAction(w.hwnd, "close")); reload++ } }) { Text("Kapat") } },
            dismissButton = { TextButton(onClick = { closeWindow = null }) { Text("Vazgeç") } },
        )
    }
}

private suspend fun power(graph: AppGraph, action: String) {
    graph.connections.call<PowerAction, Empty>(Ops.POWER_ACTION, PowerAction(action, confirm = true, delayS = if (action in setOf("restart", "shutdown")) 10 else null))
}

@Composable
private fun MacroCard(m: MacroInfo, progress: Float?, onRun: () -> Unit) {
    val s = LocalStatus.current
    val stripe = s.forRole(m.colorRole)
    FlatCard(Modifier.fillMaxWidth().semantics { contentDescription = "Makro ${m.name}, ${m.stepCount} adım. Çalıştır" }, onClick = onRun) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(width = 4.dp, height = 28.dp).clip(RoundedCornerShape(2.dp)).background(stripe))
            Spacer(Modifier.width(10.dp))
            BrandIcon(BrandIconData.macro, size = 20.dp)
        }
        Text(m.name, style = MaterialTheme.typography.titleSmall, modifier = Modifier.padding(top = 10.dp), maxLines = 2, overflow = TextOverflow.Ellipsis)
        Text("${m.stepCount} adım" + if (m.hasCommandSteps) " · komut içerir" else "", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        if (progress != null) LinearProgressIndicator(Modifier.fillMaxWidth().padding(top = 8.dp))
    }
}

private val iconCache = ConcurrentHashMap<String, ImageBitmap>()

@Composable
private fun AppTile(graph: AppGraph, c: ConnState.Connected, a: AppInfo, onLaunch: () -> Unit) {
    val icon by produceState<ImageBitmap?>(iconCache[a.iconUrl ?: ""], a.iconUrl) {
        val url = a.iconUrl ?: return@produceState
        iconCache[url]?.let { value = it; return@produceState }
        value = withContext(Dispatchers.IO) {
            runCatching {
                val req = Request.Builder().url(c.conn.endpoint.baseUrl + url).header("Authorization", "Bearer ${c.conn.session?.sessionToken}").build()
                HttpClients.pinned(c.conn.endpoint.certFp).newCall(req).execute().use { r ->
                    if (!r.isSuccessful) null else android.graphics.BitmapFactory.decodeStream(r.body.byteStream())?.asImageBitmap()
                }
            }.getOrNull()
        }?.also { iconCache[url] = it }
    }
    FlatCard(Modifier.fillMaxWidth().semantics { contentDescription = "${a.name} uygulamasını aç" + if (a.running) ", çalışıyor" else "" }, onClick = onLaunch) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            val bmp = icon
            if (bmp != null) Image(bmp, null, Modifier.size(28.dp)) else BrandIcon(if (a.kind == "url") BrandIconData.globe else BrandIconData.apps, size = 24.dp)
            Spacer(Modifier.weight(1f))
            if (a.running) Box(Modifier.size(8.dp).clip(RoundedCornerShape(4.dp)).background(LocalStatus.current.ok))
        }
        Text(a.name, style = MaterialTheme.typography.bodyMedium, maxLines = 2, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 10.dp).height(40.dp))
    }
}
