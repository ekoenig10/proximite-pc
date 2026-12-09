package fr.koenig.proxkey

import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.os.Handler
import android.os.Looper
import org.json.JSONObject
import java.io.File
import java.io.FileOutputStream
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

/**
 * Source des mises a jour. Renseigner GITHUB_OWNER et GITHUB_REPO pour activer la verification
 * (URL par defaut : https://github.com/OWNER/REPO/releases/latest/download/version.json).
 * Une URL personnalisee peut aussi etre saisie dans l'appli (SharedPreferences).
 */
object UpdateConfig {
    const val GITHUB_OWNER = ""
    const val GITHUB_REPO = ""

    private const val PREFS = "pxk_update"
    private const val CLE_URL = "version_json_url"

    /** URL construite depuis les constantes, ou null si elles sont vides. */
    fun urlParDefaut(): String? =
        if (GITHUB_OWNER.isBlank() || GITHUB_REPO.isBlank()) null
        else "https://github.com/$GITHUB_OWNER/$GITHUB_REPO/releases/latest/download/version.json"

    /** URL personnalisee (prefs) si presente, sinon URL par defaut, sinon null (source non configuree). */
    fun urlEffective(ctx: Context): String? {
        val perso = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(CLE_URL, null)?.trim()
        return if (!perso.isNullOrEmpty()) perso else urlParDefaut()
    }

    fun urlPersonnalisee(ctx: Context): String =
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(CLE_URL, "") ?: ""

    fun setUrlPersonnalisee(ctx: Context, url: String) {
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putString(CLE_URL, url.trim()).apply()
    }
}

data class UpdateInfo(
    val versionCode: Int,
    val versionName: String,
    val apkUrl: String,
    val sha256: String,
    val notes: String,
)

sealed class UpdateResult {
    object SourceNonConfiguree : UpdateResult()
    object AJour : UpdateResult()
    data class Disponible(val info: UpdateInfo) : UpdateResult()
    data class Erreur(val message: String) : UpdateResult()
}

/**
 * Verification et installation des mises a jour. Seule connexion reseau de l'appli :
 * lecture de version.json puis telechargement de l'APK indique. Aucune telemetrie.
 */
object UpdateChecker {
    private const val TIMEOUT_CONNEXION_MS = 8_000
    private const val TIMEOUT_LECTURE_MS = 10_000
    private const val TAILLE_MAX_JSON = 64 * 1024
    private const val TAILLE_MAX_APK = 80L * 1024 * 1024
    private const val NOM_APK = "mise-a-jour.apk"

    private val main = Handler(Looper.getMainLooper())

    /** Lit version.json en arriere-plan ; le callback est appele sur le thread principal. */
    fun verifier(ctx: Context, callback: (UpdateResult) -> Unit) {
        val app = ctx.applicationContext
        val url = UpdateConfig.urlEffective(app)
        if (url == null) { callback(UpdateResult.SourceNonConfiguree); return }
        Thread {
            val r = try {
                val info = lireVersionJson(url)
                if (info.versionCode > BuildConfig.VERSION_CODE) UpdateResult.Disponible(info) else UpdateResult.AJour
            } catch (e: Exception) {
                UpdateResult.Erreur(e.message ?: e.javaClass.simpleName)
            }
            main.post { callback(r) }
        }.start()
    }

    /** Telecharge l'APK, verifie le SHA-256, lance l'installation. Callback : null = installation lancee, sinon message d'erreur. */
    fun installer(ctx: Context, info: UpdateInfo, callback: (String?) -> Unit) {
        val app = ctx.applicationContext
        Thread {
            var message: String? = null
            val fichier = File(app.cacheDir, NOM_APK)
            try {
                telecharger(info, fichier)
                lancerInstallation(app, fichier)
            } catch (e: Exception) {
                message = e.message ?: e.javaClass.simpleName
            } finally {
                fichier.delete()
            }
            main.post { callback(message) }
        }.start()
    }

