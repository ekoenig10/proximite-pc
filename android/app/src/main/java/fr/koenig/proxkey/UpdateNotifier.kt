package fr.koenig.proxkey

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.net.Uri
/**
 * Notification « Mises à jour » avec lien vers l'APK / la release.
 * N'installe rien : l'utilisateur ouvre le lien manuellement.
 */
object UpdateNotifier {
    const val CANAL = "pxk_maj"
    const val NOTIF_ID = 2
    private const val PREFS = "pxk_update"
    private const val CLE_ENABLED = "notif_maj_on"
    private const val CLE_LAST_CHECK = "notif_maj_last_check"
    private const val CLE_NOTIFIED_CODE = "notif_maj_code"

    fun isEnabled(ctx: Context): Boolean =
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getBoolean(CLE_ENABLED, true)

    fun setEnabled(ctx: Context, on: Boolean) {
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putBoolean(CLE_ENABLED, on).apply()
    }

    fun lastCheckMs(ctx: Context): Long =
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getLong(CLE_LAST_CHECK, 0L)

    fun setLastCheckMs(ctx: Context, ms: Long) {
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putLong(CLE_LAST_CHECK, ms).apply()
    }

    fun notifiedCode(ctx: Context): Int =
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getInt(CLE_NOTIFIED_CODE, -1)

    fun setNotifiedCode(ctx: Context, code: Int) {
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putInt(CLE_NOTIFIED_CODE, code).apply()
    }

    fun ensureChannel(ctx: Context) {
        val nm = ctx.getSystemService(NotificationManager::class.java) ?: return
        if (nm.getNotificationChannel(CANAL) == null) {
            nm.createNotificationChannel(
                NotificationChannel(CANAL, "Mises à jour", NotificationManager.IMPORTANCE_DEFAULT).apply {
                    description = "Nouvelle version Proximité PC disponible (installation manuelle)"
                }
            )
        }
    }

    fun show(ctx: Context, info: UpdateInfo) {
        ensureChannel(ctx)
        val link = info.apkUrl.ifBlank {
            "https://github.com/${UpdateConfig.ownerEffectif(ctx)}/${UpdateConfig.repoEffectif(ctx)}/releases/latest"
        }
        if (!UpdateConfig.urlAutorisee(link) && !link.contains("github.com/")) return
        val view = Intent(Intent.ACTION_VIEW, Uri.parse(link))
        val pending = PendingIntent.getActivity(
            ctx, NOTIF_ID, view,
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )
        val notif = Notification.Builder(ctx, CANAL)
            .setSmallIcon(R.drawable.ic_proxkey)
            .setContentTitle("Mise à jour ${info.versionName} disponible")
            .setContentText("Ouvrir le téléchargement APK (installation manuelle)")
            .setContentIntent(pending)
            .setAutoCancel(true)
            .build()
        ctx.getSystemService(NotificationManager::class.java)?.notify(NOTIF_ID, notif)
        setNotifiedCode(ctx, info.versionCode)
        AppJournal.info(ctx, "notif maj : version ${info.versionName} (code ${info.versionCode})")
    }

    /**
     * Vérifie périodiquement (appelé depuis le tick BLE existant).
     * Ne casse pas l'émission : erreurs avalées, travail en arrière-plan.
     */
    fun maybeCheckFromTick(ctx: Context) {
        val app = ctx.applicationContext
        if (!isEnabled(app)) return
        val now = System.currentTimeMillis()
        if (!UpdateNotifyDecision.devraitVerifier(now, lastCheckMs(app))) return
        if (UpdateConfig.urlEffective(app) == null) return
        // Marquer tôt pour éviter un spam si le tick est dense.
        setLastCheckMs(app, now)
        UpdateChecker.verifier(app) { r ->
            if (r is UpdateResult.Disponible) {
                val deja = notifiedCode(app).let { if (it < 0) null else it }
                if (UpdateNotifyDecision.devraitNotifier(
                        notificationsActivees = isEnabled(app),
                        versionCodeActuel = BuildConfig.VERSION_CODE,
                        versionCodeDistant = r.info.versionCode,
                        dejaNotifieCode = deja,
                    )
                ) {
                    show(app, r.info)
                }
            }
        }
    }
}
