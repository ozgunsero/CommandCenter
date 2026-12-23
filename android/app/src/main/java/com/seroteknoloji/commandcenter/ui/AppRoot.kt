package com.seroteknoloji.commandcenter.ui

import androidx.compose.material3.SnackbarHostState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.remember
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.rememberNavController
import androidx.navigation.toRoute
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.Incoming
import com.seroteknoloji.commandcenter.data.PairingLink
import com.seroteknoloji.commandcenter.ui.screens.HomeScreen
import com.seroteknoloji.commandcenter.ui.screens.PairingScreen
import com.seroteknoloji.commandcenter.ui.screens.ScannerScreen
import com.seroteknoloji.commandcenter.ui.screens.WelcomeScreen
import com.seroteknoloji.commandcenter.ui.screens.rememberPcActions
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.serialization.Serializable

/** Tipli rotalar. */
sealed interface Route {
    @Serializable data object Welcome : Route
    @Serializable data object Home : Route
    @Serializable data object Scan : Route
    @Serializable data class Pair(val uri: String) : Route
}

@Composable
fun AppRoot(graph: AppGraph, incoming: SharedFlow<Incoming>) {
    val nav = rememberNavController()
    val profiles by graph.profiles.profiles.collectAsState(initial = null)
    val snackbar = remember { SnackbarHostState() }

    // Profil yükleninceye kadar bekle; ilk açılışta profil yoksa karşılama ekranı.
    val list = profiles ?: return

    val actions = rememberPcActions(graph, snackbar)
    LaunchedEffect(Unit) {
        incoming.collect { item ->
            when (item) {
                is Incoming.Link -> nav.navigate(Route.Pair(item.uri)) { launchSingleTop = true }
                is Incoming.Unlock -> graph.unlockRequest.value = item.pcId
                is Incoming.WidgetAction -> actions.run(item.kind)
                is Incoming.Share -> {
                    val active = graph.connections.state.value.let { (it as? com.seroteknoloji.commandcenter.net.ConnState.Connected)?.profile }
                        ?: graph.profiles.all().firstOrNull()
                    if (active == null) snackbar.showSnackbar("Önce bir PC eşleştirin")
                    else {
                        val n = graph.transfers.enqueue(item.uris, active.pcId, "share")
                        snackbar.showSnackbar("$n dosya ${active.pcName} için kuyruğa eklendi")
                    }
                }
            }
        }
    }

    // Başlangıç ekranı bir kez belirlenir; eşleştirme sonrası profil eklenince grafik sıfırlanmaz (onay ekranı görünür kalır).
    val start: Route = remember { if (list.isEmpty()) Route.Welcome else Route.Home }
    NavHost(nav, startDestination = start) {
        composable<Route.Welcome> {
            WelcomeScreen(onScan = { nav.navigate(Route.Scan) }, onLink = { nav.navigate(Route.Pair(it)) })
        }
        composable<Route.Home> {
            HomeScreen(graph, actions, snackbar, onAddPc = { nav.navigate(Route.Scan) }, onAllRemoved = {
                nav.navigate(Route.Welcome) { popUpTo(Route.Home) { inclusive = true } }
            })
        }
        composable<Route.Scan> {
            ScannerScreen(onBack = { nav.popBackStack() }, onCode = { code ->
                nav.navigate(Route.Pair(code)) { popUpTo(Route.Scan) { inclusive = true } }
            })
        }
        composable<Route.Pair> { entry ->
            val uri = entry.toRoute<Route.Pair>().uri
            // Ekran açıkken yeni kod taranırsa eşleştirme baştan başlar.
            key(uri) {
                PairingScreen(graph, PairingLink.parse(uri),
                    onDone = { nav.navigate(Route.Home) { popUpTo(nav.graph.id) { inclusive = true } } },
                    onRescan = { nav.navigate(Route.Scan) { popUpTo(entry.destination.id) { inclusive = true } } },
                    onBack = { if (!nav.popBackStack()) nav.navigate(if (list.isEmpty()) Route.Welcome else Route.Home) })
            }
        }
    }
}
