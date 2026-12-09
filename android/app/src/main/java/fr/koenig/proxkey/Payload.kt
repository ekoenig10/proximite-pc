package fr.koenig.proxkey

/**
 * Annonce BLE legacy, donnees constructeur (company ID 0xFFFF = test / usage interne) :
 *   [0]      version = 0x01
 *   [1..4]   identifiant de cle (4 octets, non secret)
 *   [5..8]   compteur de fenetre = temps Unix / 30 s (4 octets big-endian)
 *   [9..18]  HMAC-SHA256(cle, "PXK1" || compteur) tronque a 10 octets
 * Total 19 octets (+2 company ID +2 en-tete AD = 23 octets, sous la limite legacy de 31).
 */
object Payload {
    const val COMPANY_ID = 0xFFFF
    const val VERSION: Byte = 0x01
    const val FENETRE_MS = 30_000L

    fun counterNow(): Long = System.currentTimeMillis() / FENETRE_MS

    fun build(keyId: ByteArray, counter: Long, tag: ByteArray): ByteArray {
        require(keyId.size == 4 && tag.size == 10)
        return byteArrayOf(VERSION) + keyId + KeyVault.be4(counter) + tag
    }
}