package com.seroteknoloji.commandcenter.ui.screens

import androidx.activity.compose.LocalActivity
import androidx.compose.material3.SnackbarHostState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.fragment.app.FragmentActivity
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.net.LogonSignIn
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch

/**
 * Ana ekran widget'larından gelen istekler. Parmak izi istemi bir ekran gerektirdiği için bu üçü uygulamayı açar:
 * "wake" PC'yi uyandırır, "unlock" Kontrol sekmesindeki kilit açmayı başlatır, "signin" açılış ekranındaki PC'ye giriş yapar.
 */
@Stable
class WidgetActions(
    private val graph: AppGraph,
    private val activity: FragmentActivity?,
    private val scope: CoroutineScope,
    private val snackbar: SnackbarHostState,
) {
    /** Giriş için şifre sorulacaksa iletişim kutusu bu akışa bağlanır. */
    var signIn by mutableStateOf<Pair<UnlockFlow, String>?>(null); private set

    fun run(kind: String) {
        scope.launch {
            val p = activeProfile() ?: run { snackbar.showSnackbar("Önce bir PC eşleştirin"); return@launch }
            when (kind) {
                "unlock" -> {
                    graph.unlockRequest.value = p.pcId
                    if (graph.connections.connected()?.profile?.pcId != p.pcId)
                        snackbar.showSnackbar("${p.pcName} bağlanınca kilit açma başlayacak")
                }
                "wake" -> {
                    val wake = WakeController(graph, scope, activity)
                    wake.start(p)
                    // Sonuç iletisi gelene ya da iş (iptal edilip) bitene kadar bekle.
                    val msg = snapshotFlow { wake.message ?: if (!wake.busy) "" else null }.filterNotNull().first()
                    if (msg.isNotEmpty()) snackbar.showSnackbar(msg)
                }
                "signin" -> {
                    if (!LogonSignIn.enabled(graph.context, p.pcId)) {
                        snackbar.showSnackbar("${p.pcName} için açılışta telefondan giriş hazır değil. PC'de bu seçeneği açıp bir kez bağlanın.")
                        return@launch
                    }
                    val flow = UnlockFlow(graph, p.pcId, p.pcName, activity, scope, { snackbar.showSnackbar(it) }, logonProfile = p)
                    signIn = flow to p.pcName
                    flow.start()
                }
            }
        }
    }

    private suspend fun activeProfile(): PcProfile? {
        (graph.connections.state.value as? ConnState.Connected)?.let { return it.profile }
        val all = graph.profiles.all()
        val id = graph.profiles.activePcId.first()
        return all.firstOrNull { it.pcId == id } ?: all.firstOrNull()
    }
}

@Composable
fun rememberWidgetActions(graph: AppGraph, snackbar: SnackbarHostState): WidgetActions {
    val activity = LocalActivity.current as? FragmentActivity
    val scope = rememberCoroutineScope()
    val actions = remember(activity) { WidgetActions(graph, activity, scope, snackbar) }
    actions.signIn?.let { (flow, name) -> UnlockPasswordDialog(flow, name) }
    return actions
}
