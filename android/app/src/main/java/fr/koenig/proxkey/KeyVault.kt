package fr.koenig.proxkey

import android.content.Context
import android.security.keystore.KeyProperties
import android.security.keystore.KeyProtection
import android.util.Base64
import java.security.KeyStore
import java.security.MessageDigest
import javax.crypto.Mac
import javax.crypto.SecretKey
import javax.crypto.spec.SecretKeySpec

/**
 * Cle HMAC-SHA256 de 32 octets, importee dans l'Android Keystore (non exportable).
 * Seul l'identifiant de cle (4 premiers octets de SHA-256(cle), non secret) est garde en clair.
 * La cle n'est jamais ecrite dans un log, une preference ou un fichier.
 */
object KeyVault {
    private const val ALIAS = "pxk_hmac_v1"
    private const val PREFS = "pxk"
    private val DOMAINE = "PXK1".toByteArray(Charsets.US_ASCII)
    private val DOMAINE_VERSION = "PXKV".toByteArray(Charsets.US_ASCII)

    private fun ks(): KeyStore = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }

    fun hasKey(ctx: Context): Boolean =
        runCatching { ks().containsAlias(ALIAS) }.getOrDefault(false) && keyId(ctx) != null

    fun keyId(ctx: Context): ByteArray? =
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString("keyId", null)?.let { hexToBytes(it) }

    fun keyIdHex(ctx: Context): String? =
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString("keyId", null)

    /** Importe la cle brute puis efface le tableau. */
    fun store(ctx: Context, raw: ByteArray) {
        require(raw.size == 32) { "la cle doit faire 32 octets" }
        try {
            val id = MessageDigest.getInstance("SHA-256").digest(raw).copyOf(4)
            ks().setEntry(
                ALIAS,
                KeyStore.SecretKeyEntry(SecretKeySpec(raw, "HmacSHA256")),
                KeyProtection.Builder(KeyProperties.PURPOSE_SIGN).build()
            )
            ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
                .putString("keyId", bytesToHex(id)).apply()
        } finally {
            raw.fill(0)
        }
    }

    fun clear(ctx: Context) {
        runCatching { ks().deleteEntry(ALIAS) }
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().remove("keyId").apply()
    }

    /** Code tournant : HMAC-SHA256(cle, "PXK1" || compteur sur 4 octets big-endian), tronque a 10 octets. */
    fun tag(counter: Long): ByteArray {
        val key = ks().getKey(ALIAS, null) as SecretKey
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(key)
        mac.update(DOMAINE)
        mac.update(be4(counter))
        return mac.doFinal().copyOf(10)
    }

    /**
     * HMAC de test / vecteurs partagés (clé brute). Ne pas utiliser en production :
     * le chemin normal passe par le Keystore non exportable.
     */
    fun computeTag(rawKey: ByteArray, counter: Long): ByteArray {
        require(rawKey.size == 32)
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(rawKey, "HmacSHA256"))
        mac.update(DOMAINE)
        mac.update(be4(counter))
        return mac.doFinal().copyOf(10)
    }

    /** Marque informative version APK : HMAC-SHA256(cle, "PXKV" || compteur || versionCode BE2)[:2]. */
    fun versionMark(counter: Long, versionCode: Int): ByteArray {
        val key = ks().getKey(ALIAS, null) as SecretKey
        return finishVersionMark(key, counter, versionCode)
    }

    fun computeVersionMark(rawKey: ByteArray, counter: Long, versionCode: Int): ByteArray {
        require(rawKey.size == 32)
        return finishVersionMark(SecretKeySpec(rawKey, "HmacSHA256"), counter, versionCode)
    }

    private fun finishVersionMark(key: SecretKey, counter: Long, versionCode: Int): ByteArray {
        require(versionCode in 0..0xFFFF)
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(key)
        mac.update(DOMAINE_VERSION)
        mac.update(be4(counter))
        mac.update(byteArrayOf((versionCode ushr 8).toByte(), versionCode.toByte()))
        return mac.doFinal().copyOf(2)
    }

    /** Accepte "PXK1:<base64url sans padding>" (QR) ou 64 caracteres hexadecimaux (saisie manuelle). */
    fun parsePairing(text: String): ByteArray? {
        val brut = text.trim().replace(" ", "").replace("\n", "")
        val t = if (brut.startsWith("PXK1:")) brut else brut.replace("-", "").replace(":", "")
        return try {
            when {
                t.startsWith("PXK1:") -> Base64.decode(t.substring(5), Base64.URL_SAFE or Base64.NO_WRAP or Base64.NO_PADDING)
                t.length == 64 && t.all { it.isDigit() || it.lowercaseChar() in 'a'..'f' } -> hexToBytes(t)
                else -> null
            }?.takeIf { it.size == 32 }
        } catch (e: IllegalArgumentException) {
            null
        }
    }

    fun be4(v: Long): ByteArray = byteArrayOf(
        (v ushr 24).toByte(), (v ushr 16).toByte(), (v ushr 8).toByte(), v.toByte()
    )

    fun bytesToHex(b: ByteArray): String = b.joinToString("") { "%02x".format(it) }
    fun hexToBytes(h: String): ByteArray = ByteArray(h.length / 2) { h.substring(it * 2, it * 2 + 2).toInt(16).toByte() }
}