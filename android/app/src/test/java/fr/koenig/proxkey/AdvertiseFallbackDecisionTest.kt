package fr.koenig.proxkey

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class AdvertiseFallbackDecisionTest {
    @Test
    fun data_too_large_detecte() {
        assertTrue(AdvertiseFallbackDecision.isDataTooLargeFailure(1))
        assertFalse(AdvertiseFallbackDecision.isDataTooLargeFailure(0))
        assertFalse(AdvertiseFallbackDecision.isDataTooLargeFailure(4))
    }

    @Test
    fun repli_sur_echec_taille_puis_memorise_session() {
        assertFalse(AdvertiseFallbackDecision.omitVersionForSession(false, null))
        assertTrue(
            AdvertiseFallbackDecision.omitVersionForSession(
                false,
                AdvertiseFallbackDecision.STATUS_DATA_TOO_LARGE,
            ),
        )
        assertTrue(AdvertiseFallbackDecision.omitVersionForSession(true, null))
        assertTrue(AdvertiseFallbackDecision.omitVersionForSession(true, 4))
        assertFalse(AdvertiseFallbackDecision.omitVersionForSession(false, 4))
    }
}
