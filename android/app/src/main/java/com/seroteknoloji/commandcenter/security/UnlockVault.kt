package com.seroteknoloji.commandcenter.security

import android.content.Context
import android.os.Build
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyPermanentlyInvalidatedException
import android.security.keystore.KeyProperties
import androidx.biometric.BiometricManager
import androidx.biometric.BiometricManager.Authenticators.BIOMETRIC_STRONG
import androidx.biometric.BiometricPrompt
import androidx.core.content.ContextCompat
import androidx.fragment.app.FragmentActivity
import androidx.lifecycle.withResumed
import kotlinx.coroutines.suspendCancellableCoroutine
import java.security.KeyStore
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/**
 * Telefondan kilit açma için Windows şifresi. PC başına bir Android Keystore AES-256/GCM anahtarı:
 * - Anahtar donanımda kalır ve her kullanımda güçlü biyometri (parmak izi) ister.
 * - Yeni bir parmak izi eklenirse anahtar geçersizleşir; şifre yeniden sorulur.
 * - Şifreli metin ve IV yalnızca uygulamanın özel tercih dosyasında (yedeklemeye kapalı) durur.
 */
object UnlockVault {
    private const val PREFS = "unlock_vault"
    private const val KEYSTORE = "AndroidKeyStore"

    class BiometricUnavailable(message: String) : Exception(message)
    class Cancelled : Exception("İptal edildi")
    /** Anahtar geçersizleşti (ör. yeni parmak izi eklendi): kayıt silindi, şifre yeniden girilmeli. */
    class Invalidated : Exception("Telefondaki parmak izleri değiştiği için kayıtlı şifre silindi. Şifreyi yeniden girin.")

    private fun prefs(c: Context) = c.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
    private fun alias(pcId: String) = "cc-unlock-$pcId"
    private fun keyStore() = KeyStore.getInstance(KEYSTORE).apply { load(null) }

    fun has(c: Context, pcId: String): Boolean =
        prefs(c).contains("ct_$pcId") && runCatching { keyStore().containsAlias(alias(pcId)) }.getOrDefault(false)

    fun clear(c: Context, pcId: String) {
        prefs(c).edit().remove("ct_$pcId").remove("iv_$pcId").apply()
        runCatching { keyStore().deleteEntry(alias(pcId)) }
    }

    /** Telefonda güçlü biyometri tanımlı değilse açıklayıcı metin, hazırsa null. */
    fun unavailableReason(c: Context): String? = when (BiometricManager.from(c).canAuthenticate(BIOMETRIC_STRONG)) {
        BiometricManager.BIOMETRIC_SUCCESS -> null
        BiometricManager.BIOMETRIC_ERROR_NONE_ENROLLED -> "Telefonda kayıtlı parmak izi yok. Ayarlar → Güvenlik'ten bir parmak izi ekleyin."
        BiometricManager.BIOMETRIC_ERROR_NO_HARDWARE, BiometricManager.BIOMETRIC_ERROR_HW_UNAVAILABLE ->
            "Bu telefonda kullanılabilir bir parmak izi okuyucu yok."
        BiometricManager.BIOMETRIC_ERROR_SECURITY_UPDATE_REQUIRED -> "Parmak izi için telefonun güvenlik güncellemesi gerekiyor."
        else -> "Parmak izi şu an kullanılamıyor."
    }

    /** Yeni şifreyi kaydetmek: yeni anahtar üretir, biyometri ister, şifreler ve saklar. */
    suspend fun save(activity: FragmentActivity, pcId: String, pcName: String, password: String,
                     title: String = "Şifreyi parmak izinizle koruyun", subtitle: String = "$pcName için Windows şifresi bu telefonda saklanacak") {
        unavailableReason(activity)?.let { throw BiometricUnavailable(it) }
        clear(activity, pcId)
        val cipher = Cipher.getInstance(TRANSFORM).apply { init(Cipher.ENCRYPT_MODE, newKey(pcId)) }
        val ok = authenticate(activity, cipher, title, subtitle)
        val ct = ok.doFinal(password.toByteArray(Charsets.UTF_8))
        prefs(activity).edit()
            .putString("ct_$pcId", Base64.getEncoder().encodeToString(ct))
            .putString("iv_$pcId", Base64.getEncoder().encodeToString(ok.iv))
            .apply()
    }

