package com.seroteknoloji.commandcenter.ui.screens

import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.material.icons.filled.VisibilityOff
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import androidx.fragment.app.FragmentActivity
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.net.LogonSignIn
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
import com.seroteknoloji.commandcenter.ui.shell.FormDialog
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
    val pcName: String,
    private val activity: FragmentActivity?,
    private val scope: CoroutineScope,
    private val notify: suspend (String) -> Unit,
    /** Şifre kabul edildi (sonuç iletisinden hemen önce). */
    private val onUnlocked: () -> Unit = {},
) {
    /** Doluysa PC açılış ekranındadır: istek CommandCenter yerine oturum açma hizmetine gider. */
    private var logonProfile: PcProfile? = null
    var askPassword by mutableStateOf(false)
    var error by mutableStateOf<String?>(null)
    var busy by mutableStateOf(false)
    var stored by mutableStateOf(UnlockVault.has(graph.context, pcId))

    fun start(logon: PcProfile? = null) {
        if (busy) return
        logonProfile = logon
        val a = activity ?: return
        UnlockVault.unavailableReason(a)?.let { msg -> scope.launch { notify(msg) }; return }
        if (!UnlockVault.has(a, pcId)) { stored = false; error = null; askPassword = true; return }
        busy = true   // launch'tan önce: art arda iki istek iki parmak izi istemi açmasın
        scope.launch {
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
        busy = true
        scope.launch {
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
                onUnlocked()
                notify("$pcName oturumu açılıyor; birkaç saniye içinde bağlanılacak")
                delay(4000)
                graph.connections.retryNow()
            } else {
                graph.connections.call<SessionUnlockReq, Empty>(Ops.SESSION_UNLOCK, SessionUnlockReq(password), 40_000)
                Notifier.clearLocked(graph.context, pcId)
                onUnlocked()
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

/** Bağlı PC'nin kilidi bu telefondan açılamıyorsa nedeni. */
fun unlockProblem(scopes: List<String>, caps: List<String>): String? = when {
    Scopes.UNLOCK !in scopes -> "Telefondan kilit açma bu cihaz için kapalı. PC'de Cihazlar → İzinler'den 'Kilit açma'yı açabilirsiniz."
    "unlock" !in caps -> "Telefondan kilit açma PC'de kapalı. PC'de Ayarlar → Güvenlik → Telefondan kilit açma."
    else -> null
}

@Composable
fun UnlockPasswordDialog(flow: UnlockFlow, pcName: String) {
    if (!flow.askPassword) return
    var password by remember { mutableStateOf("") }
    var visible by remember { mutableStateOf(false) }
    val dismiss = { if (!flow.busy) { flow.askPassword = false; flow.error = null } }
    FormDialog("$pcName kilidini aç", onDismiss = dismiss, buttons = {
        TextButton(onClick = dismiss, enabled = !flow.busy) { Text("Vazgeç") }
        Button(onClick = { flow.submit(password) }, enabled = password.isNotEmpty() && !flow.busy) {
            if (flow.busy) { CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp); Spacer(Modifier.width(8.dp)) }
            Text("Kaydet ve kilidi aç")
        }
    }) {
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
}
