package com.seroteknoloji.commandcenter.ui.screens

import android.content.ClipData
import android.content.ClipboardManager
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.selection.toggleable
import androidx.compose.material3.Button
import androidx.compose.material3.Checkbox
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.ClipboardChanged
import com.seroteknoloji.commandcenter.protocol.ClipboardContent
import com.seroteknoloji.commandcenter.protocol.ClipboardSet
import com.seroteknoloji.commandcenter.protocol.ClipboardWatch
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.InputText
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.ListRow
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import kotlinx.coroutines.launch

// ── Metin ve pano köprüsü ─────────────────────────────────────────────
@Composable
fun ClipboardCard(graph: AppGraph, c: ConnState.Connected?, snackbar: SnackbarHostState) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var text by remember { mutableStateOf("") }
    var enter by remember { mutableStateOf(false) }
    var pcClip by remember { mutableStateOf<ClipboardContent?>(null) }
    var watch by remember { mutableStateOf(false) }
    val allowed = c != null && Scopes.CLIPBOARD_RW in c.scopes

    fun act(ok: String?, block: suspend () -> Unit) = scope.launch {
        runCatching { block() }.onSuccess { ok?.let { snackbar.showSnackbar(it) } }.onFailure { snackbar.showSnackbar(it.message ?: "İşlem başarısız") }
    }
    fun copyToPhone(s: String) {
        context.getSystemService(ClipboardManager::class.java).setPrimaryClip(ClipData.newPlainText("PC", s))
    }

    LaunchedEffect(c?.conn, watch) {
        if (c == null || !allowed) return@LaunchedEffect
        runCatching { graph.connections.call<ClipboardWatch, Empty>(Ops.CLIPBOARD_WATCH, ClipboardWatch(watch)) }
        if (watch) graph.connections.events.collect { e ->
            if (e.op == Ops.CLIPBOARD_CHANGED) runCatching { e.body<ClipboardChanged>() }.onSuccess { ch ->
                pcClip = ClipboardContent(ch.kind, ch.preview, ch.length)
            }
        }
    }
    DisposableEffect(Unit) { onDispose { if (watch) graph.scope.launch { runCatching { graph.connections.call<ClipboardWatch, Empty>(Ops.CLIPBOARD_WATCH, ClipboardWatch(false)) } } } }

    SectionHeader("Metin ve pano")
    FlatCard(Modifier.fillMaxWidth()) {
        if (!allowed) {
            ListRow(BrandIconData.clipboard, "Pano izni kapalı", "PC'de Cihazlar → İzinler'den 'Pano ve metin girişi'ni açın.")
            return@FlatCard
        }
        OutlinedTextField(text, { text = it }, label = { Text("Metin veya bağlantı") }, minLines = 2, maxLines = 6,
            modifier = Modifier.fillMaxWidth(), supportingText = { Text("${text.length} karakter") })
        Row(Modifier.fillMaxWidth().padding(top = 4.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(onClick = { act("PC panosuna kopyalandı") { graph.connections.call<ClipboardSet, Empty>(Ops.CLIPBOARD_SET, ClipboardSet(text)) } },
                enabled = text.isNotEmpty(), modifier = Modifier.weight(1f).heightIn(min = 48.dp)) { Text("PC panosuna") }
            FilledTonalButton(onClick = { act("PC'de yazıldı") { graph.connections.call<InputText, Empty>(Ops.INPUT_TEXT, InputText(text, enter)) } },
                enabled = text.isNotEmpty() && text.length <= 4096, modifier = Modifier.weight(1f).heightIn(min = 48.dp)) { Text("PC'de yaz") }
        }
        Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).toggleable(enter, role = Role.Checkbox) { enter = it }, verticalAlignment = Alignment.CenterVertically) {
            Checkbox(enter, onCheckedChange = null); Spacer(Modifier.width(8.dp))
            Text("Yazdıktan sonra Enter'a bas", style = MaterialTheme.typography.bodyMedium)
        }
        Text("'PC'de yaz', odaktaki pencereye klavyeyle yazar (örn. oyun sohbeti, arama kutusu).",
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)

        HorizontalDivider(Modifier.padding(vertical = 12.dp), color = MaterialTheme.colorScheme.outlineVariant)
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text("PC panosu", style = MaterialTheme.typography.titleSmall, modifier = Modifier.weight(1f))
            OutlinedButton(onClick = { act(null) { pcClip = graph.connections.call<Empty, ClipboardContent>(Ops.CLIPBOARD_GET, Empty) } }, Modifier.heightIn(min = 48.dp)) { Text("Al") }
        }
        Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).toggleable(watch, role = Role.Switch) { watch = it }, verticalAlignment = Alignment.CenterVertically) {
            Text("PC'de kopyalananları canlı göster", style = MaterialTheme.typography.bodyMedium, modifier = Modifier.weight(1f))
            Switch(watch, onCheckedChange = null)
        }
        pcClip?.let { clip ->
            when (clip.kind) {
                "text", "url" -> {
                    Text(clip.text.orEmpty(), style = MaterialTheme.typography.bodyMedium, maxLines = 6, modifier = Modifier.padding(top = 4.dp))
                    TextButton(onClick = {
                        if (watch && (clip.length ?: 0) > (clip.text?.length ?: 0)) {
                            // canlı önizleme kısaltılmış olabilir: tam metni al
                            act("Telefona kopyalandı") { copyToPhone(graph.connections.call<Empty, ClipboardContent>(Ops.CLIPBOARD_GET, Empty).text.orEmpty()) }
                        } else { copyToPhone(clip.text.orEmpty()); scope.launch { snackbar.showSnackbar("Telefona kopyalandı") } }
                    }, modifier = Modifier.heightIn(min = 48.dp)) { Text("Telefona kopyala") }
                }
                "image" -> Text("PC panosunda bir görüntü var (yalnızca metin aktarılır).", style = MaterialTheme.typography.bodySmall)
                "files" -> Text("PC panosunda dosyalar var (yalnızca metin aktarılır).", style = MaterialTheme.typography.bodySmall)
                else -> Text("PC panosu boş.", style = MaterialTheme.typography.bodySmall)
            }
        }
    }
}
