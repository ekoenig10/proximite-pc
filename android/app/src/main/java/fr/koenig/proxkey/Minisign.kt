package fr.koenig.proxkey

import android.util.Base64
import org.bouncycastle.crypto.params.Ed25519PublicKeyParameters
import org.bouncycastle.crypto.signers.Ed25519Signer
import java.nio.charset.StandardCharsets
import java.security.MessageDigest

/**
 * Vérification compatible minisign (algo « Ed », Ed25519).
 * Commentaire de confiance attendu : « {fileName} {version} ».
 */
object Minisign {
    fun verify(
        data: ByteArray,
        minisigText: String,
        publicKeyBase64: String,
        expectedFileName: String,
        expectedVersion: String,
    ) {
        val (keyId, pk) = parsePublicKey(publicKeyBase64)
        val lines = minisigText.replace("\r\n", "\n").split('\n').filter { it.isNotEmpty() }
        require(lines.size >= 4) { "Fichier .minisig incomplet" }
        val sigLine = if (lines[0].startsWith("untrusted comment:")) 1 else 0
        require(sigLine + 3 <= lines.size) { "Fichier .minisig incomplet" }

        val sigBlob = Base64.decode(lines[sigLine].trim(), Base64.DEFAULT)
        val globalSig = Base64.decode(lines[sigLine + 2].trim(), Base64.DEFAULT)
        require(sigBlob.size == 2 + 8 + 64) { "Blob de signature minisign invalide" }
        require(sigBlob[0] == 'E'.code.toByte() && sigBlob[1] == 'd'.code.toByte()) {
            "Algorithme de signature non supporté (Ed requis)"
        }
        require(globalSig.size == 64) { "Signature globale invalide" }

        val sigKeyId = sigBlob.copyOfRange(2, 10)
        require(MessageDigest.isEqual(sigKeyId, keyId)) { "Identifiant de clé minisign différent" }

        val signature = sigBlob.copyOfRange(10, 74)
        val trustedLine = lines[sigLine + 1]
        require(trustedLine.startsWith("trusted comment:")) { "Commentaire de confiance manquant" }
        val trusted = trustedLine.removePrefix("trusted comment:").trim()
        val expected = "$expectedFileName $expectedVersion"
        require(trusted == expected) { "Commentaire de confiance refusé (attendu « $expected »)" }

        verifyEd25519(pk, data, signature)

        val globalMsg = signature + trusted.toByteArray(StandardCharsets.UTF_8)
        verifyEd25519(pk, globalMsg, globalSig)
    }

    fun parsePublicKey(pubFileOrLine: String): Pair<ByteArray, ByteArray> {
        val line = pubFileOrLine.replace("\r\n", "\n").lineSequence()
            .map { it.trim() }
            .firstOrNull { it.isNotEmpty() && !it.startsWith("untrusted comment:") }
            ?: pubFileOrLine.trim()
        val raw = Base64.decode(line, Base64.DEFAULT)
        require(raw.size == 2 + 8 + 32) { "Clé publique minisign invalide" }
        require(raw[0] == 'E'.code.toByte() && raw[1] == 'd'.code.toByte()) {
            "Clé publique : algo Ed requis"
        }
        return raw.copyOfRange(2, 10) to raw.copyOfRange(10, 42)
    }

    private fun verifyEd25519(publicKey: ByteArray, message: ByteArray, signature: ByteArray) {
        val params = Ed25519PublicKeyParameters(publicKey, 0)
        val signer = Ed25519Signer()
        signer.init(false, params)
        signer.update(message, 0, message.size)
        require(signer.verifySignature(signature)) { "Signature minisign invalide" }
    }
}
