package com.seroteknoloji.commandcenter.ui.screens

import androidx.activity.compose.LocalActivity
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.material.icons.filled.VisibilityOff
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.Stable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import androidx.fragment.app.FragmentActivity
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.data.PcProfile
import com.seroteknoloji.commandcenter.net.KeeneticClient
import com.seroteknoloji.commandcenter.net.RouterException
import com.seroteknoloji.commandcenter.net.Wake
import com.seroteknoloji.commandcenter.security.UnlockVault
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.SectionHeader
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** Modem şifresinin UnlockVault'taki anahtarı (Windows şifresinden ayrı). */
internal fun routerVaultId(pcId: String) = "router-$pcId"

/**
 * "PC'yi aç": önce yerel ağa uyandırma paketi (evdeyken yeter), modem ayarlıysa ardından Keenetic üzerinden.
 * Sonra birkaç kez yeniden bağlanmayı dener; PC açılınca bağlantı kendiliğinden kurulur.
 */
@Stable
class WakeController(private val graph: AppGraph, private val scope: CoroutineScope, private val activity: FragmentActivity?) {
    var busy by mutableStateOf(false); private set
    var message by mutableStateOf<String?>(null)

    fun start(p: PcProfile) {
        val mac = p.wakeMac ?: run { message = "PC'nin MAC adresi bilinmiyor. PC'ler → Ayrıntılar → Uzaktan açma."; return }
        if (busy) return
        busy = true
        message = null
        scope.launch {
            try {
                val broadcasts = p.hosts.mapNotNull { if (it.kind == "vpn") null else Wake.broadcastFor(it.addr) }
                runCatching { Wake.sendMagicPacket(mac, broadcasts) }
                val viaRouter = p.routerUrl != null && p.routerLogin != null && UnlockVault.has(graph.context, routerVaultId(p.pcId))
                if (viaRouter) {
                    val act = activity ?: throw RouterException("Parmak izi istemi açılamadı")
                    val pw = UnlockVault.open(act, routerVaultId(p.pcId), p.pcName, "Modem üzerinden PC'yi aç", "${p.pcName} için modem şifresi")
                    KeeneticClient(p.routerUrl!!, p.routerLogin!!, pw).wake(mac)
                }
                message = (if (viaRouter) "Modem uyandırma komutunu aldı." else "Uyandırma sinyali yerel ağa gönderildi.") +
                    " PC genelde 30–60 saniyede açılır; açılınca bağlantı kendiliğinden kurulur."
                // Açılış süresince bağlantıyı sık dene (normal geri çekilme 15 sn'ye kadar çıkar).
                repeat(12) { delay(10_000); graph.connections.retryNow() }
            } catch (e: UnlockVault.Cancelled) {
                message = null
            } catch (e: UnlockVault.Invalidated) {
                message = "Telefondaki parmak izleri değiştiği için modem şifresi silindi. PC'ler → Ayrıntılar → Uzaktan açma'dan yeniden girin."
            } catch (e: Exception) {
                message = e.message ?: "PC açılamadı"
            } finally {
                busy = false
            }
        }
    }
}

/** Bağlantı yokken, uyarının üstünde: "PC'yi aç". MAC bilinmiyorsa görünmez. */
@Composable
fun WakeRow(graph: AppGraph, stateProfile: PcProfile, modifier: Modifier = Modifier) {
    // Bağlantı durumundaki profil, bağlanma döngüsü başladığında alınmış bir kopyadır; MAC/modem ayarı sonradan
    // kaydedilmiş olabilir. Bu yüzden güncel kaydı okuruz.
    val all by graph.profiles.profiles.collectAsState(initial = null)
    val profile = all?.firstOrNull { it.pcId == stateProfile.pcId } ?: stateProfile
    if (profile.wakeMac == null) return
    val activity = LocalActivity.current as? FragmentActivity
    val scope = rememberCoroutineScope()
    val wake = remember(profile.pcId, activity) { WakeController(graph, scope, activity) }
    Column(modifier.padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
        FilledTonalButton(onClick = { wake.start(profile) }, enabled = !wake.busy,
            modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp), shape = RoundedCornerShape(8.dp)) {
            if (wake.busy) CircularProgressIndicator(Modifier.size(20.dp), strokeWidth = 2.dp)
            else BrandIcon(BrandIconData.power, size = 20.dp)
            Spacer(Modifier.width(8.dp))
            Text("PC'yi aç", maxLines = 1)
        }
        val remote = profile.routerUrl != null
        Text(wake.message ?: if (remote) "PC kapalıysa modem üzerinden uyandırılır; evde ya da dışarıda çalışır."
                             else "PC kapalıysa uyandırır (yalnızca aynı ağdayken). Dışarıdan açmak için PC'ler → Ayrıntılar → Uzaktan açma.",
            style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
    }
}

