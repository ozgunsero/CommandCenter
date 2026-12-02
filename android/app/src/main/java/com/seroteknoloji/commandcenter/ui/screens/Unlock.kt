package com.seroteknoloji.commandcenter.ui.screens

import androidx.activity.compose.LocalActivity
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.material.icons.filled.VisibilityOff
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import androidx.fragment.app.FragmentActivity
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.net.LogonSignIn
import androidx.compose.foundation.layout.padding
import kotlinx.coroutines.delay
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.notify.Notifier
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.ErrorCodes
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.ProtocolException
import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.protocol.SessionUnlockReq
import com.seroteknoloji.commandcenter.security.UnlockVault
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.launch

/**
 * Telefondan kilit açma akışı:
 *  1. Kayıtlı şifre yoksa Windows şifresi sorulur → parmak iziyle şifrelenip saklanır.
 *  2. Kayıtlıysa parmak iziyle açılır.
 *  3. Şifre PC'ye (session.unlock) gider; PC onu kilit ekranına iletir.
 * Windows şifreyi reddederse kayıt silinir ve şifre yeniden sorulur.
 */
@Stable
class UnlockFlow(
    private val graph: AppGraph,
    private val pcId: String,
    private val pcName: String,
    private val activity: FragmentActivity?,
    private val scope: CoroutineScope,
    private val notify: suspend (String) -> Unit,
    /** Doluysa PC açılış ekranındadır: istek CommandCenter yerine oturum açma hizmetine gider. */
    private val logonProfile: PcProfile? = null,
) {
    var askPassword by mutableStateOf(false)
    var error by mutableStateOf<String?>(null)
    var busy by mutableStateOf(false)
    var stored by mutableStateOf(UnlockVault.has(graph.context, pcId))

    fun start() {
        if (busy) return
        val a = activity ?: return
        UnlockVault.unavailableReason(a)?.let { msg -> scope.launch { notify(msg) }; return }
        if (!UnlockVault.has(a, pcId)) { stored = false; error = null; askPassword = true; return }
        scope.launch {
            busy = true
            try { send(UnlockVault.open(a, pcId, pcName)) }
            catch (e: UnlockVault.Invalidated) { stored = false; error = e.message; askPassword = true }
            catch (_: UnlockVault.Cancelled) { }
            catch (e: Exception) { notify(e.message ?: "Kilit açılamadı") }
            finally { busy = false }
        }
    }

    fun submit(password: String) {
        val a = activity ?: return
        if (busy || password.isEmpty()) return
        scope.launch {
            busy = true
            try {
                UnlockVault.save(a, pcId, pcName, password)
                stored = true
                askPassword = false
                error = null
                send(password)
            }
            catch (_: UnlockVault.Cancelled) { }
            catch (e: Exception) { if (askPassword) error = e.message else notify(e.message ?: "Kilit açılamadı") }
            finally { busy = false }
        }
    }

    fun forget() {
        UnlockVault.clear(graph.context, pcId)
        stored = false
        scope.launch { notify("$pcName için kayıtlı Windows şifresi silindi") }
    }

    private suspend fun send(password: String) {
        try {
            val logon = logonProfile
            if (logon != null) {
                LogonSignIn.unlock(logon, graph.signer, password)
                notify("$pcName oturumu açılıyor; birkaç saniye içinde bağlanılacak")
                delay(4000)
                graph.connections.retryNow()
            } else {
                graph.connections.call<SessionUnlockReq, Empty>(Ops.SESSION_UNLOCK, SessionUnlockReq(password), 40_000)
                Notifier.clearLocked(graph.context, pcId)
                notify("$pcName kilidi açıldı")
            }
        } catch (e: ProtocolException) {
            when (e.code) {
                ErrorCodes.WRONG_PASSWORD -> {
                    UnlockVault.clear(graph.context, pcId)
                    stored = false
                    error = "Windows bu şifreyi kabul etmedi. Microsoft hesabı şifrenizi (PIN değil) yeniden girin."
                    askPassword = true
                }
                ErrorCodes.NOT_LOCKED -> { Notifier.clearLocked(graph.context, pcId); notify("$pcName zaten kilitli değil") }
                LogonSignIn.ALREADY_SIGNED_IN -> { notify(e.message ?: ""); graph.connections.retryNow() }
                else -> notify(e.message ?: "Kilit açılamadı")
            }
        }
    }
}

@Composable
fun rememberUnlockFlow(graph: AppGraph, c: ConnState.Connected, snackbar: SnackbarHostState): UnlockFlow {
    val activity = LocalActivity.current as? FragmentActivity
    val scope = rememberCoroutineScope()
    return remember(c.profile.pcId, activity) { UnlockFlow(graph, c.profile.pcId, c.profile.pcName, activity, scope, { snackbar.showSnackbar(it) }) }
}

/**
 * PC'ye ulaşılamadığında (açılış ekranında olabilir): telefondan giriş. PC bağlıyken "açılışta telefondan giriş hazır"
 * dediyse gösterilir (kayıtlı şifre yoksa basınca sorulur); sonuç iletisi düğmenin altında yazar.
 */
