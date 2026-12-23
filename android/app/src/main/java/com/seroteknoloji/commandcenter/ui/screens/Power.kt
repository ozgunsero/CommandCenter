package com.seroteknoloji.commandcenter.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.net.LogonSignIn
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.PowerAction
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.ui.components.CardShape
import com.seroteknoloji.commandcenter.ui.components.StatusPill
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus

/** Güç komutları: widget düzeninden bağımsızdır; kabuktaki sabit Güç düğmesinden açılır. */
data class PowerChoice(val action: String, val label: String, val icon: BrandIconDef, val confirm: String?)

val PowerChoices = listOf(
    PowerChoice("lock", "Kilitle", BrandIconData.lockClosed, null),
    PowerChoice("sleep", "Uyku", BrandIconData.sleep, "PC uyku moduna geçsin mi? Açık işler kaybolmaz ama bağlantı kopar."),
    PowerChoice("restart", "Yeniden başlat", BrandIconData.restart, "PC 10 saniye sonra yeniden başlatılacak. Kaydedilmemiş işler kaybolabilir. PC'de 'shutdown /a' ile iptal edilebilir."),
    PowerChoice("shutdown", "Kapat", BrandIconData.power, "PC 10 saniye sonra kapatılacak. Kaydedilmemiş işler kaybolabilir."),
    PowerChoice("signout", "Oturumu kapat", BrandIconData.signout, "Windows oturumu hemen kapatılacak. Açık uygulamalar kapanır."),
)

suspend fun power(graph: AppGraph, action: String) {
    graph.connections.call<PowerAction, Empty>(Ops.POWER_ACTION, PowerAction(action, confirm = true, delayS = if (action in setOf("restart", "shutdown")) 10 else null))
}

sealed interface PanelAction {
    data object Unlock : PanelAction
    data object Wake : PanelAction
    data object SignIn : PanelAction
    data class Command(val choice: PowerChoice) : PanelAction
}

/** Menüdeki bir düğme. [blocked]: şu an neden kullanılamadığı; null ise kullanılabilir. */
data class PanelItem(val action: PanelAction, val label: String, val icon: BrandIconDef, val blocked: String?)

/** Güç menüsü: düğmeler her durumda aynı yerdedir. [cards] çiftler hâlinde sıralıdır (aç/kapat, giriş/oturumu kapat, kilidi aç/kilitle, uyku/yeniden başlat). */
data class PowerPanel(val cards: List<PanelItem>, val suggested: PanelAction?, val notes: List<String>)

private const val NeedsConnection = "PC'ye bağlanınca kullanılır."
private const val PowerDenied = "Güç komutları bu cihaz için kapalı. PC'de Cihazlar → İzinler'den açılabilir."
private const val SignInNotReady = "Açılışta telefondan giriş hazır değil. PC'de bu seçeneği açıp bir kez bağlanın."

/** [locked] null: PC kilit durumunu bildirmedi (açık bir PC'ye bağlanınca olağan durum budur). */
fun powerPanel(connected: Boolean, locked: Boolean?, scopes: List<String>, caps: List<String>, canWake: Boolean, canSignIn: Boolean): PowerPanel {
    val denied = if (!connected) NeedsConnection else PowerDenied.takeIf { Scopes.POWER_CONTROL !in scopes }
    val unlockProblem = unlockProblem(scopes, caps).takeIf { connected && locked != false }
    fun command(action: String, blocked: String? = denied) =
        PowerChoices.first { it.action == action }.let { PanelItem(PanelAction.Command(it), it.label, it.icon, blocked) }

    val wake = PanelItem(PanelAction.Wake, "PC'yi aç", BrandIconData.wake, if (connected) "PC zaten açık." else WakeNeedsMac.takeIf { !canWake })
    val signIn = PanelItem(PanelAction.SignIn, "Giriş yap", BrandIconData.signin, when {
        !connected -> SignInNotReady.takeIf { !canSignIn }
        locked == true -> "PC'de oturum açık ama kilitli. 'Kilidi aç'ı kullanın."
        else -> "PC'de oturum zaten açık."
    })
    val unlock = PanelItem(PanelAction.Unlock, "Kilidi aç", BrandIconData.unlock, when {
        !connected -> NeedsConnection
        locked == false -> "PC kilitli değil."
        else -> unlockProblem
    })
    val lock = command("lock", denied ?: "PC zaten kilitli.".takeIf { locked == true })
    return PowerPanel(
        cards = listOf(wake, command("shutdown"), signIn, command("signout"), unlock, lock, command("sleep"), command("restart")),
        suggested = (if (!connected) listOf(wake, signIn) else if (locked == true) listOf(unlock) else listOf(lock)).firstOrNull { it.blocked == null }?.action,
        notes = listOfNotNull(WakeNeedsMac.takeIf { !connected && !canWake }, unlockProblem, denied.takeIf { connected }),
    )
}