    private fun ouvrir(url: String): HttpURLConnection {
        val u = URL(url)
        if (u.protocol != "https") throw IllegalArgumentException("URL non sécurisée (https requis)")
        return (u.openConnection() as HttpURLConnection).apply {
            connectTimeout = TIMEOUT_CONNEXION_MS
            readTimeout = TIMEOUT_LECTURE_MS
            instanceFollowRedirects = true
            useCaches = false
            requestMethod = "GET"
            setRequestProperty("Accept", "application/json, application/octet-stream")
        }
    }

    private fun lireVersionJson(url: String): UpdateInfo {
        val c = ouvrir(url)
        try {
            if (c.responseCode != 200) throw IllegalStateException("Serveur : HTTP ${c.responseCode}")
            val octets = c.inputStream.use { lireBorne(it, TAILLE_MAX_JSON + 1) }
            if (octets.size > TAILLE_MAX_JSON) throw IllegalStateException("version.json trop volumineux")
            val j = JSONObject(String(octets, Charsets.UTF_8))
            val info = UpdateInfo(
                versionCode = j.getInt("versionCode"),
                versionName = j.optString("versionName", ""),
                apkUrl = j.getString("apkUrl"),
                sha256 = j.getString("sha256").trim().lowercase(),
                notes = j.optString("notes", ""),
            )
            if (!Regex("[0-9a-f]{64}").matches(info.sha256)) throw IllegalStateException("sha256 invalide dans version.json")
            if (!info.apkUrl.startsWith("https://")) throw IllegalStateException("apkUrl doit être en https")
            return info
        } finally {
            c.disconnect()
        }
    }

    /** Lit au plus `max` octets (compatible API 31+, sans readNBytes). */
    private fun lireBorne(entree: java.io.InputStream, max: Int): ByteArray {
        val sortie = java.io.ByteArrayOutputStream()
        val buf = ByteArray(4096)
        while (sortie.size() < max) {
            val n = entree.read(buf, 0, minOf(buf.size, max - sortie.size()))
            if (n < 0) break
            sortie.write(buf, 0, n)
        }
        return sortie.toByteArray()
    }

    private fun telecharger(info: UpdateInfo, dest: File) {
        val c = ouvrir(info.apkUrl)
        try {
            c.readTimeout = 30_000
            if (c.responseCode != 200) throw IllegalStateException("Téléchargement : HTTP ${c.responseCode}")
            val md = MessageDigest.getInstance("SHA-256")
            var total = 0L
            c.inputStream.use { entree ->
                FileOutputStream(dest).use { sortie ->
                    val buf = ByteArray(32 * 1024)
                    while (true) {
                        val n = entree.read(buf)
                        if (n < 0) break
                        total += n
                        if (total > TAILLE_MAX_APK) throw IllegalStateException("APK trop volumineux")
                        md.update(buf, 0, n)
                        sortie.write(buf, 0, n)
                    }
                    sortie.fd.sync()
                }
            }
            val calcule = md.digest().joinToString("") { "%02x".format(it) }
            if (calcule != info.sha256) {
                dest.delete()
                throw SecurityException("SHA-256 différent de celui annoncé : installation refusée")
            }
        } finally {
            c.disconnect()
        }
    }

    private fun lancerInstallation(ctx: Context, apk: File) {
        val pi = ctx.packageManager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL)
        params.setAppPackageName(ctx.packageName)
        val id = pi.createSession(params)
        val session = pi.openSession(id)
        try {
            session.openWrite(NOM_APK, 0, apk.length()).use { out ->
                apk.inputStream().use { it.copyTo(out) }
                session.fsync(out)
            }
            val intent = Intent(ctx, InstallResultReceiver::class.java).setPackage(ctx.packageName)
            val pending = PendingIntent.getBroadcast(
                ctx, id, intent, PendingIntent.FLAG_MUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
            )
            session.commit(pending.intentSender)
        } catch (e: Exception) {
            session.abandon()
            throw e
        } finally {
            session.close()
        }
    }
}
