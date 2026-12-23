package com.seroteknoloji.commandcenter.ui.screens

import androidx.activity.compose.BackHandler
import androidx.compose.animation.core.tween
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.isImeVisible
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDropDown
import androidx.compose.material.icons.filled.Check
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.transfer.TransferStatus
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.CardShape
import com.seroteknoloji.commandcenter.ui.components.StatusPill
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.shell.CompactHeightDp
import com.seroteknoloji.commandcenter.ui.shell.NavEntry
import com.seroteknoloji.commandcenter.ui.shell.NavPages
import com.seroteknoloji.commandcenter.ui.shell.ShellLayout
import com.seroteknoloji.commandcenter.ui.shell.ShellNav
import com.seroteknoloji.commandcenter.ui.shell.ShellStrip
import com.seroteknoloji.commandcenter.ui.shell.StripButton
import com.seroteknoloji.commandcenter.ui.shell.allBadge
import com.seroteknoloji.commandcenter.ui.shell.pageBadge
import com.seroteknoloji.commandcenter.ui.shell.usesRail
import com.seroteknoloji.commandcenter.ui.widgets.WidgetPage
import com.seroteknoloji.commandcenter.ui.widgets.pageIcon
import kotlin.math.abs
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch

/** Gezinmenin son öğesi: "Tümü" ekranı. Düzendeki sayfalardan bağımsızdır, her zaman bulunur. */
private const val AllPages = "_all"

fun stateLabel(s: ConnState): Pair<String, String> = when (s) {
    is ConnState.Connected -> "ok" to "Bağlı · ${Fmt.transport(s.transport)}"
    is ConnState.Connecting -> "active" to "Bağlanıyor"
    is ConnState.Offline -> "neutral" to "Çevrimdışı"
    is ConnState.Rejected -> "critical" to "Yeniden eşleştirin"
    is ConnState.Paused -> "neutral" to "Beklemede"
    ConnState.NoProfile -> "neutral" to "PC yok"
}

/** Durumun ait olduğu PC. */
private val ConnState.pc: PcProfile? get() = when (this) {
    is ConnState.Connected -> profile
    is ConnState.Connecting -> profile
    is ConnState.Offline -> profile
    is ConnState.Rejected -> profile
    is ConnState.Paused -> profile
    ConnState.NoProfile -> null
}

