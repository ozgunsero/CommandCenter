package com.seroteknoloji.commandcenter.ui.widgets

import android.graphics.BitmapFactory
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.calculateCentroid
import androidx.compose.foundation.gestures.calculatePan
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Fullscreen
import androidx.compose.material.icons.filled.FullscreenExit
import androidx.compose.material.icons.filled.PhotoCamera
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material3.Button
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.geometry.center
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.PointerInputScope
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChanged
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.toSize
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LifecycleEventEffect
import com.seroteknoloji.commandcenter.net.HttpClients
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.protocol.ScreenAck
import com.seroteknoloji.commandcenter.protocol.ScreenCaptureReq
import com.seroteknoloji.commandcenter.protocol.ScreenCaptureRes
import com.seroteknoloji.commandcenter.protocol.ScreenSource
import com.seroteknoloji.commandcenter.protocol.ScreenSources
import com.seroteknoloji.commandcenter.protocol.ScreenStreamEnded
import com.seroteknoloji.commandcenter.protocol.ScreenStreamStart
import com.seroteknoloji.commandcenter.protocol.ScreenStreamStarted
import com.seroteknoloji.commandcenter.protocol.ScreenStreamStop
import com.seroteknoloji.commandcenter.ui.components.StatusPill
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.getAndUpdate
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.Request

/** Ekran önizleme. */
val ScreenWidgets: List<WidgetDef> = listOf(
    WidgetDef("screen", "Ekran önizleme", "PC ekranını ya da bir pencereyi tek kare ya da canlı gösterir.",
        BrandIconData.monitor, WidgetCategory.Screen, CellSize(4, 3), scope = Scopes.SCREEN_VIEW) { ScreenPreview() },
)

private const val MaxZoom = 5f
private val FrameRates = listOf(1, 2, 5)

/** Yakınlaştırma durumu. [offset], görüntü merkezinin görünüm merkezinden uzaklığıdır (px). */
internal data class Zoom(val scale: Float = 1f, val offset: Offset = Offset.Zero) {
    /** İki parmağın ortasındaki nokta parmakların altında kalır. [centroid] görünümün sol üst köşesine göredir. */
    fun moved(view: Size, image: Size, centroid: Offset, pan: Offset, factor: Float): Zoom {
        val s = (scale * factor).coerceIn(1f, MaxZoom)
        val c = centroid - view.center
        return Zoom(s, c + pan - (c - within(view, image).offset) * (s / scale)).within(view, image)
    }

    /** Görüntünün kenarı görünümün içine giremez; görünümden dar kaldığı yönde ortada durur. */
    fun within(view: Size, image: Size): Zoom {
        val fit = minOf(view.width / image.width, view.height / image.height) * scale
        val x = ((image.width * fit - view.width) / 2).coerceAtLeast(0f)
        val y = ((image.height * fit - view.height) / 2).coerceAtLeast(0f)
        return copy(offset = Offset(offset.x.coerceIn(-x, x), offset.y.coerceIn(-y, y)))
    }
}

/**
 * Bir bağlantıdaki canlı yayın. Başlatma yanıtı beklenirken vazgeçilebilir (sayfa değişti, uygulama arka plana geçti);
 * o zaman yanıt gelince yayın hemen durdurulur, yoksa PC kimsenin izlemediği ekranı göndermeye başlardı.
 */
internal class LiveStream(private val scope: CoroutineScope, private val open: suspend (String, Int) -> Int, private val close: suspend (Int) -> Unit) {
    sealed interface Phase
    data object Off : Phase
    /** Her deneme ayrı örnektir: vazgeçilmiş bir denemenin yanıtı sonrakiyle karışmaz. */
    class Starting : Phase
    data class Live(val id: Int) : Phase

    private val current = MutableStateFlow<Phase>(Off)
    val phase: StateFlow<Phase> = current

    suspend fun start(source: String, fps: Int) {
        val mine = Starting()
        if (!current.compareAndSet(Off, mine)) return
        withContext(NonCancellable) {
            val id = try { open(source, fps) } catch (e: Exception) {
                if (current.compareAndSet(mine, Off)) throw e
                return@withContext
            }
            if (!current.compareAndSet(mine, Live(id))) runCatching { close(id) }
        }
    }

