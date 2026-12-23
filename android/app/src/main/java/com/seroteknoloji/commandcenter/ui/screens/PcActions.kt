package com.seroteknoloji.commandcenter.ui.screens

import androidx.activity.compose.LocalActivity
import androidx.compose.material3.SnackbarHostState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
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
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch

/**
 * PC'yi açma, kilit açma, açılışta giriş ve güç komutları. Uygulamanın kökünde yaşar: Güç penceresi kapansa, sayfa ya da
 * bağlantı durumu değişse de süren istek iptal olmaz ve sonucu görülür. Bildirim ve ana ekran widget'larından gelen
 * istekler de buradan geçer; parmak izi istemi bir ekran gerektirdiği için onlar uygulamayı açar.
 */
@Stable
class PcActions(
    private val graph: AppGraph,
    private val activity: FragmentActivity?,
    private val scope: CoroutineScope,
    private val snackbar: SnackbarHostState,
) {
    /** Güç penceresi açık mı. */
    var open by mutableStateOf(false); private set
    /** Pencere açıkken gelen son sonuç (Snackbar pencerenin arkasında kalırdı). */
    var message by mutableStateOf<String?>(null); private set
    /** Son başlatılan kilit açma ya da giriş akışı: şifre sorulacaksa iletişim kutusu buna bağlanır. */
    var current by mutableStateOf<UnlockFlow?>(null); private set

    private val flows = HashMap<String, UnlockFlow>()
    private val wakers = HashMap<String, WakeController>()

    fun flow(p: PcProfile) = flows.getOrPut(p.pcId) {
        UnlockFlow(graph, p.pcId, p.pcName, activity, scope, ::say, onUnlocked = { open = false })
    }
    fun waker(pcId: String) = wakers.getOrPut(pcId) { WakeController(graph, scope, activity) }
    fun busy(pcId: String) = current?.busy == true || waker(pcId).busy

    fun show() {
        message = null
        wakers.values.forEach { if (!it.busy) it.message = null }   // önceki denemeden kalan sonuç
        open = true
    }
    fun close() { open = false }

    private fun say(text: String) { if (open) message = text else scope.launch { snackbar.showSnackbar(text) } }

    /** Onayı alınmış güç komutu. */
    fun power(p: PowerChoice) {
        open = false
        scope.launch {
            try {
                power(graph, p.action)
                say(if (p.action == "lock") "PC kilitlendi" else "${p.label} komutu gönderildi")
            }
            catch (e: CancellationException) { throw e }
            catch (e: Exception) { say(e.message ?: "İşlem başarısız") }
        }
    }

    fun unlock(c: ConnState.Connected) {
        message = null
        unlockProblem(c.scopes, c.caps)?.let { say(it); return }
        current = flow(c.profile).also { it.start() }
    }

    fun signIn(p: PcProfile) {
        message = null
        if (!LogonSignIn.enabled(graph.context, p.pcId))
            return say("${p.pcName} için açılışta telefondan giriş hazır değil. PC'de bu seçeneği açıp bir kez bağlanın.")
        current = flow(p).also { it.start(logon = p) }
    }

    fun wake(p: PcProfile) {
        val w = waker(p.pcId)
        w.start(p)
        scope.launch {
            // Sonuç iletisi gelene ya da iş (iptal edilip) bitene kadar bekle. Pencere açıksa ileti orada yazar.
            val msg = snapshotFlow { w.message ?: if (!w.busy) "" else null }.filterNotNull().first()
            if (msg.isNotEmpty() && !open) snackbar.showSnackbar(msg)
        }
    }

    /** Ana ekran widget'ından: "wake" (PC'yi aç), "unlock" (kilit aç) ya da "signin" (açılış ekranında giriş). */
    fun run(kind: String) {
        scope.launch {
            val p = activeProfile() ?: run { snackbar.showSnackbar("Önce bir PC eşleştirin"); return@launch }
            when (kind) {
                "unlock" -> {
                    graph.unlockRequest.value = p.pcId
                    if (graph.connections.connected()?.profile?.pcId != p.pcId)
                        snackbar.showSnackbar("${p.pcName} bağlanınca kilit açma başlayacak")
                }
                "wake" -> wake(p)
                "signin" -> signIn(p)
            }
        }
    }

    /** Bekleyen "kilidi aç" isteğini PC bağlanınca karşılar. */
    suspend fun serveUnlockRequests() = graph.unlockRequest.combine(graph.connections.state) { id, s ->
        if (id != null && s is ConnState.Connected) id to s else null
    }.filterNotNull().collect { (id, c) ->
        if (!graph.unlockRequest.compareAndSet(id, null)) return@collect
        if (id == c.profile.pcId) unlock(c) else say("Bildirim başka bir PC için; önce o PC'ye geçin")
    }

    private suspend fun activeProfile(): PcProfile? {
        (graph.connections.state.value as? ConnState.Connected)?.let { return it.profile }
        val all = graph.profiles.all()
        val id = graph.profiles.activePcId.first()
        return all.firstOrNull { it.pcId == id } ?: all.firstOrNull()
    }
}

@Composable
fun rememberPcActions(graph: AppGraph, snackbar: SnackbarHostState): PcActions {
    val activity = LocalActivity.current as? FragmentActivity
    val scope = rememberCoroutineScope()
    val actions = remember(activity) { PcActions(graph, activity, scope, snackbar) }
    LaunchedEffect(actions) { actions.serveUnlockRequests() }
    actions.current?.let { UnlockPasswordDialog(it, it.pcName) }
    return actions
}
