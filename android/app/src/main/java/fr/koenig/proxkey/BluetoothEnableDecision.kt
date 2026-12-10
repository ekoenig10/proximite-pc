package fr.koenig.proxkey

/**
 * Décision pure pour activer le Bluetooth (annonces uniquement).
 * Pas de BLUETOOTH_SCAN / localisation. Sur API 31+ : ADVERTISE + CONNECT requis.
 * Jamais adapter.enable() (interdit API 33+) : uniquement ACTION_REQUEST_ENABLE puis repli réglages.
 */
enum class BluetoothEnableAction {
    /** Demander BLUETOOTH_ADVERTISE et/ou BLUETOOTH_CONNECT. */
    DemanderPermissions,
    /** Lancer BluetoothAdapter.ACTION_REQUEST_ENABLE (dialogue système). */
    DemanderActivation,
    /** Repli Settings.ACTION_BLUETOOTH_SETTINGS. */
    OuvrirReglages,
    /** Déjà actif, rien à faire. */
    Rien,
}

object BluetoothEnableDecision {
    /**
     * @param apiLevel Build.VERSION.SDK_INT (31…35 testés)
     * @param advertiseAccordee permission BLUETOOTH_ADVERTISE
     * @param connectAccordee permission BLUETOOTH_CONNECT (API 31+)
     * @param bluetoothActif adapter.isEnabled (nécessite CONNECT sur 12+)
     * @param intentActivationEchoue true après ActivityNotFoundException / SecurityException / refus
     */
    fun decide(
        apiLevel: Int,
        advertiseAccordee: Boolean,
        connectAccordee: Boolean,
        bluetoothActif: Boolean,
        intentActivationEchoue: Boolean = false,
    ): BluetoothEnableAction {
        // API 31+ : CONNECT obligatoire pour isEnabled / REQUEST_ENABLE
        val besoinConnect = apiLevel >= 31
        if (!advertiseAccordee || (besoinConnect && !connectAccordee)) {
            return BluetoothEnableAction.DemanderPermissions
        }
        if (bluetoothActif) return BluetoothEnableAction.Rien
        if (intentActivationEchoue) return BluetoothEnableAction.OuvrirReglages
        return BluetoothEnableAction.DemanderActivation
    }
}
