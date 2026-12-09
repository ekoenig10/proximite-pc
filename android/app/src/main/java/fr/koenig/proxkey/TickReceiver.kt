package fr.koenig.proxkey

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

class TickReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val s = BeaconService.instance
        if (s != null) s.tick()
        else if (BeaconService.isEnabled(context) && KeyVault.hasKey(context)) {
            runCatching { BeaconService.start(context) }
        }
    }
}