    /** Kayıtlı şifreyi parmak iziyle açar. */
    suspend fun open(activity: FragmentActivity, pcId: String, pcName: String,
                     title: String = "$pcName kilidini aç", subtitle: String = "Parmak izinizi okutun"): String {
        unavailableReason(activity)?.let { throw BiometricUnavailable(it) }
        val p = prefs(activity)
        val ct = Base64.getDecoder().decode(p.getString("ct_$pcId", null) ?: throw Invalidated())
        val iv = Base64.getDecoder().decode(p.getString("iv_$pcId", null) ?: throw Invalidated())
        val cipher = try {
            val key = keyStore().getKey(alias(pcId), null) as? SecretKey ?: throw Invalidated()
            Cipher.getInstance(TRANSFORM).apply { init(Cipher.DECRYPT_MODE, key, GCMParameterSpec(128, iv)) }
        } catch (e: KeyPermanentlyInvalidatedException) {
            clear(activity, pcId); throw Invalidated()
        }
        val ok = authenticate(activity, cipher, title, subtitle)
        val bytes = ok.doFinal(ct)
        return try { String(bytes, Charsets.UTF_8) } finally { bytes.fill(0) }
    }

    private const val TRANSFORM = "AES/GCM/NoPadding"

    private fun newKey(pcId: String): SecretKey {
        val spec = KeyGenParameterSpec.Builder(alias(pcId), KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
            .setKeySize(256)
            .setUserAuthenticationRequired(true)
            .setInvalidatedByBiometricEnrollment(true)
            .apply {
                if (Build.VERSION.SDK_INT >= 30) setUserAuthenticationParameters(0, KeyProperties.AUTH_BIOMETRIC_STRONG)
                else @Suppress("DEPRECATION") setUserAuthenticationValidityDurationSeconds(-1)
            }
            .build()
        return KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, KEYSTORE).apply { init(spec) }.generateKey()
    }

    private suspend fun authenticate(activity: FragmentActivity, cipher: Cipher, title: String, subtitle: String): Cipher {
        // Bildirimden gelindiğinde istek, etkinlik öne gelmeden işlenebilir; BiometricPrompt o durumda sessizce açılmaz.
        activity.lifecycle.withResumed { }
        return suspendCancellableCoroutine { cont ->
            val prompt = BiometricPrompt(activity, ContextCompat.getMainExecutor(activity), object : BiometricPrompt.AuthenticationCallback() {
                override fun onAuthenticationSucceeded(result: BiometricPrompt.AuthenticationResult) {
                    val c = result.cryptoObject?.cipher
                    if (c != null) cont.resume(c) else cont.resumeWithException(IllegalStateException("Parmak izi doğrulaması şifre anahtarını açmadı"))
                }
                override fun onAuthenticationError(code: Int, msg: CharSequence) {
                    if (!cont.isActive) return
                    val cancelled = code == BiometricPrompt.ERROR_USER_CANCELED || code == BiometricPrompt.ERROR_NEGATIVE_BUTTON || code == BiometricPrompt.ERROR_CANCELED
                    cont.resumeWithException(if (cancelled) Cancelled() else Exception(msg.toString()))
                }
                // onAuthenticationFailed: tanınmayan parmak; istem açık kalır, kullanıcı yeniden dener.
            })
            val info = BiometricPrompt.PromptInfo.Builder()
                .setTitle(title)
                .setSubtitle(subtitle)
                .setNegativeButtonText("Vazgeç")
                .setAllowedAuthenticators(BIOMETRIC_STRONG)
                .setConfirmationRequired(false)
                .build()
            prompt.authenticate(info, BiometricPrompt.CryptoObject(cipher))
            cont.invokeOnCancellation { prompt.cancelAuthentication() }
        }
    }
}
