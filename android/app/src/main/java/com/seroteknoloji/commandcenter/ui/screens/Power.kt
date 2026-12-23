package com.seroteknoloji.commandcenter.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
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
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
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
    PowerChoice("lock", "Kilitle", BrandIconData.lock, null),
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

/** Güç penceresinin içeriği: öne çıkan eylem, diğerleri ve eksik eylemlerin nedeni. */
data class PowerPanel(val primary: PanelAction?, val others: List<PanelAction>, val notes: List<String>)

/** [locked] null: PC kilit durumunu bildirmedi (açık bir PC'ye bağlanınca olağan durum budur). */
fun powerPanel(connected: Boolean, locked: Boolean?, scopes: List<String>, caps: List<String>, canWake: Boolean, canSignIn: Boolean): PowerPanel {
    if (!connected) {
        val actions = listOfNotNull(PanelAction.Wake.takeIf { canWake }, PanelAction.SignIn.takeIf { canSignIn })
        return PowerPanel(actions.firstOrNull(), actions.drop(1), if (canWake) emptyList() else listOf(WakeNeedsMac))
    }
    val problem = unlockProblem(scopes, caps).takeIf { locked != false }
    val allowed = Scopes.POWER_CONTROL in scopes
    val unlock = PanelAction.Unlock.takeIf { locked != false && problem == null }
    val commands = if (!allowed) emptyList() else PowerChoices.filter { it.action != "lock" || locked != true }.map { PanelAction.Command(it) }
    val primary = if (locked == true) unlock else commands.firstOrNull { it.choice.action == "lock" }
    return PowerPanel(primary, (listOfNotNull(unlock) + commands).filter { it != primary },
        listOfNotNull(problem, "Güç komutları bu cihaz için kapalı. PC'de Cihazlar → İzinler'den açılabilir.".takeIf { !allowed }))
}

/** Kabuktaki "Güç" penceresi. Akışlar [PcActions]'ta yaşar: pencere kapansa da sürer. */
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
        val button: @Composable (PanelAction, Boolean, Modifier) -> Unit = { a, primary, m ->
            when (a) {
                PanelAction.Unlock -> PanelButton(BrandIconData.unlock, "Kilidi aç", primary, flow.busy, m) { c?.let(actions::unlock) }
                PanelAction.Wake -> PanelButton(BrandIconData.power, "PC'yi aç", primary, wake.busy, m) { actions.wake(profile) }
                PanelAction.SignIn -> PanelButton(BrandIconData.unlock, "Telefondan giriş yap", primary, flow.busy, m) { actions.signIn(profile) }
                is PanelAction.Command -> PanelButton(a.choice.icon, a.choice.label, primary, false, m) {
                    if (a.choice.confirm == null) actions.power(a.choice) else confirm = a.choice
                }
            }
        }

        Row(Modifier.fillMaxWidth().padding(start = 16.dp, end = 4.dp).heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically) {
            Text("Güç · ${profile.pcName}", style = MaterialTheme.typography.titleMedium, maxLines = 1, overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f).semantics { heading() })
            if (c != null && locked == true) StatusPill("warn", "Kilitli") else stateLabel(state).let { (role, label) -> StatusPill(role, label) }
            IconButton(onClick = actions::close) { Icon(Icons.Filled.Close, "Güç penceresini kapat") }
        }
        BoxWithConstraints {
            // Yatayda dört düğme yan yana: pencere kaydırmadan sığar. Beş düğme (kilit durumu bilinmiyor) üçerli dizilir.
            val columns = if (maxWidth < 480.dp) 2 else if (panel.others.size > 4) 3 else 4
            Column(Modifier.verticalScroll(rememberScrollState()).padding(start = 16.dp, end = 16.dp, bottom = 8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                panel.primary?.let { button(it, true, Modifier.fillMaxWidth()) }
                val rows = panel.others.chunked(columns)
                rows.forEach { row ->
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        row.forEach { button(it, false, Modifier.weight(1f)) }
                        if (rows.size > 1) repeat(columns - row.size) { Spacer(Modifier.weight(1f)) }
                    }
                }

                val results = listOfNotNull(wake.message.takeIf { c == null }, actions.message)
                results.forEach { Text(it, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite }) }
                if (c == null && results.isEmpty()) {
                    if (profile.wakeMac != null) Text(
                        if (profile.routerUrl != null) "PC kapalıysa modem üzerinden uyandırılır; evde ya da dışarıda çalışır."
                        else "PC kapalıysa uyandırır (yalnızca aynı ağdayken). Dışarıdan açmak için PC'ler → Ayrıntılar → Uzaktan açma.", style = small, color = muted)
                    if (PanelAction.SignIn == panel.primary || PanelAction.SignIn in panel.others)
                        Text("PC açılış ekranında bekliyorsa (yeniden başladıysa) oturumu buradan açabilirsiniz.", style = small, color = muted)
                }
                panel.notes.forEach { Text(it, style = small, color = muted) }
                if (c == null && profile.wakeMac == null) OutlinedButton(onClick = { actions.close(); onOpenPcs() }, Modifier.heightIn(min = 48.dp)) { Text("PC ayarlarını aç") }

                val asksPassword = listOf(PanelAction.Unlock, PanelAction.SignIn).any { it == panel.primary || it in panel.others }
                if (flow.stored) Row(verticalAlignment = Alignment.CenterVertically) {
                    Text("Windows şifresi bu telefonda parmak izinizle korunuyor.", style = small, color = muted, modifier = Modifier.weight(1f))
                    TextButton(onClick = flow::forget, Modifier.heightIn(min = 48.dp), enabled = !flow.busy) { Text("Şifreyi sil") }
                }
                else if (asksPassword) Text("Kilit açma ve giriş için ilk kullanımda Windows şifreniz sorulur.", style = small, color = muted)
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

@Composable
private fun PanelButton(icon: BrandIconDef, label: String, primary: Boolean, busy: Boolean, modifier: Modifier, onClick: () -> Unit) {
    val content: @Composable () -> Unit = {
        if (busy) CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
        else BrandIcon(icon, size = 20.dp, tint = if (primary) LocalContentColor.current else null)
        Spacer(Modifier.width(8.dp))
        Text(label, maxLines = 2, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center)
    }
    val m = modifier.heightIn(min = 56.dp)
    val padding = PaddingValues(horizontal = 12.dp, vertical = 4.dp)
    if (primary) Button(onClick, m, enabled = !busy, shape = CardShape, contentPadding = padding) { content() }
    else OutlinedButton(onClick, m, enabled = !busy, shape = CardShape, contentPadding = padding) { content() }
}
