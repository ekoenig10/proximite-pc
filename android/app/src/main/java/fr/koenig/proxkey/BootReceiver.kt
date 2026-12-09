package fr.koenig.proxkey

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action == Intent.ACTION_BOOT_COMPLETED || intent.action == Intent.ACTION_MY_PACKAGE_REPLACED) {
            if (BeaconService.isEnabled(context) && KeyVault.hasKey(context)) {
                runCatching { BeaconService.start(context) }
            }
        }
    }
}