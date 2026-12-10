package fr.koenig.proxkey

/**
 * Annonce BLE legacy, donnees constructeur (company ID 0xFFFF = test / usage interne) :
 *   [0]      version = 0x01
 *   [1..4]   identifiant de cle (4 octets, non secret)
 *   [5..8]   compteur de fenetre = temps Unix / 30 s (4 octets big-endian)
 *   [9..18]  HMAC-SHA256(cle, "PXK1" || compteur) tronque a 10 octets
 * Total 19 octets (+2 company ID +2 en-tete AD = 23 octets, sous la limite legacy de 31).
 *
 * Section version (scan response uniquement) sous [COMPANY_ID_VERSION] = 0xFFFE
 * (distinct de 0xFFFF : AdvertiseData SparseArray ecrase sinon la 1re section) :
 *   4 octets = versionCode uint16 BE + marque HMAC-SHA256(cle, "PXKV"||compteur||versionCode)[:2]
 * AD complet = 8 octets → 23 + 8 = 31 (limite scan response). PXK1 principal inchange.
 */
object Payload {
    const val COMPANY_ID = 0xFFFF
    /** Company ID dédié à la section version APK (scan response) — ne pas réutiliser 0xFFFF. */
    const val COMPANY_ID_VERSION = 0xFFFE
    const val VERSION: Byte = 0x01
    const val FENETRE_MS = 30_000L
    const val PXK1_LENGTH = 19
    const val VERSION_DATA_LENGTH = 4

    fun counterNow(): Long = System.currentTimeMillis() / FENETRE_MS

    fun build(keyId: ByteArray, counter: Long, tag: ByteArray): ByteArray {
        require(keyId.size == 4 && tag.size == 10)
        return byteArrayOf(VERSION) + keyId + KeyVault.be4(counter) + tag
    }

    /** 4 octets constructeur : versionCode (uint16 BE) + marque 2 octets. */
    fun buildVersionData(versionCode: Int, mark: ByteArray): ByteArray {
        require(versionCode in 0..0xFFFF) { "versionCode hors uint16" }
        require(mark.size == 2) { "marque version : 2 octets" }
        return byteArrayOf(
            (versionCode ushr 8).toByte(),
            versionCode.toByte(),
            mark[0],
            mark[1],
        )
    }

    /** Longueur AD scan response : PXK1 (23) + version (8) = 31. */
    fun scanResponseAdLengthBytes(): Int = 23 + 8
}