    fun stop() {
        val old = current.getAndUpdate { Off }
        if (old is Live) scope.launch { runCatching { close(old.id) } }
    }

    /** PC yayını kendisi bitirdi. İzlenen yayın değilse false. */
    fun ended(id: Int): Boolean = current.compareAndSet(Live(id), Off)

    /** Başlatma yanıtından önce gelen kare ve iletiler hangi yayına ait olduğu belli olana kadar bekler. */
    suspend fun settled(): Phase = phase.first { it !is Starting }
}

/** Seçili kaynak artık yoksa (pencere kapandı) ana ekrana döner. */
internal fun pickSource(sources: List<ScreenSource>, selected: String?): String? =
    (sources.firstOrNull { it.sourceId == selected } ?: sources.firstOrNull { it.primary } ?: sources.firstOrNull())?.sourceId

/** Tek kare ya da düşük kare hızlı canlı izleme. PC, izleme sürerken tepsi ikonunda turuncu nokta gösterir. */
@Composable
private fun WidgetScope.ScreenPreview() {
    val c = connected ?: return
    var sources by remember { mutableStateOf<List<ScreenSource>>(emptyList()) }
    var selected by rememberSaveable { mutableStateOf<String?>(null) }
    var fps by rememberSaveable { mutableIntStateOf(2) }
    var image by remember { mutableStateOf<ImageBitmap?>(null) }
    var busy by remember { mutableStateOf(false) }
    var menu by remember { mutableStateOf(false) }
    val stream = remember(c.conn) {
        LiveStream(graph.scope,
            open = { src, rate -> c.conn.request<ScreenStreamStart, ScreenStreamStarted>(Ops.SCREEN_STREAM_START, ScreenStreamStart(src, fps = rate, maxW = 1280, quality = 60)).streamId },
            close = { id -> c.conn.request<ScreenStreamStop, Empty>(Ops.SCREEN_STREAM_STOP, ScreenStreamStop(id)) })
    }
    val phase by stream.phase.collectAsState()
    val off = phase == LiveStream.Off
    val starting = phase is LiveStream.Starting

    // Pencereler açılıp kapandığından liste, menü her açıldığında yenilenir.
    LaunchedEffect(c.conn, menu) {
        if (!menu && sources.isNotEmpty()) return@LaunchedEffect
        runCatching { graph.connections.call<Empty, ScreenSources>(Ops.SCREEN_SOURCES, Empty).sources }
            .onSuccess { sources = it; selected = pickSource(it, selected) }
            .onFailure { ensureActive(); toast(it.message ?: "Kaynaklar alınamadı") }
    }
    // Kareleri çöz ve onayla (onaylanmayan kare sayısı 2'yi geçerse PC yenisini üretmez).
    LaunchedEffect(stream) {
        c.conn.frames.collect { f ->
            if (stream.settled() != LiveStream.Live(f.streamId)) return@collect
            val bmp = withContext(Dispatchers.Default) { BitmapFactory.decodeByteArray(f.jpeg, 0, f.jpeg.size)?.asImageBitmap() }
            if (bmp != null) image = bmp
            runCatching { c.conn.request<ScreenAck, Empty>(Ops.SCREEN_ACK, ScreenAck(f.streamId, f.seq)) }
        }
    }
    LaunchedEffect(stream) {
        graph.connections.events.collect { e ->
            if (e.op != Ops.SCREEN_STREAM_ENDED) return@collect
            val ended = runCatching { e.body<ScreenStreamEnded>() }.getOrNull() ?: return@collect
            stream.settled()
            if (stream.ended(ended.streamId) && ended.reason != "replaced")
                toast(when (ended.reason) { "source_gone" -> "Pencere kapandı"; "no_ack" -> "Bağlantı yavaş, önizleme durduruldu"; else -> "Önizleme durdu" })
        }
    }
    // Sayfadan çıkınca ya da uygulama arka plana geçince yayın durur; geri gelince kendiliğinden başlamaz.
    DisposableEffect(stream) { onDispose { stream.stop() } }
    LifecycleEventEffect(Lifecycle.Event.ON_STOP) { stream.stop() }

    fun capture(src: String) = act {
        busy = true
        try {
            val res = graph.connections.call<ScreenCaptureReq, ScreenCaptureRes>(Ops.SCREEN_CAPTURE, ScreenCaptureReq(src, maxW = 1920), 20_000)
            val shot = withContext(Dispatchers.IO) {
                val req = Request.Builder().url(c.conn.endpoint.baseUrl + res.imageUrl).header("Authorization", "Bearer ${c.conn.session?.sessionToken}").build()
                HttpClients.pinned(c.conn.endpoint.certFp).newCall(req).execute().use { r ->
                    if (!r.isSuccessful) error("Görüntü alınamadı (${r.code})")
                    BitmapFactory.decodeStream(r.body.byteStream())?.asImageBitmap() ?: error("Görüntü açılamadı")
                }
            }
            if (stream.phase.value == LiveStream.Off) image = shot
        } finally { busy = false }
    }

    val cs = MaterialTheme.colorScheme
    WidgetCard(padding = 8.dp) {
        BoxWithConstraints(Modifier.fillMaxSize()) {
            // 16:9 görüntü ve denetim satırından artan yere açıklama sığıyor mu
            val roomy = maxHeight - maxWidth * 9 / 16 >= 104.dp
            val showSource = maxWidth >= 264.dp
            val showLabel = maxWidth >= 360.dp
            Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Box(Modifier.weight(1f).fillMaxWidth().clip(RoundedCornerShape(4.dp)).background(cs.surfaceContainerHighest), contentAlignment = Alignment.Center) {
                    val img = image
                    if (img != null) ZoomableImage(img)
                    else Column(Modifier.padding(horizontal = 12.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                        Text(if (busy) "Yakalanıyor…" else if (starting) "Başlatılıyor…" else "Önizleme yok", style = MaterialTheme.typography.titleSmall)
                        Text("Canlı izleyin ya da tek kare alın." + if (roomy) "" else " PC, ekran izlenirken tepsi ikonunda turuncu nokta gösterir.",
                            style = MaterialTheme.typography.bodySmall, color = cs.onSurfaceVariant, textAlign = TextAlign.Center, overflow = TextOverflow.Ellipsis)
                    }
                    if (busy || starting) LinearProgressIndicator(Modifier.fillMaxWidth().align(Alignment.TopCenter))
                }
                if (roomy) Text((if (image != null) "İki parmakla yakınlaştırın, çift dokunarak sıfırlayın. " else "") + "PC, ekranı izlendiği sürece tepsi ikonunda turuncu nokta gösterir.",
                    style = MaterialTheme.typography.bodySmall, color = cs.onSurfaceVariant, maxLines = 2, overflow = TextOverflow.Ellipsis)
                Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                    Box(Modifier.weight(1f)) {
                        val title = sources.firstOrNull { it.sourceId == selected }?.title ?: "Kaynak seçin"
                        // Durunca son kare kalır: güncel sanılmasın.
                        val status = if (starting) "Başlatılıyor" else if (!off) "Canlı · $fps/sn" else if (image != null) "Canlı değil" else "$fps kare/sn"
                        Row(
                            Modifier.fillMaxWidth().heightIn(min = 48.dp).clip(RoundedCornerShape(8.dp))
                                .clickable(onClickLabel = "Kaynak ve kare hızını değiştir") { menu = true }
                                .semantics { contentDescription = "Kaynak: $title, $status" }.padding(horizontal = 4.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            if (showSource) Column(Modifier.weight(1f)) {
                                Text(title, style = MaterialTheme.typography.labelLarge, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                StatusPill(if (off) "neutral" else "warn", status)
                            } else BrandIcon(BrandIconData.monitor, size = 22.dp)
                            Icon(Icons.Filled.ArrowDropDown, null, Modifier.size(20.dp), tint = cs.onSurfaceVariant)
                        }
                        DropdownMenu(menu, onDismissRequest = { menu = false }) {
                            MenuHeading("Kare hızı")
                            Row(Modifier.padding(horizontal = 12.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                FrameRates.forEach { v -> FilterChip(selected = fps == v, onClick = { if (fps != v) { fps = v; stream.stop() } }, label = { Text("$v / sn") }) }
                            }
                            Text("Düşük hız pil ve ağ kullanımını azaltır.", Modifier.padding(horizontal = 12.dp), style = MaterialTheme.typography.bodySmall, color = cs.onSurfaceVariant)
                            HorizontalDivider(Modifier.padding(vertical = 4.dp), color = cs.outlineVariant)
                            MenuHeading(if (sources.isEmpty()) "Kaynaklar alınıyor…" else "Kaynak")
                            sources.forEach { s ->
                                DropdownMenuItem(text = { Text(s.title, maxLines = 1, overflow = TextOverflow.Ellipsis) },
                                    trailingIcon = if (s.sourceId == selected) { { Icon(Icons.Filled.Check, "Seçili") } } else null,
                                    onClick = { menu = false; if (selected != s.sourceId) { selected = s.sourceId; stream.stop() } })
                            }
                        }
                    }
                    IconButton(onClick = { selected?.let { capture(it) } }, enabled = selected != null && off && !busy) { Icon(Icons.Filled.PhotoCamera, "Tek kare al") }
                    val toggle: () -> Unit = { if (off) selected?.let { act { stream.start(it, fps) } } else stream.stop() }
                    val icon = if (off) Icons.Filled.PlayArrow else Icons.Filled.Stop
                    val label = if (off) "Canlı izle" else "Durdur"
                    if (showLabel) Button(toggle, Modifier.heightIn(min = 48.dp), enabled = selected != null, contentPadding = PaddingValues(horizontal = 12.dp)) {
                        Icon(icon, null, Modifier.size(20.dp)); Spacer(Modifier.width(4.dp)); Text(label, maxLines = 1)
                    } else FilledIconButton(toggle, enabled = selected != null) { Icon(icon, label) }
                    IconButton(onClick = { setExpanded(!expanded) }) {
                        Icon(if (expanded) Icons.Filled.FullscreenExit else Icons.Filled.Fullscreen, if (expanded) "Önizlemeyi küçült" else "Önizlemeyi büyüt")
                    }
                }
            }
        }
    }
}

@Composable
private fun MenuHeading(text: String) =
    Text(text, Modifier.padding(horizontal = 12.dp, vertical = 4.dp), style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)

@Composable
private fun ZoomableImage(img: ImageBitmap) {
    var zoom by remember { mutableStateOf(Zoom()) }
    val image = Size(img.width.toFloat(), img.height.toFloat())
    Image(img, contentDescription = "PC ekran görüntüsü", contentScale = ContentScale.Fit,
        modifier = Modifier.fillMaxSize()
            .pointerInput(image) {
                detectZoom(zoomed = { zoom.scale > 1f }) { centroid, pan, factor -> zoom = zoom.moved(size.toSize(), image, centroid, pan, factor) }
            }
            .pointerInput(Unit) { detectTapGestures(onDoubleTap = { zoom = Zoom() }) }
            .graphicsLayer {
                // Döndürünce ya da büyütünce görünüm değişir: sınır çizerken yeniden uygulanır.
                val z = zoom.within(size, image)
                scaleX = z.scale; scaleY = z.scale; translationX = z.offset.x; translationY = z.offset.y
            })
}

/** İki parmakla yakınlaştırma; yakınlaştırılmışken tek parmakla gezinme. Yakınlaştırılmamışken tek parmak sayfayı kaydırmaya kalır. */
private suspend fun PointerInputScope.detectZoom(zoomed: () -> Boolean, onGesture: (centroid: Offset, pan: Offset, factor: Float) -> Unit) = awaitEachGesture {
    awaitFirstDown(requireUnconsumed = false)
    var moved = Offset.Zero
    do {
        val e = awaitPointerEvent()
        val taken = e.changes.any { it.isConsumed }
        val fingers = e.changes.count { it.pressed }
        if (!taken && (fingers > 1 || zoomed())) {
            val pan = e.calculatePan(); val factor = e.calculateZoom()
            moved += pan
            if (fingers > 1 || moved.getDistance() > viewConfiguration.touchSlop) {
                onGesture(e.calculateCentroid(useCurrent = false), pan, factor)
                e.changes.forEach { if (it.positionChanged()) it.consume() }
            }
        }
    } while (!taken && e.changes.any { it.pressed })
}
