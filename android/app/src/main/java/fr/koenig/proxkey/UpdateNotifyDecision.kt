package fr.koenig.proxkey

/**
 * Décision pure : faut-il afficher une notification de mise à jour ?
 * Aucun réseau, aucune installation — testable sans Context Android.
 */
object UpdateNotifyDecision {
    const val INTERVALLE_MS = 12L * 60L * 60L * 1000L // ~12 h

    fun devraitNotifier(
        notificationsActivees: Boolean,
        versionCodeActuel: Int,
        versionCodeDistant: Int,
        dejaNotifieCode: Int?,
    ): Boolean {
        if (!notificationsActivees) return false
        if (versionCodeDistant <= versionCodeActuel) return false
        if (dejaNotifieCode != null && dejaNotifieCode == versionCodeDistant) return false
        return true
    }

    fun devraitVerifier(maintenantMs: Long, derniereVerifMs: Long): Boolean {
        if (derniereVerifMs <= 0L) return true
        return maintenantMs - derniereVerifMs >= INTERVALLE_MS
    }
}
