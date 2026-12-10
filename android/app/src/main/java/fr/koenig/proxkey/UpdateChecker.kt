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
 * Source des mises a jour : GitHub Releases uniquement.
 * Renseigner GITHUB_OWNER et GITHUB_REPO pour activer la verification
 * (URL par defaut : https://github.com/ekoenig10/proximite-pc/releases/latest/download/version.json).
 * Une URL personnalisee peut aussi etre saisie dans l'appli (SharedPreferences),
 * toujours sur un hote autorise.
 */
object UpdateConfig {
    /** Compte GitHub (paramètre unique, vide = source non configurée). */
    const val GITHUB_OWNER = "ekoenig10"
    /** Dépôt GitHub (surchargeable via préférences). */
    const val GITHUB_REPO = "proximite-pc"

    /** Hôtes HTTPS autorisés pour version.json, APK et redirections. */
    val HOTES_AUTORISES = setOf(
        "github.com",
        "api.github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
    )

    private const val PREFS = "pxk_update"
    private const val CLE_URL = "version_json_url"
    private const val CLE_OWNER = "github_owner"
    private const val CLE_REPO = "github_repo"

    fun ownerEffectif(ctx: Context): String {
        val perso = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(CLE_OWNER, null)?.trim()
        return if (!perso.isNullOrEmpty()) perso else GITHUB_OWNER.trim()
    }

    fun repoEffectif(ctx: Context): String {
        val perso = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(CLE_REPO, null)?.trim()
        return if (!perso.isNullOrEmpty()) perso else GITHUB_REPO.trim()
    }

    fun setGithub(ctx: Context, owner: String, repo: String) {
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
            .putString(CLE_OWNER, owner.trim())
            .putString(CLE_REPO, repo.trim())
            .apply()
    }

    /** URL construite depuis owner/repo effectifs, ou null si owner vide. */
    fun urlParDefaut(ctx: Context? = null): String? {
        val owner = if (ctx != null) ownerEffectif(ctx) else GITHUB_OWNER.trim()
        val repo = if (ctx != null) repoEffectif(ctx) else GITHUB_REPO.trim()
        if (owner.isBlank() || repo.isBlank()) return null
        return "https://github.com/$owner/$repo/releases/latest/download/version.json"
    }

    /** URL personnalisee (prefs) → GitHub Releases. */
    fun urlEffective(ctx: Context): String? {
        val perso = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(CLE_URL, null)?.trim()
        if (!perso.isNullOrEmpty()) return perso
        return urlParDefaut(ctx)
    }

    fun urlPersonnalisee(ctx: Context): String =
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(CLE_URL, "") ?: ""

    fun setUrlPersonnalisee(ctx: Context, url: String) {
        ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putString(CLE_URL, url.trim()).apply()
    }

    fun hoteAutorise(host: String?): Boolean {
        if (host.isNullOrBlank()) return false
        val h = host.trim().trimEnd('.').lowercase()
        return HOTES_AUTORISES.any { it.equals(h, ignoreCase = true) }
    }

    fun urlAutorisee(url: String?): Boolean {
        if (url.isNullOrBlank()) return false
        return try {
            val u = URL(url.trim())
            u.protocol.equals("https", ignoreCase = true) && hoteAutorise(u.host)
        } catch (_: Exception) {
            false
        }
    }
}

data class UpdateInfo(
    val versionCode: Int,
    val versionName: String,
    val apkUrl: String,
    val sha256: String,
    val notes: String,
    val minisigUrl: String,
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
                if (info.versionCode <= BuildConfig.VERSION_CODE) {
                    throw IllegalStateException("Pas de rétrogradation (versionCode ${info.versionCode} ≤ ${BuildConfig.VERSION_CODE})")
                }
                telecharger(info, fichier)
                if (!verifierCertificatIdentique(app, fichier)) {
                    fichier.delete()
                    throw SecurityException("Certificat de signature différent : installation refusée")
                }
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
        if (!UpdateConfig.urlAutorisee(url))
            throw SecurityException("URL refusée : HTTPS GitHub (github.com / objects.githubusercontent.com / release-assets.githubusercontent.com) requis")
        val u = URL(url)
        // Ne pas suivre automatiquement : chaque saut doit rester en https + hote autorise.
        return (u.openConnection() as HttpURLConnection).apply {
            connectTimeout = TIMEOUT_CONNEXION_MS
            readTimeout = TIMEOUT_LECTURE_MS
            instanceFollowRedirects = false
            useCaches = false
            requestMethod = "GET"
            setRequestProperty("Accept", "application/json, application/octet-stream")
            setRequestProperty("User-Agent", "ProximitePC/${BuildConfig.VERSION_NAME}")
        }
    }

    /** Suit jusqu'à 5 redirections HTTPS vers des hôtes autorisés uniquement. */
    private fun ouvrirAvecRedirections(url: String): HttpURLConnection {
        var current = url
        repeat(5) {
            val c = ouvrir(current)
            val code = c.responseCode
            if (code in 300..399) {
                val next = c.getHeaderField("Location") ?: throw IllegalStateException("Redirection sans Location")
                c.disconnect()
                if (!next.startsWith("https://", ignoreCase = true))
                    throw SecurityException("Redirection hors HTTPS refusée")
                val absolute = if (next.startsWith("https://", ignoreCase = true)) next
                else throw SecurityException("Redirection invalide")
                if (!UpdateConfig.urlAutorisee(absolute))
                    throw SecurityException("Redirection vers un hôte non autorisé")
                current = absolute
            } else {
                return c
            }
        }
        throw IllegalStateException("Trop de redirections")
    }

    private fun lireVersionJson(url: String): UpdateInfo {
        val c = ouvrirAvecRedirections(url)
        val octets: ByteArray
        try {
            if (c.responseCode != 200) throw IllegalStateException("Serveur : HTTP ${c.responseCode}")
            octets = c.inputStream.use { lireBorne(it, TAILLE_MAX_JSON + 1) }
            if (octets.size > TAILLE_MAX_JSON) throw IllegalStateException("version.json trop volumineux")
        } finally {
            c.disconnect()
        }

        val minisigUrl = if (url.contains("?")) {
            throw IllegalStateException("URL version.json avec query non supportée pour .minisig")
        } else {
            "$url.minisig"
        }
        val minisigText = telechargerTexte(minisigUrl, 16 * 1024)
        val j = JSONObject(String(octets, Charsets.UTF_8))
        val versionName = j.optString("versionName", "")
        if (versionName.isBlank()) throw IllegalStateException("versionName manquant")
        Minisign.verify(
            data = octets,
            minisigText = minisigText,
            publicKeyBase64 = MinisignKeys.PUBLIC_KEY_BASE64,
            expectedFileName = "version.json",
            expectedVersion = versionName,
        )
        val apkUrl = j.getString("apkUrl")
        val info = UpdateInfo(
            versionCode = j.getInt("versionCode"),
            versionName = versionName,
            apkUrl = apkUrl,
            sha256 = j.getString("sha256").trim().lowercase(),
            notes = j.optString("notes", ""),
            minisigUrl = j.optString("minisigUrl", "").ifBlank {
                if (apkUrl.endsWith(".apk", ignoreCase = true)) "$apkUrl.minisig"
                else throw IllegalStateException("minisigUrl manquant pour l'APK")
            },
        )
        if (!Regex("[0-9a-f]{64}").matches(info.sha256)) throw IllegalStateException("sha256 invalide dans version.json")
        if (!UpdateConfig.urlAutorisee(info.apkUrl)) throw IllegalStateException("apkUrl hors hôtes GitHub autorisés")
        if (!UpdateConfig.urlAutorisee(info.minisigUrl)) throw IllegalStateException("minisigUrl hors hôtes GitHub autorisés")
        return info
    }

    private fun telechargerTexte(url: String, max: Int): String {
        val c = ouvrirAvecRedirections(url)
        try {
            if (c.responseCode != 200) throw IllegalStateException("Signature : HTTP ${c.responseCode}")
            val octets = c.inputStream.use { lireBorne(it, max + 1) }
            if (octets.size > max) throw IllegalStateException("Fichier signature trop volumineux")
            return String(octets, Charsets.UTF_8)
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
        val c = ouvrirAvecRedirections(info.apkUrl)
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

        val minisigText = telechargerTexte(info.minisigUrl, 16 * 1024)
        try {
            Minisign.verify(
                data = dest.readBytes(),
                minisigText = minisigText,
                publicKeyBase64 = MinisignKeys.PUBLIC_KEY_BASE64,
                expectedFileName = "ProximitePC.apk",
                expectedVersion = info.versionName,
            )
        } catch (e: Exception) {
            dest.delete()
            throw SecurityException("Signature minisign invalide : installation refusée (${e.message})")
        }
    }

    /**
     * Vérifie que l'APK téléchargé porte le même certificat de signature que l'appli installée.
     * PackageInstaller refuse déjà un autre signataire pour une mise à jour ; message d'erreur plus clair.
     */
    fun verifierCertificatIdentique(ctx: Context, apk: File): Boolean {
        val pm = ctx.packageManager
        @Suppress("DEPRECATION")
        val archive = pm.getPackageArchiveInfo(apk.absolutePath, android.content.pm.PackageManager.GET_SIGNING_CERTIFICATES)
            ?: pm.getPackageArchiveInfo(apk.absolutePath, android.content.pm.PackageManager.GET_SIGNATURES)
            ?: return false
        val installed = try {
            pm.getPackageInfo(ctx.packageName, android.content.pm.PackageManager.GET_SIGNING_CERTIFICATES)
        } catch (_: Exception) {
            @Suppress("DEPRECATION")
            pm.getPackageInfo(ctx.packageName, android.content.pm.PackageManager.GET_SIGNATURES)
        }
        val a = signingCertDigests(archive)
        val b = signingCertDigests(installed)
        return a.isNotEmpty() && a == b
    }

    private fun signingCertDigests(info: android.content.pm.PackageInfo): Set<String> {
        val out = linkedSetOf<String>()
        val md = MessageDigest.getInstance("SHA-256")
        info.signingInfo?.apkContentsSigners?.forEach { sig ->
            out += md.digest(sig.toByteArray()).joinToString("") { "%02x".format(it) }
            md.reset()
        }
        @Suppress("DEPRECATION")
        info.signatures?.forEach { sig ->
            out += md.digest(sig.toByteArray()).joinToString("") { "%02x".format(it) }
            md.reset()
        }
        return out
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
