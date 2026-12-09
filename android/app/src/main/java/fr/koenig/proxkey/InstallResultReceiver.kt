package fr.koenig.proxkey

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.os.Build
import android.widget.Toast

/** Recoit le resultat de la session PackageInstaller et relaie la demande de confirmation a l'utilisateur. */
class InstallResultReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        try {
            val status = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)
            when (status) {
                PackageInstaller.STATUS_PENDING_USER_ACTION -> {
                    val confirmation: Intent? = if (Build.VERSION.SDK_INT >= 33)
                        intent.getParcelableExtra(Intent.EXTRA_INTENT, Intent::class.java)
                    else @Suppress("DEPRECATION") intent.getParcelableExtra(Intent.EXTRA_INTENT)
                    if (confirmation != null) {
                        confirmation.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                        context.startActivity(confirmation)
                    }
                }
                PackageInstaller.STATUS_SUCCESS ->
                    Toast.makeText(context, "Mise à jour installée", Toast.LENGTH_LONG).show()
                PackageInstaller.STATUS_FAILURE_ABORTED ->
                    Toast.makeText(context, "Mise à jour annulée", Toast.LENGTH_SHORT).show()
                else -> {
                    val msg = intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE) ?: "code $status"
                    Toast.makeText(context, "Échec de la mise à jour : $msg", Toast.LENGTH_LONG).show()
                }
            }
        } catch (_: Exception) {
            // jamais de crash dans le receiver
        }
    }
}