/**
 * Sabit kabuk: üst bilgi (PC, durum, Güç), gezinme ve "Tümü" düzenden bağımsızdır; ortadaki sayfalar PC'de dizilen
 * widget'lardan oluşur. Düzen boş, PC kapalı ya da erişim kaldırılmış olsa da güç, PC'yi açma, kilit açma ve ayarlara ulaşılır.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun HomeScreen(graph: AppGraph, actions: PcActions, snackbar: SnackbarHostState, onAddPc: () -> Unit, onAllRemoved: () -> Unit) {
    val state by graph.connections.state.collectAsState()
    val profiles by graph.profiles.profiles.collectAsState(initial = null)
    LaunchedEffect(state, profiles) { if (state == ConnState.NoProfile && profiles?.isEmpty() == true) onAllRemoved() }
    val layout by graph.layout.collectAsState()
    // Saklı düzen okunana kadar (bir iki kare) boş zemin: hazır düzen görünüp sonra değişmesin.
    val pages = layout?.pages ?: return Surface(Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.surface) { }

    val pager = rememberPagerState { pages.size }
    val current = pager.currentPage.coerceIn(pages.indices)
    var all by rememberSaveable { mutableStateOf(false) }
    var settings by rememberSaveable { mutableStateOf<SettingsSection?>(null) }
    var expanded by rememberSaveable { mutableStateOf<String?>(null) }           // "sayfa/widget": sayfayı kaplayan widget
    var hiddenUpdate by rememberSaveable { mutableStateOf<String?>(null) }   // şeritte değil burada: şerit her bağlantı kopuşunda kalkar
    val alerts by graph.connections.alerts.collectAsState()
    val transfers by remember {   // yalnızca sayı değişince: ilerleme her değiştiğinde kabuk yeniden çizilmesin
        graph.transfers.items.map { all -> all.count { it.status == TransferStatus.SENDING || it.status == TransferStatus.QUEUED } }.distinctUntilChanged()
    }.collectAsState(initial = 0)
    val update by graph.updater.state.collectAsState()
    val lock by graph.lockState.collectAsState()
    val scope = rememberCoroutineScope()
    val saved = rememberSaveableStateHolder()
    // Bağlantı durumundaki profil, bağlanma başlarken alınmış bir kopyadır; MAC ve modem ayarı sonradan kaydedilmiş olabilir.
    val profile = state.pc?.let { pc -> profiles?.firstOrNull { it.pcId == pc.pcId } ?: pc }

    // Yeniden denerken (Offline ↔ Connecting) son neden ve düğmeler yerinde kalır; ilk bağlanmada şerit çıkıp sayfayı zıplatmaz.
    var lastReason by remember(profile?.pcId) { mutableStateOf<String?>(null) }
    LaunchedEffect(state) {
        when (val s = state) { is ConnState.Offline -> lastReason = s.reason; is ConnState.Connecting -> {}; else -> lastReason = null }
    }
    val problem = when (val s = state) { is ConnState.Offline -> s.reason; is ConnState.Rejected -> s.reason; is ConnState.Connecting -> lastReason; else -> null }

    val selectPc: (String) -> Unit = { scope.launch { graph.profiles.setActive(it) } }
    fun openPage(i: Int) {
        // Komşu sayfa kayarak gelir; uzak sayfaya geçerken aradakiler açılıp PC'ye boşuna istek göndermesin.
        if (!all && abs(i - current) == 1) scope.launch { pager.animateScrollToPage(i, animationSpec = tween(200)) } else pager.requestScrollToPage(i)
        all = false
    }
    BackHandler(all) { all = false }

    val badges = pages.map { pageBadge(it, alerts.size, transfers) }
    val entries = pages.take(NavPages).mapIndexed { i, p -> NavEntry(p.id, p.title, pageIcon(p.icon), badges[i]) } +
        NavEntry(AllPages, "Tümü", BrandIconData.pages, allBadge(badges.drop(NavPages), update.version != null))
    val selected = if (all || current >= NavPages) AllPages else pages[current].id

    Surface(Modifier.fillMaxSize(), color = MaterialTheme.colorScheme.surface) {
        BoxWithConstraints {
            val rail = usesRail(maxWidth.value, maxHeight.value)
            val compact = maxHeight.value < CompactHeightDp
            // Klavye açıkken alt çubuk, kısa pencerede üst bilgi ve ray da gizlenir: kalan yer yazılan alana verilir.
            val ime = WindowInsets.isImeVisible && settings == null
            val chrome = !(ime && compact)
            ShellLayout(
                rail = rail,
                switcher = { if (chrome) PcSwitcher(state, profile, profiles.orEmpty(), onSelect = selectPc, onAddPc = onAddPc) },
                power = { if (chrome) PowerButton(actions, profile) },
                strip = {
                    if (chrome) {
                        if (problem != null && profile != null) ConnectionStrip(state, problem, profile, actions, onRetry = graph.connections::retryNow, onPair = onAddPc)
                        else if (!all && state is ConnState.Connected) UpdateStrip(graph, hiddenUpdate, onHide = { hiddenUpdate = it }, onDetails = { settings = SettingsSection.Update })
                    }
                },
                nav = { if (chrome && (rail || !ime)) ShellNav(rail, entries, selected) { id -> if (id == AllPages) all = true else openPage(pages.indexOfFirst { it.id == id }) } },
                snackbar = { SnackbarHost(snackbar, Modifier.imePadding()) },
                page = {
                    saved.SaveableStateProvider(if (all) AllPages else "pages") {
                        if (all) AllPagesScreen(profiles.orEmpty(), profile?.pcId, pages, current, badges, update.version,
                            onSelectPc = selectPc, onAddPc = onAddPc, onOpenPage = ::openPage, onOpenSettings = { settings = it })
                        else HorizontalPager(pager, key = { pages[it].id }, userScrollEnabled = !ime && expanded?.startsWith(pages[current].id + "/") != true) { i ->
                            val p = pages[i]
                            WidgetPage(p, graph, state, snackbar, expandedId = expanded?.takeIf { i == current && it.startsWith(p.id + "/") }?.substringAfter('/'),
                                onExpand = { id -> expanded = id?.let { p.id + "/" + it } })
                        }
                    }
                },
            )
        }
    }
    PowerSheet(graph, actions, state, profile, lock?.locked, onOpenSettings = { settings = SettingsSection.Pc })
    SettingsSheet(graph, actions, settings, profile, state, snackbar, onClose = { settings = null })
}

@Composable
private fun PcSwitcher(state: ConnState, profile: PcProfile?, profiles: List<PcProfile>, onSelect: (String) -> Unit, onAddPc: () -> Unit) {
    var open by remember { mutableStateOf(false) }
    val (role, label) = stateLabel(state)
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    Box {
        Row(Modifier.heightIn(min = 48.dp).clip(CardShape).clickable(role = Role.Button) { open = true }
            .semantics { contentDescription = "Etkin PC: ${profile?.pcName ?: "yok"}, $label. PC değiştir" }.padding(horizontal = 8.dp),
            verticalAlignment = Alignment.CenterVertically) {
            // Uzun ad kısalır; durum metni her zaman tam görünür.
            Text(profile?.pcName ?: "PC", style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
            Icon(Icons.Filled.ArrowDropDown, null, tint = muted)
            Spacer(Modifier.width(4.dp))
            StatusPill(role, label)
        }
        DropdownMenu(open, onDismissRequest = { open = false }) {
            profiles.forEach { p ->
                val current = p.pcId == profile?.pcId
                DropdownMenuItem(text = { Text(p.pcName) }, leadingIcon = { BrandIcon(BrandIconData.devices, size = 20.dp) },
                    trailingIcon = if (current) ({ Icon(Icons.Filled.Check, "Etkin") }) else null,
                    onClick = { open = false; if (!current) onSelect(p.pcId) })
            }
            HorizontalDivider()
            DropdownMenuItem(text = { Text("PC ekle") }, leadingIcon = { BrandIcon(BrandIconData.pair, size = 20.dp) }, onClick = { open = false; onAddPc() })
        }
    }
}

/** Her sayfada görünen sabit düğme. Süren kilit açma ya da uyandırma isteği burada dönen göstergeyle belli olur. */
@Composable
private fun PowerButton(actions: PcActions, profile: PcProfile?) {
    val busy = profile != null && actions.busy(profile.pcId)
    FilledTonalButton(onClick = actions::show, enabled = profile != null, modifier = Modifier.semantics { if (busy) stateDescription = "İşlem sürüyor" }) {
        if (busy) CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp) else BrandIcon(BrandIconData.power, size = 20.dp)
        Spacer(Modifier.width(8.dp))
        Text("Güç", maxLines = 1)
    }
}

