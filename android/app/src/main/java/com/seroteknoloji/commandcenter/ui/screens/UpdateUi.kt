package com.seroteknoloji.commandcenter.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Button
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.InfoBanner
import com.seroteknoloji.commandcenter.ui.components.ListRow
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.update.UpdateUiState
import kotlinx.coroutines.launch

/** Panel'de kısa güncelleme bandı (yalnızca yeni sürüm varken). */
@Composable
fun UpdateBanner(graph: AppGraph) {
    val s by graph.updater.state.collectAsState()
    val info = (s as? UpdateUiState.Available)?.info ?: return
    val scope = rememberCoroutineScope()
    val context = LocalContext.current
    InfoBanner("active", "CommandCenter ${info.version} hazır", "Yeni sürüm PC'nizden indirilecek (${Fmt.bytes(info.size)}).") {
        TextButton(onClick = { scope.launch { start(graph, context) } }) { Text("Güncelle") }
    }
}

@Composable
fun UpdateCard(graph: AppGraph) {
    val s by graph.updater.state.collectAsState()
    val pc by graph.connections.updateInfo.collectAsState()
    val scope = rememberCoroutineScope()
    val context = LocalContext.current

    SectionHeader("Uygulama güncellemesi")
    FlatCard(Modifier.fillMaxWidth()) {
        ListRow(BrandIconData.history, "Bu telefondaki sürüm: ${graph.updater.currentVersion}",
            pc?.let { "PC: ${it.pc.current}" + (it.pc.latest?.let { l -> " · GitHub'daki son sürüm $l" } ?: "") } ?: "PC'ye bağlanınca denetlenir")
        when (val st = s) {
            UpdateUiState.None -> Text("Güncel. Güncellemeler eşleştiğiniz PC üzerinden gelir; PC'de Ayarlar → Güncellemeler'de GitHub token'ı tanımlı olmalı.",
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
            is UpdateUiState.Available -> {
                Text("${st.info.version} indirilmeye hazır (${Fmt.bytes(st.info.size)}).", style = MaterialTheme.typography.bodyMedium)
                st.info.notes?.takeIf { it.isNotBlank() }?.let { Text(it.take(400), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant, modifier = Modifier.padding(top = 4.dp)) }
                Button(onClick = { scope.launch { start(graph, context) } }, modifier = Modifier.padding(top = 8.dp).heightIn(min = 48.dp)) { Text("İndir ve kur") }
            }
            is UpdateUiState.Downloading -> {
                Text("${st.info.version} PC'den indiriliyor… %${(st.progress * 100).toInt()}", style = MaterialTheme.typography.bodyMedium)
                LinearProgressIndicator(progress = { st.progress }, modifier = Modifier.fillMaxWidth().padding(top = 8.dp))
            }
            is UpdateUiState.Installing -> Text("Kuruluyor… Android onay isteyebilir.", style = MaterialTheme.typography.bodyMedium)
            is UpdateUiState.Failed -> {
                InfoBanner("warn", "Güncelleme tamamlanamadı", st.message)
                Row(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    if (st.info != null) OutlinedButton(onClick = { scope.launch { start(graph, context) } }, Modifier.heightIn(min = 48.dp)) { Text("Tekrar dene") }
                }
            }
        }
    }
}

private suspend fun start(graph: AppGraph, context: android.content.Context) {
    val updater = graph.updater
    val info = when (val s = updater.state.value) {
        is UpdateUiState.Available -> s.info
        is UpdateUiState.Failed -> s.info
        else -> null
    } ?: return
    if (!updater.canInstall()) {
        // Android, bu uygulamanın güncelleme kurmasına bir kez izin verilmesini ister.
        context.startActivity(updater.installPermissionIntent())
        return
    }
    val conn = graph.connections.state.value as? ConnState.Connected ?: return
    updater.downloadAndInstall(conn, info)
}
