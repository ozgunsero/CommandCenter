package com.seroteknoloji.commandcenter.ui.screens

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Button
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.transfer.TransferItem
import com.seroteknoloji.commandcenter.transfer.TransferStatus
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.EmptyState
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.InfoBanner
import com.seroteknoloji.commandcenter.ui.components.ListRow
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.components.StatusPill
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import kotlinx.coroutines.launch

// ── Gönder ────────────────────────────────────────────────────────────
@Composable
fun SendTab(graph: AppGraph, state: ConnState, snackbar: SnackbarHostState) {
    val scope = rememberCoroutineScope()
    val items by graph.transfers.items.collectAsState(initial = emptyList())
    val profiles by graph.profiles.profiles.collectAsState(initial = emptyList())
    val active by graph.profiles.activePcId.collectAsState(initial = null)
    val target = profiles.firstOrNull { it.pcId == active } ?: profiles.firstOrNull()
    val connected = state as? ConnState.Connected

    fun enqueue(uris: List<android.net.Uri>, source: String) {
        val pc = target ?: return
        if (uris.isEmpty()) return
        scope.launch {
            val n = graph.transfers.enqueue(uris, pc.pcId, source)
            snackbar.showSnackbar("$n dosya kuyruğa eklendi")
        }
    }
    val media = rememberLauncherForActivityResult(ActivityResultContracts.PickMultipleVisualMedia(50)) { enqueue(it, "gallery") }
    val docs = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { enqueue(it, "other") }

    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        item {
            if (connected != null && Scopes.FILES_WRITE !in connected.scopes)
                InfoBanner("warn", "Dosya gönderme izni yok", "PC'de Cihazlar → İzinler'den 'PC'ye dosya gönderme'yi açın.")
            else if (connected == null)
                InfoBanner("active", "Kuyruğa ekleyebilirsiniz", "PC'ye bağlanınca gönderim otomatik başlar ve kesilirse kaldığı yerden devam eder.")
        }
        item {
            Row(Modifier.fillMaxWidth().padding(top = 4.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                Button(onClick = { media.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageAndVideo)) },
                    modifier = Modifier.weight(1f).heightIn(min = 56.dp), enabled = target != null) {
                    BrandIcon(BrandIconData.photo, size = 20.dp, tint = MaterialTheme.colorScheme.onPrimary); Spacer(Modifier.width(8.dp)); Text("Fotoğraf / video")
                }
                FilledTonalButton(onClick = { docs.launch(arrayOf("*/*")) }, modifier = Modifier.weight(1f).heightIn(min = 56.dp), enabled = target != null) {
                    BrandIcon(BrandIconData.folder, size = 20.dp); Spacer(Modifier.width(8.dp)); Text("Dosya")
                }
            }
        }
        item {
            Text("Hedef: ${target?.pcName ?: "—"} · fotoğraflar ve videolar PC'de çekim tarihine göre klasörlenir. Galeriden 'Paylaş → PC'ye gönder' de kullanılabilir.",
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        item { ClipboardCard(graph, connected, snackbar) }
        item {
            SectionHeader("Kuyruk") {
                if (items.any { it.status == TransferStatus.DONE || it.status == TransferStatus.CANCELLED })
                    TextButton(onClick = { scope.launch { graph.transfers.clearFinished() } }) { Text("Bitenleri temizle") }
            }
        }
        if (items.isEmpty()) item { EmptyState(BrandIconData.transfer, "Kuyruk boş", "Seçtiğiniz dosyalar burada ilerlemesiyle görünür.") }
        items(items.sortedByDescending { it.createdAt }, key = { it.id }) { t -> TransferRow(t, profiles,
            onRetry = { scope.launch { graph.transfers.retry(t.id) } },
            onCancel = { scope.launch { graph.transfers.cancel(t.id) } }) }
    }
}

@Composable
private fun TransferRow(t: TransferItem, profiles: List<PcProfile>, onRetry: () -> Unit, onCancel: () -> Unit) {
    val pc = profiles.firstOrNull { it.pcId == t.pcId }?.pcName ?: "?"
    val (role, label) = when (t.status) {
        TransferStatus.QUEUED -> "neutral" to "Bekliyor"
        TransferStatus.SENDING -> "active" to "%${(t.progress * 100).toInt()}"
        TransferStatus.DONE -> "ok" to "Gönderildi"
        TransferStatus.FAILED -> "warn" to "Hata"
        TransferStatus.CANCELLED -> "neutral" to "İptal"
    }
    FlatCard(Modifier.fillMaxWidth()) {
        ListRow(if (t.category == "image" || t.category == "video") BrandIconData.photo else BrandIconData.folder, t.name,
            when (t.status) {
                TransferStatus.DONE -> "$pc · ${t.savedName ?: ""}"
                else -> "$pc · ${Fmt.bytes(t.sent)} / ${Fmt.bytes(t.size)}" + (t.error?.let { " · $it" } ?: "")
            }) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                StatusPill(role, label)
                when (t.status) {
                    TransferStatus.FAILED, TransferStatus.CANCELLED -> IconButton(onClick = onRetry) { Icon(Icons.Filled.Refresh, "Yeniden dene: ${t.name}") }
                    TransferStatus.QUEUED, TransferStatus.SENDING -> IconButton(onClick = onCancel) { Icon(Icons.Filled.Close, "İptal: ${t.name}") }
                    else -> {}
                }
            }
        }
        if (t.status == TransferStatus.SENDING) LinearProgressIndicator(progress = { t.progress }, modifier = Modifier.fillMaxWidth())
    }
}
