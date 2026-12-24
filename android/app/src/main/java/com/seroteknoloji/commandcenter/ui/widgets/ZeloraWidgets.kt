package com.seroteknoloji.commandcenter.ui.widgets

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.disabled
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.protocol.ZELORA_TIMEOUT_MS
import com.seroteknoloji.commandcenter.protocol.ZeloraMode
import com.seroteknoloji.commandcenter.protocol.ZeloraState
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import kotlinx.coroutines.flow.MutableStateFlow

/** PC'deki Zelora Tune: oyun modu, çalışma modu, hızlandırma. */
val ZeloraWidgets: List<WidgetDef> = listOf(
    WidgetDef("zelora", "Zelora Tune", "Oyun modu, çalışma modu ve hızlandırma düğmeleri.", BrandIconData.boost, WidgetCategory.Control,
        CellSize(4, 2), scope = Scopes.ZELORA_CONTROL, cap = "zelora") { ZeloraContent(ZeloraAction.entries) },
    WidgetDef("zelora-button", "Zelora Tune düğmesi", "Tek dokunuşla oyun modu, çalışma modu ya da hızlandırma.", BrandIconData.boost, WidgetCategory.Control,
        CellSize(2, 2), scope = Scopes.ZELORA_CONTROL, cap = "zelora", options = listOf(WidgetOption("action", "İşlev", "game",
            ZeloraAction.entries.map { it.id to it.label }))) {
        ZeloraContent(listOf(ZeloraAction.entries.firstOrNull { it.id == option("action") } ?: ZeloraAction.Game))
    },
)

internal enum class ZeloraAction(val id: String, val label: String, val icon: BrandIconDef) {
    Game("game", "Oyun modu", BrandIconData.modeGame),
    Work("work", "Çalışma modu", BrandIconData.modeWork),
    Boost("boost", "Hızlandır", BrandIconData.boost),
}

/** Zelora'ya ulaşılamıyorsa ne yapılacağı; düğmeler kullanılabiliyorsa null. */
internal fun zeloraProblem(s: ZeloraState): String? = when (s.status) {
    "ready", "busy" -> null
    "not_running" -> "Zelora Tune çalışmıyor. PC'de açın."
    "disabled" -> "PC'de izin verin: Zelora Tune → Ayarlar → CommandCenter'dan kontrole izin ver."
    else -> s.message ?: "Zelora Tune'a ulaşılamadı."
}

/** Aynı nedenin tek düğmelik widget'a sığan kısa hali. */
internal fun zeloraProblemNote(s: ZeloraState): String = when (s.status) {
    "not_running" -> "Zelora kapalı"
    "disabled" -> "İzin kapalı"
    else -> "Ulaşılamıyor"
}

/** Moda dokununca gönderilecek istek: açıksa kapatır, değilse açar (açık olan öteki modu Zelora kapatır). */
internal fun zeloraToggle(s: ZeloraState, mode: String) = ZeloraMode(mode, on = s.mode != mode)

/** İşlem bitince gösterilecek ileti; Zelora'nın kendi iletisi varsa o. */
internal fun zeloraDone(s: ZeloraState, request: ZeloraMode?): String = zeloraProblem(s) ?: s.message?.takeIf { it.isNotBlank() } ?: when {
    request == null -> "PC hızlandırıldı"
    else -> (if (request.mode == "game") "Oyun modu" else "Çalışma modu") + if (request.on) " açıldı" else " kapatıldı"
}

