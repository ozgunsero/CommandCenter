package com.seroteknoloji.commandcenter.ui.widgets

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.repeatOnLifecycle
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.channels.BufferOverflow
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.distinctUntilChangedBy
import kotlinx.coroutines.flow.emptyFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.flatMapLatest
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.shareIn
import kotlinx.coroutines.withTimeoutOrNull

val WidgetShape = RoundedCornerShape(12.dp)

/** Bütün widget'ların ortak çerçevesi: hücresini doldurur, gölgesiz ve 1 dp kenarlıdır. Başlık isteğe bağlıdır. */
@Composable
fun WidgetCard(
    modifier: Modifier = Modifier,
    title: String? = null,
    icon: BrandIconDef? = null,
    onClick: (() -> Unit)? = null,
    padding: Dp = 12.dp,
    trailing: @Composable RowScope.() -> Unit = {},
    content: @Composable ColumnScope.() -> Unit,
) {
    val cs = MaterialTheme.colorScheme
    Surface(modifier.fillMaxSize(), shape = WidgetShape, color = cs.surfaceContainer, border = BorderStroke(1.dp, cs.outlineVariant)) {
        Column((if (onClick != null) Modifier.clickable(onClick = onClick) else Modifier).fillMaxSize().padding(padding)) {
            if (title != null) Row(Modifier.fillMaxWidth().heightIn(min = 24.dp), verticalAlignment = Alignment.CenterVertically) {
                if (icon != null) { BrandIcon(icon, size = 18.dp); Spacer(Modifier.width(8.dp)) }
                Text(title, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f).semantics { heading() })
                trailing()
            }
            content()
        }
    }
}

/** İçerik yerine kısa açıklama: izin kapalı, bağlantı yok, tür tanınmıyor, liste boş. */
@Composable
fun WidgetMessage(icon: BrandIconDef, title: String, body: String, modifier: Modifier = Modifier) {
    WidgetCard(modifier) {
        Column(Modifier.fillMaxSize(), verticalArrangement = Arrangement.spacedBy(4.dp, Alignment.CenterVertically)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                BrandIcon(icon, size = 18.dp)
                Spacer(Modifier.width(8.dp))
                Text(title, style = MaterialTheme.typography.titleSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            Text(body, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 4, overflow = TextOverflow.Ellipsis)
        }
    }
}

/** [value] son başarılı yanıttır; [error] son denemenin hatasıdır (yeni yanıt gelince silinir). */
data class FeedState<T>(val value: T? = null, val error: String? = null)

/**
 * PC'den yinelenen istek. Aynı veriyi gösteren widget'lar tek yoklamayı paylaşır; ekranda kimse yoksa ya da uygulama
 * arka plandaysa yoklama durur. Örnekler AppGraph.shared ile tekil tutulur.
 */
class PcFeed<T : Any>(graph: AppGraph, private val intervalMs: Long, private val load: suspend (ConnState.Connected) -> T) {
    private val current = MutableStateFlow(FeedState<T>())
    private val kick = MutableSharedFlow<Unit>(extraBufferCapacity = 1, onBufferOverflow = BufferOverflow.DROP_OLDEST)
    private var pcId: String? = null
    val state: StateFlow<FeedState<T>> = current

    @OptIn(ExperimentalCoroutinesApi::class)
    private val poll = graph.connections.state.map { it as? ConnState.Connected }.distinctUntilChangedBy { it?.conn }
        .flatMapLatest { c ->
            if (c == null) emptyFlow() else flow<Unit> {
                if (pcId != c.profile.pcId) { pcId = c.profile.pcId; current.value = FeedState() }   // başka PC'nin verisi görünmesin
                while (true) {
                    try { current.value = FeedState(load(c)) }
                    catch (e: CancellationException) { throw e }
                    catch (e: Exception) { current.value = current.value.copy(error = e.message ?: "Veri alınamadı") }
                    withTimeoutOrNull(intervalMs) { kick.first() }
                }
            }
        }.shareIn(graph.scope, SharingStarted.WhileSubscribed(3_000))

    /** Bir eylemin PC'den dönen yeni durumu: sıradaki yoklamayı beklemeden gösterilir. */
    fun set(value: T) { current.value = FeedState(value) }
    fun refresh() { kick.tryEmit(Unit) }

    @Composable
    fun observe(): FeedState<T> {
        val lifecycle = LocalLifecycleOwner.current.lifecycle
        LaunchedEffect(this, lifecycle) { lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) { poll.collect { } } }
        val s by current.collectAsState()
        return s
    }
}
