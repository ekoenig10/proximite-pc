package fr.koenig.proxkey

/**
 * Construction pure des sections manufacturer (company ID → octets) pour l'annonce et la scan response.
 * Testable JVM : ne touche pas à [AdvertiseData] / SparseArray Android.
 *
 * Longueur AD d'une section : 1 (len) + 1 (type 0xFF) + 2 (company) + data = 4 + data.size.
 */
object AdvertisePayloads {
    /** Octets AD pour une section manufacturer de [dataLen] octets de données. */
    fun manufacturerAdBytes(dataLen: Int): Int = 4 + dataLen

    fun totalAdBytes(sections: Map<Int, ByteArray>): Int =
        sections.values.sumOf { manufacturerAdBytes(it.size) }

    /** Annonce principale : PXK1 seul sous 0xFFFF. */
    fun announceSections(pxk1: ByteArray): Map<Int, ByteArray> {
        require(pxk1.size == Payload.PXK1_LENGTH) { "PXK1 : ${Payload.PXK1_LENGTH} octets" }
        return mapOf(Payload.COMPANY_ID to pxk1.copyOf())
    }

    /**
     * Scan response : PXK1 sous 0xFFFF, et optionnellement version sous [Payload.COMPANY_ID_VERSION]
     * (distinct de 0xFFFF pour éviter l'écrasement SparseArray).
     */
    fun scanResponseSections(
        pxk1: ByteArray,
        versionData: ByteArray?,
        includeVersion: Boolean,
    ): Map<Int, ByteArray> {
        require(pxk1.size == Payload.PXK1_LENGTH) { "PXK1 : ${Payload.PXK1_LENGTH} octets" }
        if (!includeVersion || versionData == null) {
            return mapOf(Payload.COMPANY_ID to pxk1.copyOf())
        }
        require(versionData.size == Payload.VERSION_DATA_LENGTH) {
            "version : ${Payload.VERSION_DATA_LENGTH} octets"
        }
        require(Payload.COMPANY_ID != Payload.COMPANY_ID_VERSION) {
            "company ID version doit différer de PXK1 (SparseArray)"
        }
        val sections = linkedMapOf(
            Payload.COMPANY_ID to pxk1.copyOf(),
            Payload.COMPANY_ID_VERSION to versionData.copyOf(),
        )
        require(!wouldOverwriteCompanyId(sections.keys)) { "company IDs non distincts" }
        return sections
    }

    /** true si la liste de company IDs contient un doublon (écrasement SparseArray). */
    fun wouldOverwriteCompanyId(companyIds: Iterable<Int>): Boolean {
        val seen = HashSet<Int>()
        for (id in companyIds) {
            if (!seen.add(id)) return true
        }
        return false
    }
}