/** Kabuktaki Güç düğmesine basınca alttan kayarak açılan menü. Akışlar [PcActions]'ta yaşar: pencere kapansa da sürer. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun PowerSheet(graph: AppGraph, actions: PcActions, state: ConnState, profile: PcProfile?, locked: Boolean?, onOpenPcs: () -> Unit) {
    val sheet = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    var shown by remember { mutableStateOf(false) }
    LaunchedEffect(actions.open) {
        if (actions.open) { if (shown) sheet.show() else shown = true }
        else { if (shown) sheet.hide(); shown = false }
    }
    var confirm by remember { mutableStateOf<PowerChoice?>(null) }

    if (shown && profile != null) ModalBottomSheet(onDismissRequest = actions::close, sheetState = sheet, sheetMaxWidth = 600.dp, dragHandle = null) {
        val c = state as? ConnState.Connected
        val panel = powerPanel(c != null, locked, c?.scopes.orEmpty(), c?.caps.orEmpty(), canWake = profile.wakeMac != null,
            canSignIn = state !is ConnState.Rejected && LogonSignIn.enabled(graph.context, profile.pcId))
        val flow = remember(actions, profile.pcId) { actions.flow(profile) }
        val wake = remember(actions, profile.pcId) { actions.waker(profile.pcId) }
        val muted = MaterialTheme.colorScheme.onSurfaceVariant
        val small = MaterialTheme.typography.bodySmall
        // Soluk düğmeye dokununca nedeni yazar; bağlantı ya da kilit durumu değişince silinir.
        var reason by remember(c != null, locked) { mutableStateOf<String?>(null) }
        val press: (PanelItem) -> Unit = { item ->
            reason = item.blocked
            if (item.blocked == null) when (val a = item.action) {
                PanelAction.Unlock -> c?.let(actions::unlock)
                PanelAction.Wake -> actions.wake(profile)
                PanelAction.SignIn -> actions.signIn(profile)
                is PanelAction.Command -> if (a.choice.confirm == null) actions.power(a.choice) else confirm = a.choice
            }
        }
        val usable: (PanelAction) -> Boolean = { a -> panel.cards.any { it.action == a && it.blocked == null } }
        val busy: (PanelItem) -> Boolean = { item ->
            item.blocked == null && when (item.action) {
                PanelAction.Unlock, PanelAction.SignIn -> flow.busy
                PanelAction.Wake -> wake.busy
                is PanelAction.Command -> false
            }
        }

        Row(Modifier.fillMaxWidth().padding(start = 16.dp, end = 4.dp).heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically) {
            Text("Güç · ${profile.pcName}", style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f).semantics { heading() })
            if (c != null && locked == true) StatusPill("warn", "Kilitli") else stateLabel(state).let { (role, label) -> StatusPill(role, label) }
            IconButton(onClick = actions::close) { Icon(Icons.Filled.Close, "Güç penceresini kapat") }
        }
        BoxWithConstraints {
            // 2×4 kart: dikeyde iki sütun, yatayda dört. Çiftler dikeyde yan yana, yatayda alt alta durur.
            val rows = if (maxWidth < 480.dp) panel.cards.chunked(2) else listOf(panel.cards.filterIndexed { i, _ -> i % 2 == 0 }, panel.cards.filterIndexed { i, _ -> i % 2 == 1 })
            Column(Modifier.verticalScroll(rememberScrollState()).padding(start = 16.dp, end = 16.dp, bottom = 8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                rows.forEach { row ->
                    Row(Modifier.fillMaxWidth().height(IntrinsicSize.Min), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        row.forEach { PanelCard(it, it.action == panel.suggested, busy(it), Modifier.weight(1f).fillMaxHeight()) { press(it) } }
                    }
                }
                val results = listOfNotNull(wake.message.takeIf { c == null }, actions.message, reason?.takeIf { it !in panel.notes })
                results.forEach { Text(it, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite }) }
                if (c == null && results.isEmpty()) {
                    if (profile.wakeMac != null) Text(
                        if (profile.routerUrl != null) "PC kapalıysa modem üzerinden uyandırılır; evde ya da dışarıda çalışır."
                        else "PC kapalıysa uyandırır (yalnızca aynı ağdayken). Dışarıdan açmak için PC'ler → Ayrıntılar → Uzaktan açma.", style = small, color = muted)
                    if (usable(PanelAction.SignIn))
                        Text("PC açılış ekranında bekliyorsa (yeniden başladıysa) oturumu buradan açabilirsiniz.", style = small, color = muted)
                }
                panel.notes.forEach { Text(it, style = small, color = muted) }
                if (c == null && profile.wakeMac == null) OutlinedButton(onClick = { actions.close(); onOpenPcs() }, Modifier.heightIn(min = 48.dp)) { Text("PC ayarlarını aç") }

                if (flow.stored) Row(verticalAlignment = Alignment.CenterVertically) {
                    Text("Windows şifresi bu telefonda parmak izinizle korunuyor.", style = small, color = muted, modifier = Modifier.weight(1f))
                    TextButton(onClick = flow::forget, Modifier.heightIn(min = 48.dp), enabled = !flow.busy) { Text("Şifreyi sil") }
                }
                else if (usable(PanelAction.Unlock) || usable(PanelAction.SignIn)) Text("Kilit açma ve giriş için ilk kullanımda Windows şifreniz sorulur.", style = small, color = muted)
            }
        }
    }

    confirm?.let { p ->
        AlertDialog(
            onDismissRequest = { confirm = null },
            icon = { BrandIcon(p.icon, size = 28.dp) },
            title = { Text("${p.label}?") },
            text = { Text(p.confirm.orEmpty()) },
            confirmButton = {
                Button(onClick = { confirm = null; actions.power(p) }, colors = ButtonDefaults.buttonColors(containerColor = LocalStatus.current.warn)) { Text(p.label) }
            },
            dismissButton = { TextButton(onClick = { confirm = null }) { Text("Vazgeç") } },
        )
    }
}

/** Kullanılamayan düğme soluktur ama dokunulabilir: neden kullanılamadığını yazar. */
private fun Modifier.blockedState(item: PanelItem) =
    if (item.blocked == null) this else alpha(0.45f).semantics { stateDescription = "Şu an kullanılamaz" }

@Composable
private fun PanelCard(item: PanelItem, suggested: Boolean, busy: Boolean, modifier: Modifier, onClick: () -> Unit) {
    val colors = MaterialTheme.colorScheme
    Surface(onClick, modifier.heightIn(min = 72.dp).blockedState(item).semantics { role = Role.Button }, enabled = !busy, shape = CardShape,
        color = if (suggested) colors.primary else colors.surfaceContainerHigh, contentColor = if (suggested) colors.onPrimary else colors.onSurface) {
        Column(Modifier.padding(horizontal = 8.dp, vertical = 10.dp), verticalArrangement = Arrangement.spacedBy(6.dp, Alignment.CenterVertically), horizontalAlignment = Alignment.CenterHorizontally) {
            if (busy) CircularProgressIndicator(Modifier.size(24.dp), color = LocalContentColor.current, strokeWidth = 2.dp)
            else BrandIcon(item.icon, size = 24.dp, tint = if (suggested) LocalContentColor.current else null)
            Text(item.label, style = MaterialTheme.typography.labelLarge, maxLines = 2, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center)
        }
    }
}
