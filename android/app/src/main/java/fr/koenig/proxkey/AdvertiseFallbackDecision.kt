package fr.koenig.proxkey

/**
 * Décision pure : omettre la section version si l'AD est trop grand.
 * Statut aligné sur [android.bluetooth.le.AdvertisingSetCallback.ADVERTISE_FAILED_DATA_TOO_LARGE] (= 1).
 */
object AdvertiseFallbackDecision {
    const val STATUS_DATA_TOO_LARGE = 1

    fun isDataTooLargeFailure(status: Int): Boolean = status == STATUS_DATA_TOO_LARGE

    /**
     * Une fois en repli pour la session, on y reste (PXK1 seul en scan response).
     * [failureStatus] non null = dernier échec start / setScanResponseData / setAdvertisingData.
     */
    fun omitVersionForSession(alreadyFallenBack: Boolean, failureStatus: Int?): Boolean {
        if (alreadyFallenBack) return true
        if (failureStatus != null && isDataTooLargeFailure(failureStatus)) return true
        return false
    }
}
