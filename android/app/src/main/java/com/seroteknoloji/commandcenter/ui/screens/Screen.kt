package com.seroteknoloji.commandcenter.ui.screens

import android.graphics.BitmapFactory
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTransformGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.net.HttpClients
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.ScreenAck
import com.seroteknoloji.commandcenter.protocol.ScreenCaptureReq
import com.seroteknoloji.commandcenter.protocol.ScreenCaptureRes
import com.seroteknoloji.commandcenter.protocol.ScreenSource
import com.seroteknoloji.commandcenter.protocol.ScreenSources
import com.seroteknoloji.commandcenter.protocol.ScreenStreamEnded
import com.seroteknoloji.commandcenter.protocol.ScreenStreamStart
import com.seroteknoloji.commandcenter.protocol.ScreenStreamStarted
import com.seroteknoloji.commandcenter.protocol.ScreenStreamStop
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.ui.components.EmptyState
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.components.StatusPill
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.Request

/**
 * Ekran önizleme (Faz 4): tek kare ya da düşük FPS canlı akış. Varsayılan olarak kapalı olan `screen.view`
 * izni gerekir; PC izleme sürerken tepside turuncu nokta ve bildirim gösterir.
 */
@Composable
fun ScreenTab(graph: AppGraph, state: ConnState, snackbar: SnackbarHostState) {
    val c = state as? ConnState.Connected
    if (c == null) { OfflineNotice(state, graph); return }
    if (Scopes.SCREEN_VIEW !in c.scopes) {
        EmptyState(BrandIconData.shield, "Ekran önizleme kapalı",
            "Gizlilik için bu izin varsayılan olarak kapalıdır. PC'de Cihazlar → İzinler'den 'Ekran önizleme'yi açın.", Modifier.padding(16.dp))
        return
    }
    val scope = rememberCoroutineScope()
    var sources by remember { mutableStateOf<List<ScreenSource>>(emptyList()) }
    var selected by remember { mutableStateOf<String?>(null) }
    var image by remember { mutableStateOf<ImageBitmap?>(null) }
    var streamId by remember { mutableStateOf<Int?>(null) }
    var fps by remember { mutableIntStateOf(2) }
    var busy by remember { mutableStateOf(false) }
    var lastFrameAt by remember { mutableStateOf(0L) }

    fun fail(t: Throwable) = scope.launch { snackbar.showSnackbar(t.message ?: "İşlem başarısız") }

    suspend fun stop() {
        streamId?.let { id -> runCatching { graph.connections.call<ScreenStreamStop, Empty>(Ops.SCREEN_STREAM_STOP, ScreenStreamStop(id)) } }
        streamId = null
    }

    LaunchedEffect(c.conn) {
        runCatching { graph.connections.call<Empty, ScreenSources>(Ops.SCREEN_SOURCES, Empty).sources }
            .onSuccess { sources = it; if (selected == null) selected = it.firstOrNull { s -> s.primary }?.sourceId ?: it.firstOrNull()?.sourceId }
            .onFailure { fail(it) }
    }
    // Kareleri çöz ve onayla (onaylanmayan kare sayısı 2'yi geçerse PC yenisini üretmez).
    LaunchedEffect(c.conn) {
        c.conn.frames.collect { f ->
            if (f.streamId != streamId) return@collect
            val bmp = withContext(Dispatchers.Default) { BitmapFactory.decodeByteArray(f.jpeg, 0, f.jpeg.size)?.asImageBitmap() }
            if (bmp != null) { image = bmp; lastFrameAt = System.currentTimeMillis() }
            runCatching { graph.connections.call<ScreenAck, Empty>(Ops.SCREEN_ACK, ScreenAck(f.streamId, f.seq)) }
        }
    }
    LaunchedEffect(c.conn) {
        graph.connections.events.collect { e ->
            if (e.op == Ops.SCREEN_STREAM_ENDED) runCatching { e.body<ScreenStreamEnded>() }.onSuccess { ended ->
                if (ended.streamId == streamId) {
                    streamId = null
                    snackbar.showSnackbar(when (ended.reason) { "source_gone" -> "Pencere kapandı"; "no_ack" -> "Bağlantı yavaş, önizleme durduruldu"; else -> "Önizleme durdu" })
                }
            }
        }
    }
    // Sekmeden çıkınca ya da uygulama arka plana geçince akış durdurulur.
    DisposableEffect(Unit) { onDispose { graph.scope.launch { streamId?.let { id -> runCatching { graph.connections.call<ScreenStreamStop, Empty>(Ops.SCREEN_STREAM_STOP, ScreenStreamStop(id)) } } } } }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        SectionHeader("Kaynak")
        Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            sources.forEach { s ->
                FilterChip(selected = selected == s.sourceId, onClick = {
                    selected = s.sourceId
                    if (streamId != null) scope.launch { stop() }
                }, label = { Text(s.title.take(28), maxLines = 1) }, modifier = Modifier.heightIn(min = 48.dp))
            }
        }

        Box(
            Modifier.fillMaxWidth().aspectRatio(16f / 10f).clipToBounds()
                .background(MaterialTheme.colorScheme.surfaceContainerHighest),
            contentAlignment = Alignment.Center,
        ) {
            val img = image
            if (img == null) Text(if (busy) "Yakalanıyor…" else "Önizleme yok", style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
            else ZoomableImage(img)
            if (busy) LinearProgressIndicator(Modifier.fillMaxWidth().align(Alignment.TopCenter))
        }
        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
            val live = streamId != null
            StatusPill(if (live) "warn" else "neutral", if (live) "Canlı · ${fps} kare/sn" else "Durduruldu")
            if (lastFrameAt > 0) Text("İki parmakla yakınlaştırın, çift dokunarak sıfırlayın", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }

        FlatCard(Modifier.fillMaxWidth()) {
            Text("Kare hızı", style = MaterialTheme.typography.titleSmall)
            val options = listOf(1, 2, 5)
            SingleChoiceSegmentedButtonRow(Modifier.fillMaxWidth().padding(top = 8.dp)) {
                options.forEachIndexed { i, v ->
                    SegmentedButton(selected = fps == v, onClick = { fps = v; if (streamId != null) scope.launch { stop() } },
                        shape = SegmentedButtonDefaults.itemShape(i, options.size)) { Text("$v / sn") }
                }
            }
            Text("Düşük kare hızı pil ve ağ kullanımını azaltır. Yavaş bağlantıda kareler birikmez; PC yalnızca onaylanan kareden sonra yenisini gönderir.",
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 8.dp))
        }

        Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            OutlinedButton(onClick = {
                val src = selected ?: return@OutlinedButton
                scope.launch {
                    busy = true
                    runCatching {
                        val res = graph.connections.call<ScreenCaptureReq, ScreenCaptureRes>(Ops.SCREEN_CAPTURE, ScreenCaptureReq(src, maxW = 1920), 20_000)
                        withContext(Dispatchers.IO) {
                            val req = Request.Builder().url(c.conn.endpoint.baseUrl + res.imageUrl).header("Authorization", "Bearer ${c.conn.session?.sessionToken}").build()
                            HttpClients.pinned(c.conn.endpoint.certFp).newCall(req).execute().use { r ->
                                if (!r.isSuccessful) error("Görüntü alınamadı (${r.code})")
                                BitmapFactory.decodeStream(r.body.byteStream())?.asImageBitmap()
                            }
                        }
                    }.onSuccess { image = it }.onFailure { fail(it) }
                    busy = false
                }
            }, enabled = selected != null && streamId == null, modifier = Modifier.weight(1f).heightIn(min = 56.dp)) { Text("Tek kare") }
            Button(onClick = {
                val src = selected ?: return@Button
                scope.launch {
                    if (streamId != null) { stop(); return@launch }
                    runCatching { graph.connections.call<ScreenStreamStart, ScreenStreamStarted>(Ops.SCREEN_STREAM_START, ScreenStreamStart(src, fps = fps, maxW = 1280, quality = 60)) }
                        .onSuccess { streamId = it.streamId }.onFailure { fail(it) }
                }
            }, enabled = selected != null, modifier = Modifier.weight(1f).heightIn(min = 56.dp)) { Text(if (streamId != null) "Durdur" else "Canlı izle") }
        }
        Text("PC, ekranı izlendiği sürece tepsi ikonunda turuncu nokta ve bildirim gösterir.", style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

@Composable
private fun ZoomableImage(img: ImageBitmap) {
    var scale by remember { mutableFloatStateOf(1f) }
    var offset by remember { mutableStateOf(Offset.Zero) }
    Image(img, contentDescription = "PC ekran görüntüsü", contentScale = ContentScale.Fit,
        modifier = Modifier.fillMaxSize()
            .pointerInput(Unit) {
                detectTransformGestures { _, pan, zoom, _ ->
                    scale = (scale * zoom).coerceIn(1f, 5f)
                    offset = if (scale == 1f) Offset.Zero else offset + pan
                }
            }
            .pointerInput(Unit) { detectTapGestures(onDoubleTap = { scale = 1f; offset = Offset.Zero }) }
            .graphicsLayer { scaleX = scale; scaleY = scale; translationX = offset.x; translationY = offset.y })
}