/** PC ayrıntılarında: MAC ve Keenetic modem ayarları. */
@Composable
fun WakeSettingsCard(graph: AppGraph, p: PcProfile, snackbar: SnackbarHostState) {
    val activity = LocalActivity.current as? FragmentActivity
    val scope = rememberCoroutineScope()
    var mac by remember(p.pcId) { mutableStateOf(p.wakeMac.orEmpty()) }
    var url by remember(p.pcId) { mutableStateOf(p.routerUrl.orEmpty()) }
    var login by remember(p.pcId) { mutableStateOf(p.routerLogin.orEmpty()) }
    var password by remember(p.pcId) { mutableStateOf("") }
    var visible by remember { mutableStateOf(false) }
    var stored by remember(p.pcId) { mutableStateOf(UnlockVault.has(graph.context, routerVaultId(p.pcId))) }
    var error by remember { mutableStateOf<String?>(null) }
    var saving by remember { mutableStateOf(false) }
    val wake = remember(p.pcId, activity) { WakeController(graph, scope, activity) }
    val muted = MaterialTheme.colorScheme.onSurfaceVariant

    SectionHeader("Uzaktan açma")
    FlatCard(Modifier.fillMaxWidth()) {
        Text("PC kapalıyken telefondan açar (Wake-on-LAN). Evdeyken sinyal doğrudan gider; dışarıdayken Keenetic modeminiz uyandırır.",
            style = MaterialTheme.typography.bodySmall, color = muted)
        OutlinedTextField(mac, { mac = it; error = null }, label = { Text("PC'nin Ethernet MAC adresi") }, placeholder = { Text("f0:2f:74:1c:2c:2b") },
            singleLine = true, isError = error != null && Wake.normalizeMac(mac) == null,
            supportingText = { Text("PC bağlıyken uygulama bunu kendisi öğrenir.") },
            keyboardOptions = KeyboardOptions(capitalization = KeyboardCapitalization.None, autoCorrectEnabled = false),
            modifier = Modifier.fillMaxWidth().padding(top = 8.dp))
        OutlinedTextField(url, { url = it; error = null }, label = { Text("Modem adresi (KeenDNS)") }, placeholder = { Text("ad.keenetic.link") },
            singleLine = true, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri, autoCorrectEnabled = false),
            modifier = Modifier.fillMaxWidth())
        OutlinedTextField(login, { login = it; error = null }, label = { Text("Modem kullanıcı adı") }, singleLine = true,
            keyboardOptions = KeyboardOptions(capitalization = KeyboardCapitalization.None, autoCorrectEnabled = false),
            modifier = Modifier.fillMaxWidth().padding(top = 8.dp))
        OutlinedTextField(password, { password = it; error = null },
            label = { Text(if (stored) "Modem şifresi (değiştirmek için)" else "Modem şifresi") }, singleLine = true,
            supportingText = { Text(if (stored) "Kayıtlı şifre parmak izinizle korunuyor." else "Bu telefonda parmak izinizle korunarak saklanır.") },
            visualTransformation = if (visible) VisualTransformation.None else PasswordVisualTransformation(),
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password, imeAction = ImeAction.Done, autoCorrectEnabled = false),
            trailingIcon = {
                IconButton(onClick = { visible = !visible }) {
                    Icon(if (visible) Icons.Filled.VisibilityOff else Icons.Filled.Visibility, if (visible) "Şifreyi gizle" else "Şifreyi göster")
                }
            },
            modifier = Modifier.fillMaxWidth())
        Text("Öneri: Keenetic'te yalnızca bu iş için ayrı bir kullanıcı açın ve yönetici şifrenizi burada kullanmayın.",
            style = MaterialTheme.typography.bodySmall, color = muted)
        error?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.error, modifier = Modifier.padding(top = 4.dp)) }

        Row(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            OutlinedButton(enabled = !saving, modifier = Modifier.heightIn(min = 48.dp), onClick = {
                val m = if (mac.isBlank()) null else Wake.normalizeMac(mac)
                when {
                    mac.isNotBlank() && m == null -> { error = "MAC adresi aa:bb:cc:dd:ee:ff biçiminde olmalı"; return@OutlinedButton }
                    url.isNotBlank() && KeeneticClient.normalizeUrl(url) == null -> { error = "Modem adresi geçersiz"; return@OutlinedButton }
                    url.isNotBlank() && login.isBlank() -> { error = "Modem kullanıcı adını girin"; return@OutlinedButton }
                    url.isNotBlank() && password.isEmpty() && !stored -> { error = "Modem şifresini girin"; return@OutlinedButton }
                }
                saving = true
                scope.launch {
                    try {
                        val normalizedUrl = KeeneticClient.normalizeUrl(url)?.toString()?.trimEnd('/')
                        if (url.isNotBlank() && password.isNotEmpty()) {
                            val act = activity ?: throw IllegalStateException("Parmak izi istemi açılamadı")
                            UnlockVault.save(act, routerVaultId(p.pcId), p.pcName, password, "Modem şifresini parmak izinizle koruyun", "${p.pcName} uzaktan açma")
                            stored = true
                            password = ""
                        }
                        if (url.isBlank()) { UnlockVault.clear(graph.context, routerVaultId(p.pcId)); stored = false }
                        graph.profiles.setWake(p.pcId, m, normalizedUrl, login.trim())
                        snackbar.showSnackbar("Uzaktan açma ayarları kaydedildi")
                    } catch (e: UnlockVault.Cancelled) {
                    } catch (e: Exception) {
                        error = e.message ?: "Kaydedilemedi"
                    } finally { saving = false }
                }
            }) { Text("Kaydet") }
            OutlinedButton(enabled = !wake.busy && p.wakeMac != null, modifier = Modifier.heightIn(min = 48.dp), onClick = { wake.start(p) }) {
                if (wake.busy) CircularProgressIndicator(Modifier.size(16.dp), strokeWidth = 2.dp) else Text("Şimdi aç")
            }
            if (stored) TextButton(onClick = {
                UnlockVault.clear(graph.context, routerVaultId(p.pcId)); stored = false
                scope.launch { snackbar.showSnackbar("Modem şifresi silindi") }
            }) { Text("Şifreyi sil") }
        }
        wake.message?.let { Text(it, style = MaterialTheme.typography.bodySmall, color = muted, modifier = Modifier.padding(top = 4.dp)) }
    }
}
