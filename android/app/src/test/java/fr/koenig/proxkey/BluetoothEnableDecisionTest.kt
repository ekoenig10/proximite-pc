package fr.koenig.proxkey

import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.junit.runners.Parameterized

@RunWith(Parameterized::class)
class BluetoothEnableDecisionTest(
    private val api: Int,
    private val advertise: Boolean,
    private val connect: Boolean,
    private val actif: Boolean,
    private val echecIntent: Boolean,
    private val attendu: BluetoothEnableAction,
) {
    @Test
    fun decide() {
        assertEquals(
            attendu,
            BluetoothEnableDecision.decide(api, advertise, connect, actif, echecIntent),
        )
    }

    companion object {
        @JvmStatic
        @Parameterized.Parameters(name = "api={0} adv={1} conn={2} on={3} fail={4} → {5}")
        fun cases(): Collection<Array<Any>> = listOf(
            // API 31
            arrayOf(31, false, true, false, false, BluetoothEnableAction.DemanderPermissions),
            arrayOf(31, true, false, false, false, BluetoothEnableAction.DemanderPermissions),
            arrayOf(31, true, true, false, false, BluetoothEnableAction.DemanderActivation),
            arrayOf(31, true, true, true, false, BluetoothEnableAction.Rien),
            arrayOf(31, true, true, false, true, BluetoothEnableAction.OuvrirReglages),
            // API 33
            arrayOf(33, true, true, false, false, BluetoothEnableAction.DemanderActivation),
            arrayOf(33, true, false, false, false, BluetoothEnableAction.DemanderPermissions),
            arrayOf(33, true, true, true, false, BluetoothEnableAction.Rien),
            // API 34 (S24 FE typique)
            arrayOf(34, true, true, false, false, BluetoothEnableAction.DemanderActivation),
            arrayOf(34, true, true, false, true, BluetoothEnableAction.OuvrirReglages),
            arrayOf(34, false, false, false, false, BluetoothEnableAction.DemanderPermissions),
            // API 35
            arrayOf(35, true, true, false, false, BluetoothEnableAction.DemanderActivation),
            arrayOf(35, true, true, true, false, BluetoothEnableAction.Rien),
        )
    }
}