@Composable
private fun WidgetScope.ZeloraContent(actions: List<ZeloraAction>) {
    val feed = graph.shared("zelora") { PcFeed(it, 5_000) { c -> c.conn.request<Empty, ZeloraState>(Ops.ZELORA_STATUS, Empty, ZELORA_TIMEOUT_MS) } }
    val runningFlow = graph.shared("zelora-running") { MutableStateFlow<ZeloraAction?>(null) }   // bütün Zelora widget'ları için tek işlem
    val running by runningFlow.collectAsState()

    fun run(action: ZeloraAction, state: ZeloraState) {
        val conn = connected?.conn ?: return
        if (!runningFlow.compareAndSet(null, action)) return
        act {
            try {
                val request = if (action == ZeloraAction.Boost) null else zeloraToggle(state, action.id)
                val result = if (request == null) conn.request<Empty, ZeloraState>(Ops.ZELORA_BOOST, Empty, ZELORA_TIMEOUT_MS)
                else conn.request<ZeloraMode, ZeloraState>(Ops.ZELORA_MODE, request, ZELORA_TIMEOUT_MS)
                feed.set(result)
                snackbar.currentSnackbarData?.dismiss()   // önceki modun iletisi yenisini bekletmesin
                toast(zeloraDone(result, request))
            } finally { runningFlow.value = null; feed.refresh() }
        }
    }

    FeedContent(feed) { s ->
        zeloraProblem(s)?.let { text ->
            // Dokununca nedenin tamamı alttan çıkar ve durum yeniden sorulur.
            val explain = { toast(text); feed.refresh() }
            // Tek düğme hata durumunda da hangi işlev olduğunu göstersin; uzun metin oraya sığmaz.
            actions.singleOrNull()?.let { ZeloraButton(it, on = false, working = false, enabled = true, Modifier, problem = zeloraProblemNote(s), onClick = explain) }
                ?: WidgetMessage(def.icon, "Zelora Tune", text, onClick = explain)
            return@FeedContent
        }
        BoxWithConstraints(Modifier.fillMaxSize()) {
            val button: @Composable (ZeloraAction, Modifier) -> Unit = { a, m ->
                ZeloraButton(a, on = s.mode == a.id, working = running == a, enabled = running == null, m) { run(a, s) }
            }
            if (maxHeight > maxWidth) Column(verticalArrangement = Arrangement.spacedBy(8.dp)) { actions.forEach { button(it, Modifier.weight(1f)) } }
            else Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) { actions.forEach { button(it, Modifier.weight(1f)) } }
        }
    }
}

@Composable
private fun ZeloraButton(action: ZeloraAction, on: Boolean, working: Boolean, enabled: Boolean, modifier: Modifier, problem: String? = null, onClick: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    val isMode = action != ZeloraAction.Boost
    Surface(onClick, enabled = enabled, shape = WidgetShape, color = if (on) cs.primaryContainer else cs.surfaceContainer, contentColor = if (on) cs.onPrimaryContainer else cs.onSurface,
        border = BorderStroke(if (on) 2.dp else 1.dp, if (on) cs.primary else cs.outlineVariant),
        modifier = modifier.fillMaxSize().clearAndSetSemantics {
            contentDescription = action.label
            role = if (isMode && problem == null) Role.Switch else Role.Button
            stateDescription = when { problem != null -> problem; working -> "Çalışıyor"; !isMode -> ""; on -> "Açık"; else -> "Kapalı" }
            if (enabled) onClick(if (problem != null) "Nedenini göster" else if (!isMode) "Çalıştır" else if (on) "Kapat" else "Aç") { onClick(); true } else disabled()
        }) {
        BoxWithConstraints(Modifier.fillMaxSize().padding(4.dp), contentAlignment = Alignment.Center) {
            val scale = LocalDensity.current.fontScale
            val tall = maxHeight / scale >= 84.dp   // iki satır ad ve durum sığar
            val roomy = tall && maxWidth / scale >= 88.dp
            val wordsFit = maxWidth / scale >= 52.dp
            val note = when { problem != null -> problem; working -> "Sürüyor"; !isMode -> null; on -> "Açık"; else -> "Kapalı" }
            // Yazıdan kalan yere göre: ince çizgili simge olabildiğince büyük dursun.
            val textLines = (if (roomy) 20.dp else if (maxWidth / scale < 88.dp) 32.dp else 16.dp) + if (tall || problem != null) 20.dp else 0.dp
            val glyph = minOf(maxHeight - textLines * scale - 12.dp, maxWidth - 8.dp).coerceIn(28.dp, 80.dp)
            Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(4.dp)) {
                if (working) CircularProgressIndicator(Modifier.size(glyph), strokeWidth = 3.dp, color = if (on) cs.onPrimaryContainer else cs.primary)
                else BrandIcon(action.icon, size = glyph)
                val small = MaterialTheme.typography.labelMedium
                // En dar düğmede büyütülmüş yazı sözcüğü ortadan böler; orada yazı büyümez.
                Text(action.label, style = if (roomy) MaterialTheme.typography.titleSmall else if (wordsFit) small else small.copy(fontSize = small.fontSize / scale, lineHeight = small.lineHeight / scale), textAlign = TextAlign.Center,
                    maxLines = 2, overflow = TextOverflow.Ellipsis)
                if ((tall || problem != null) && note != null) Text(note, style = MaterialTheme.typography.bodySmall, color = if (on) cs.onPrimaryContainer else cs.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}
