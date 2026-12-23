package com.seroteknoloji.commandcenter.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.material3.adaptive.currentWindowAdaptiveInfo
import androidx.compose.material3.adaptive.navigationsuite.NavigationSuiteScaffold
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.window.core.layout.WindowSizeClass
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.StatusPill
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.widgets.DefaultLayout
import com.seroteknoloji.commandcenter.ui.widgets.WidgetPage
import com.seroteknoloji.commandcenter.ui.widgets.pageIcon
import kotlinx.coroutines.launch

/** Widget sayfalarından bağımsız, her zaman bulunan sayfa. */
private const val PcsPage = "_pcs"

/** compact: 1, medium: 2, expanded: 3 düzey (ızgara sütunları ve iki bölmeli yerleşim için). */
@Composable
fun widthLevel(): Int {
    val c = currentWindowAdaptiveInfo().windowSizeClass
    return when {
        c.isWidthAtLeastBreakpoint(WindowSizeClass.WIDTH_DP_EXPANDED_LOWER_BOUND) -> 3
        c.isWidthAtLeastBreakpoint(WindowSizeClass.WIDTH_DP_MEDIUM_LOWER_BOUND) -> 2
        else -> 1
    }
}

fun stateLabel(s: ConnState): Pair<String, String> = when (s) {
    is ConnState.Connected -> "ok" to "Bağlı · ${Fmt.transport(s.transport)}"
    is ConnState.Connecting -> "active" to s.detail
    is ConnState.Offline -> "neutral" to "Çevrimdışı"
    is ConnState.Rejected -> "critical" to "Yeniden eşleştirin"
    is ConnState.Paused -> "neutral" to "Beklemede"
    ConnState.NoProfile -> "neutral" to "PC yok"
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun HomeScreen(graph: AppGraph, snackbar: SnackbarHostState, onAddPc: () -> Unit, onAllRemoved: () -> Unit) {
    val pages = DefaultLayout.pages
    var tab by rememberSaveable { mutableStateOf(pages.first().id) }
    val state by graph.connections.state.collectAsState()
    val profiles by graph.profiles.profiles.collectAsState(initial = emptyList())
    val scope = rememberCoroutineScope()

    LaunchedEffect(state) { if (state == ConnState.NoProfile && profiles.isEmpty()) onAllRemoved() }

    NavigationSuiteScaffold(navigationSuiteItems = {
        pages.forEach { p -> item(selected = tab == p.id, onClick = { tab = p.id }, icon = { BrandIcon(pageIcon(p.icon), size = 22.dp) }, label = { Text(p.title) }) }
        item(selected = tab == PcsPage, onClick = { tab = PcsPage }, icon = { BrandIcon(BrandIconData.devices, size = 22.dp) }, label = { Text("PC'ler") })
    }) {
        Scaffold(
            topBar = {
                TopAppBar(
                    colors = TopAppBarDefaults.topAppBarColors(containerColor = MaterialTheme.colorScheme.surface),
                    title = {
                        var open by remember { mutableStateOf(false) }
                        val (role, label) = stateLabel(state)
                        val profile = when (val s = state) {
                            is ConnState.Connected -> s.profile; is ConnState.Connecting -> s.profile; is ConnState.Offline -> s.profile
                            is ConnState.Rejected -> s.profile; is ConnState.Paused -> s.profile; else -> null
                        }
                        TextButton(onClick = { open = true }, modifier = Modifier.semantics { contentDescription = "Etkin PC: ${profile?.pcName}, $label. PC değiştir" }) {
                            Column(horizontalAlignment = Alignment.Start) {
                                Row(verticalAlignment = Alignment.CenterVertically) {
                                    Text(profile?.pcName ?: "PC", style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.onSurface, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                    if (profiles.size > 1) Icon(Icons.Filled.ArrowDropDown, null, tint = MaterialTheme.colorScheme.onSurfaceVariant)
                                }
                                StatusPill(role, label)
                            }
                        }
                        DropdownMenu(open, onDismissRequest = { open = false }) {
                            profiles.forEach { p ->
                                DropdownMenuItem(text = { Text(p.pcName) }, leadingIcon = { BrandIcon(BrandIconData.devices, size = 20.dp) },
                                    onClick = { open = false; scope.launch { graph.profiles.setActive(p.pcId) } })
                            }
                            HorizontalDivider()
                            DropdownMenuItem(text = { Text("PC ekle") }, leadingIcon = { BrandIcon(BrandIconData.pair, size = 20.dp) }, onClick = { open = false; onAddPc() })
                        }
                    },
                )
            },
            snackbarHost = { SnackbarHost(snackbar) },
        ) { pad ->
            Column(Modifier.fillMaxSize().padding(pad)) {
                val page = pages.firstOrNull { it.id == tab }
                if (page == null) PcsTab(graph, state, snackbar, onAddPc)
                else {
                    OfflineNotice(state, graph, onOpenPcs = { tab = PcsPage })
                    WidgetPage(page, graph, state, snackbar)
                }
            }
        }
    }
}

@Composable
fun OfflineNotice(state: ConnState, graph: AppGraph, onOpenPcs: (() -> Unit)? = null) {
    val (title, body) = when (state) {
        is ConnState.Offline -> "PC'ye ulaşılamıyor" to "${state.reason}. Telefon ve PC aynı ağda mı, PC'de CommandCenter açık mı? USB kablosuyla da bağlanabilirsiniz."
        is ConnState.Rejected -> "Erişim kaldırılmış" to state.reason
        is ConnState.Connecting -> "Bağlanıyor" to state.detail
        is ConnState.Paused -> "Beklemede" to "Uygulama arka plandayken bağlantı kapatılır."
        else -> return
    }
    // PC yeniden başlayıp açılış ekranında bekliyorsa: telefondan ilk giriş. Bağlantı denemeleri sırasında
    // (Offline ↔ Connecting) düğme kaybolmasın ve yeri değişmesin: uyarının üstünde, tek çağrı noktasında (süren istek
    // durum değişince iptal olmaz).
    val logonProfile = when (state) {
        is ConnState.Offline -> state.profile
        is ConnState.Connecting -> state.profile
        else -> null
    }
    Column {
        if (logonProfile != null) WakeRow(graph, logonProfile, Modifier.padding(top = 16.dp))
        if (logonProfile != null) LogonSignInRow(graph, logonProfile, Modifier.padding(top = 16.dp))
        com.seroteknoloji.commandcenter.ui.components.InfoBanner(
            if (state is ConnState.Connecting) "active" else "warn", title, body, Modifier.padding(16.dp),
            action = {
                when (state) {
                    is ConnState.Offline -> TextButton(onClick = { graph.connections.retryNow() }) { Text("Tekrar dene") }
                    is ConnState.Rejected -> onOpenPcs?.let { TextButton(onClick = it) { Text("PC'ler") } }
                    else -> {}
                }
            },
        )
    }
}

@Composable
fun RowSpacer() = Spacer(Modifier.width(8.dp))

val GridSpacing = Arrangement.spacedBy(12.dp)
