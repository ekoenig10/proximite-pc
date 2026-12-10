package fr.koenig.proxkey

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class UpdateNotifyDecisionTest {
    @Test
    fun version_plus_recente_notifie() {
        assertTrue(
            UpdateNotifyDecision.devraitNotifier(
                notificationsActivees = true,
                versionCodeActuel = 10303,
                versionCodeDistant = 10400,
                dejaNotifieCode = null,
            )
        )
    }

    @Test
    fun deja_notifiee_ignore() {
        assertFalse(
            UpdateNotifyDecision.devraitNotifier(
                notificationsActivees = true,
                versionCodeActuel = 10303,
                versionCodeDistant = 10400,
                dejaNotifieCode = 10400,
            )
        )
    }

    @Test
    fun version_egale_ou_inferieure_ignore() {
        assertFalse(
            UpdateNotifyDecision.devraitNotifier(
                notificationsActivees = true,
                versionCodeActuel = 10400,
                versionCodeDistant = 10400,
                dejaNotifieCode = null,
            )
        )
        assertFalse(
            UpdateNotifyDecision.devraitNotifier(
                notificationsActivees = true,
                versionCodeActuel = 10400,
                versionCodeDistant = 10303,
                dejaNotifieCode = null,
            )
        )
    }

    @Test
    fun reglage_off_ignore() {
        assertFalse(
            UpdateNotifyDecision.devraitNotifier(
                notificationsActivees = false,
                versionCodeActuel = 10303,
                versionCodeDistant = 10400,
                dejaNotifieCode = null,
            )
        )
    }

    @Test
    fun intervalle_12h() {
        val t0 = 1_000_000L
        assertTrue(UpdateNotifyDecision.devraitVerifier(t0, 0L))
        assertFalse(UpdateNotifyDecision.devraitVerifier(t0 + 1000L, t0))
        assertTrue(
            UpdateNotifyDecision.devraitVerifier(
                t0 + UpdateNotifyDecision.INTERVALLE_MS,
                t0,
            )
        )
    }
}