/** Bağlantı yokken: neden (dokununca tamamı), yeniden deneme ve PC'yi açma kısayolu. */
@Composable
private fun ConnectionStrip(state: ConnState, reason: String, profile: PcProfile, actions: PcActions, onRetry: () -> Unit, onPair: () -> Unit) {
    var details by remember { mutableStateOf(false) }
    val rejected = state is ConnState.Rejected
    val wake = remember(actions, profile.pcId) { actions.waker(profile.pcId) }
    BoxWithConstraints {
        val roomy = maxWidth >= 300.dp * LocalDensity.current.fontScale   // dar üst bilgide ya da büyük yazıda "PC'yi aç" düşer; hemen yanındaki Güç'te durur
        ShellStrip(BrandIconData.alert, warn = true, text = wake.message?.takeIf { wake.busy } ?: reason, onDetails = { details = true }) {
            if (rejected) StripButton("Eşleştir", onClick = onPair)
            else {
                if (roomy && profile.wakeMac != null) StripButton("PC'yi aç", enabled = !wake.busy) { actions.wake(profile) }
                StripButton("Tekrar dene", onClick = onRetry)
            }
        }
    }
    if (details) AlertDialog(
        onDismissRequest = { details = false },
        title = { Text(if (rejected) "Erişim kaldırılmış" else "PC'ye ulaşılamıyor") },
        text = {
            Text(listOfNotNull(
                if (rejected) reason else "$reason. Telefon ve PC aynı ağda mı, PC'de CommandCenter açık mı? USB kablosuyla da bağlanabilirsiniz.",
                (state as? ConnState.Connecting)?.detail, wake.message).joinToString("\n\n"))
        },
        confirmButton = {
            TextButton(onClick = { details = false; if (rejected) onPair() else onRetry() }) { Text(if (rejected) "Eşleştir" else "Tekrar dene") }
        },
        dismissButton = { TextButton(onClick = { details = false }) { Text("Kapat") } },
    )
}