@Composable
fun LogonSignInRow(graph: AppGraph, profile: PcProfile, modifier: Modifier = Modifier) {
    if (!LogonSignIn.enabled(graph.context, profile.pcId)) return
    val activity = LocalActivity.current as? FragmentActivity
    val scope = rememberCoroutineScope()
    var message by remember(profile.pcId) { mutableStateOf<String?>(null) }
    val flow = remember(profile.pcId, activity) {
        UnlockFlow(graph, profile.pcId, profile.pcName, activity, scope, { message = it }, logonProfile = profile)
    }
    Column(modifier.padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
        FilledTonalButton(onClick = { message = null; flow.start() }, enabled = !flow.busy,
            modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp), shape = RoundedCornerShape(8.dp)) {
            if (flow.busy) CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
            else BrandIcon(BrandIconData.unlock, size = 20.dp)
            Spacer(Modifier.width(8.dp))
            Text("Telefondan giriş yap", maxLines = 1)
        }
        Text(message ?: "PC açılış ekranında bekliyorsa (yeniden başladıysa) oturumu buradan açabilirsiniz.",
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
    UnlockPasswordDialog(flow, profile.pcName)
}

/** Güç bölümünün üstündeki "Kilit aç" kartı. */
@Composable
fun UnlockSection(c: ConnState.Connected, flow: UnlockFlow, locked: Boolean) {
    val muted = MaterialTheme.colorScheme.onSurfaceVariant
    when {
        Scopes.UNLOCK !in c.scopes -> Text(
            "Telefondan kilit açma bu cihaz için kapalı. PC'de Cihazlar → İzinler'den 'Kilit açma'yı açabilirsiniz.",
            style = MaterialTheme.typography.bodySmall, color = muted)
        "unlock" !in c.caps -> Text(
            "Telefondan kilit açma PC'de kapalı. PC'de Ayarlar → Güvenlik → Telefondan kilit açma.",
            style = MaterialTheme.typography.bodySmall, color = muted)
        else -> Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
            val label = if (locked) "Kilidi aç · PC kilitli" else "Kilidi aç"
            val modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp).semantics { contentDescription = label }
            val content: @Composable () -> Unit = {
                if (flow.busy) CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
                else BrandIcon(BrandIconData.unlock, size = 20.dp)
                Spacer(Modifier.width(8.dp))
                Text(label, maxLines = 1)
            }
            if (locked) Button(onClick = flow::start, enabled = !flow.busy, modifier = modifier, shape = RoundedCornerShape(8.dp)) { content() }
            else FilledTonalButton(onClick = flow::start, enabled = !flow.busy, modifier = modifier, shape = RoundedCornerShape(8.dp)) { content() }
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(if (flow.stored) "Windows şifresi bu telefonda parmak izinizle korunuyor." else "İlk kullanımda Windows şifreniz sorulur.",
                    style = MaterialTheme.typography.bodySmall, color = muted, modifier = Modifier.weight(1f))
                if (flow.stored) TextButton(onClick = flow::forget) { Text("Şifreyi sil") }
            }
        }
    }
}

@Composable
fun UnlockPasswordDialog(flow: UnlockFlow, pcName: String) {
    if (!flow.askPassword) return
    var password by remember { mutableStateOf("") }
    var visible by remember { mutableStateOf(false) }
    AlertDialog(
        onDismissRequest = { if (!flow.busy) { flow.askPassword = false; flow.error = null } },
        icon = { BrandIcon(BrandIconData.unlock, size = 28.dp) },
        title = { Text("$pcName kilidini aç") },
        text = {
            Column(verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Text("Windows'a girerken kullandığınız Microsoft hesabı ya da yerel hesap şifresini girin. Windows Hello PIN'i burada çalışmaz.",
                    style = MaterialTheme.typography.bodyMedium)
                OutlinedTextField(
                    value = password, onValueChange = { password = it; flow.error = null },
                    label = { Text("Windows şifresi") },
                    singleLine = true,
                    enabled = !flow.busy,
                    isError = flow.error != null,
                    supportingText = { Text(flow.error ?: "Şifre bu telefonda parmak izinizle korunarak saklanır; PC'de saklanmaz.") },
                    visualTransformation = if (visible) VisualTransformation.None else PasswordVisualTransformation(),
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password, imeAction = ImeAction.Done, autoCorrectEnabled = false),
                    keyboardActions = KeyboardActions(onDone = { flow.submit(password) }),
                    trailingIcon = {
                        IconButton(onClick = { visible = !visible }) {
                            Icon(if (visible) Icons.Filled.VisibilityOff else Icons.Filled.Visibility, if (visible) "Şifreyi gizle" else "Şifreyi göster")
                        }
                    },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
        },
        confirmButton = {
            Button(onClick = { flow.submit(password) }, enabled = password.isNotEmpty() && !flow.busy) {
                if (flow.busy) { CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp); Spacer(Modifier.width(8.dp)) }
                Text("Kaydet ve kilidi aç")
            }
        },
        dismissButton = { TextButton(onClick = { flow.askPassword = false; flow.error = null }, enabled = !flow.busy) { Text("Vazgeç") } },
    )
}
