package com.seroteknoloji.commandcenter.security

import com.seroteknoloji.commandcenter.protocol.ProtocolInfo
import java.nio.ByteBuffer
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.MessageDigest
import java.security.PrivateKey
import java.security.PublicKey
import java.security.Signature
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.Base64
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocketFactory
import javax.net.ssl.X509TrustManager

object Base64Url {
    fun encode(b: ByteArray): String = Base64.getUrlEncoder().withoutPadding().encodeToString(b)
    fun decode(s: String): ByteArray = Base64.getUrlDecoder().decode(s)
}

/** İmzalanan bayt dizilerinin kanonik düzeni — C# SignaturePayloads ile birebir (03-guvenlik.md §3). */
object SignaturePayloads {
    fun pair(serverNonce: ByteArray, certFp: ByteArray, pairingToken: ByteArray): ByteArray =
        ProtocolInfo.PAIR_LABEL.toByteArray() + serverNonce + certFp + pairingToken

    fun auth(serverNonce: ByteArray, clientNonce: ByteArray, certFp: ByteArray, deviceId: String, ts: Long): ByteArray =
        ProtocolInfo.AUTH_LABEL.toByteArray() + serverNonce + clientNonce + certFp + deviceId.toByteArray() +
            ByteBuffer.allocate(8).putLong(ts).array()
}

object VerifyCode {
    /** HMAC-SHA256(token, pubkey ‖ fp) → ilk 4 bayt big-endian mod 10^6. PC'deki kodla aynı olmalı. */
    fun compute(pairingToken: ByteArray, devicePubkey: ByteArray, certFp: ByteArray): String {
        val mac = Mac.getInstance("HmacSHA256").apply { init(SecretKeySpec(pairingToken, "HmacSHA256")) }
        val h = mac.doFinal(devicePubkey + certFp)
        val n = (ByteBuffer.wrap(h, 0, 4).int.toLong() and 0xFFFFFFFFL) % 1_000_000
        return n.toString().padStart(6, '0')
    }
}

/** Cihaz kimliği: P-256 anahtar çifti. Android'de Keystore'da, testlerde bellekte. */
interface DeviceSigner {
    /** SubjectPublicKeyInfo (DER). */
    val publicKeySpki: ByteArray
    /** SHA256withECDSA, DER imza. */
    fun sign(data: ByteArray): ByteArray
}

class SoftwareSigner : DeviceSigner {
    private val pair = KeyPairGenerator.getInstance("EC").apply { initialize(256) }.generateKeyPair()
    override val publicKeySpki: ByteArray = pair.public.encoded
    override fun sign(data: ByteArray): ByteArray = Signature.getInstance("SHA256withECDSA").run { initSign(pair.private); update(data); sign() }
}

/**
 * Android Keystore'daki dışa aktarılamaz cihaz anahtarı (StrongBox varsa onu kullanır).
 * Anahtar telefondan çıkarılamaz; PC yalnızca açık anahtarı saklar.
 */
class KeystoreSigner(private val alias: String = "ccbridge-device") : DeviceSigner {
    private val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }

    init { if (!ks.containsAlias(alias)) generate() }

    private fun generate() {
        fun spec(strongBox: Boolean) = android.security.keystore.KeyGenParameterSpec.Builder(alias, android.security.keystore.KeyProperties.PURPOSE_SIGN)
            .setAlgorithmParameterSpec(java.security.spec.ECGenParameterSpec("secp256r1"))
            .setDigests(android.security.keystore.KeyProperties.DIGEST_SHA256)
            .apply { if (strongBox && android.os.Build.VERSION.SDK_INT >= 28) setIsStrongBoxBacked(true) }
            .build()
        val gen = KeyPairGenerator.getInstance(android.security.keystore.KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore")
        try { gen.initialize(spec(strongBox = true)); gen.generateKeyPair() }
        catch (_: Exception) { gen.initialize(spec(strongBox = false)); gen.generateKeyPair() }
    }

    private val publicKey: PublicKey get() = ks.getCertificate(alias).publicKey
    override val publicKeySpki: ByteArray get() = publicKey.encoded
    override fun sign(data: ByteArray): ByteArray {
        val key = ks.getKey(alias, null) as PrivateKey
        return Signature.getInstance("SHA256withECDSA").run { initSign(key); update(data); sign() }
    }

    fun reset() { ks.deleteEntry(alias); generate() }
}

/**
 * SPKI pinning: sertifika zinciri/CA'ya bakılmaz; yalnızca sunucu açık anahtarının SHA-256'sı QR'daki
 * parmak iziyle aynı olmalı. Eşleşmezse bağlantı kurulmaz (araya giren saldırgana karşı).
 */
class SpkiPinningTrustManager(private val expectedFp: ByteArray) : X509TrustManager {
    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) = throw CertificateException("istemci sertifikası beklenmez")
    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        val leaf = chain?.firstOrNull() ?: throw CertificateException("sertifika yok")
        val fp = MessageDigest.getInstance("SHA-256").digest(leaf.publicKey.encoded)
        if (!MessageDigest.isEqual(fp, expectedFp)) throw PinMismatchException()
    }
    override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()

    fun socketFactory(): SSLSocketFactory = SSLContext.getInstance("TLS").apply { init(null, arrayOf(this@SpkiPinningTrustManager), null) }.socketFactory
}

class PinMismatchException : CertificateException("PC'nin kimliği beklenenle eşleşmiyor")
