package fr.koenig.proxkey

import android.content.Context
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/**
 * Journal local borné (stockage privé). Niveaux info/debug ; rotation ~5 × 256 Ko.
 * Jamais la clé ni le tag HMAC.
 */
object AppJournal {
    enum class Level { INFO, DEBUG }

    private const val DIR = "journaux"
    private const val PREFIX = "proxkey"
    private const val MAX_BYTES = 256_000L
    private const val MAX_FILES = 5
    private const val PREF_LEVEL = "journal_niveau" // 0=info, 1=debug

    @Volatile private var minLevel: Level = Level.INFO

    fun init(ctx: Context) {
        val n = ctx.getSharedPreferences(BeaconService.PREFS, Context.MODE_PRIVATE).getInt(PREF_LEVEL, 0)
        minLevel = if (n >= 1) Level.DEBUG else Level.INFO
    }

    fun setLevel(ctx: Context, level: Level) {
        minLevel = level
        ctx.getSharedPreferences(BeaconService.PREFS, Context.MODE_PRIVATE)
            .edit().putInt(PREF_LEVEL, if (level == Level.DEBUG) 1 else 0).apply()
        info(ctx, "niveau journal : ${level.name.lowercase()}")
    }

    fun level(ctx: Context): Level {
        init(ctx)
        return minLevel
    }

    fun dir(ctx: Context): File = File(ctx.filesDir, DIR).also { it.mkdirs() }

    fun currentFile(ctx: Context): File = File(dir(ctx), "$PREFIX.log")

    fun info(ctx: Context, msg: String) = write(ctx, Level.INFO, msg)
    fun debug(ctx: Context, msg: String) = write(ctx, Level.DEBUG, msg)

    @Synchronized
    fun write(ctx: Context, level: Level, raw: String) {
        if (level == Level.DEBUG && minLevel != Level.DEBUG) return
        val msg = if (looksLikeSecret(raw)) "[message omis : contenu suspecté secret]" else raw
        val ts = SimpleDateFormat("yyyy-MM-dd HH:mm:ss.SSS", Locale.US).format(Date())
        val line = "$ts  [${level.name.lowercase()}]  $msg\n"
        try {
            val f = currentFile(ctx)
            rotateIfNeeded(ctx, f)
            f.appendText(line, Charsets.UTF_8)
        } catch (_: Exception) { /* jamais planter */ }
    }

    fun readTail(ctx: Context, maxChars: Int = 12_000): String {
        val files = listFilesNewestFirst(ctx)
        if (files.isEmpty()) return "(journal vide)"
        val sb = StringBuilder()
        for (f in files.reversed()) {
            try { sb.append(f.readText(Charsets.UTF_8)) } catch (_: Exception) {}
        }
        val all = sb.toString()
        return if (all.length <= maxChars) all else all.takeLast(maxChars)
    }

    fun exportFile(ctx: Context): File {
        val out = File(ctx.cacheDir, "proximite-pc-journal-${System.currentTimeMillis()}.txt")
        out.writeText(readTail(ctx, 500_000), Charsets.UTF_8)
        return out
    }

    fun listFilesNewestFirst(ctx: Context): List<File> {
        val d = dir(ctx)
        if (!d.isDirectory) return emptyList()
        return d.listFiles { f -> f.isFile && f.name.startsWith(PREFIX) && f.name.endsWith(".log") }
            ?.sortedByDescending { it.name }
            ?: emptyList()
    }

    private fun rotateIfNeeded(ctx: Context, current: File) {
        if (!current.exists() || current.length() < MAX_BYTES) return
        val d = dir(ctx)
        fun path(n: Int) = File(d, if (n == 0) "$PREFIX.log" else "$PREFIX.$n.log")
        try {
            path(MAX_FILES).takeIf { it.exists() }?.delete()
            for (i in (MAX_FILES - 1) downTo 1) {
                val src = path(i)
                if (src.exists()) src.renameTo(path(i + 1))
            }
            current.renameTo(path(1))
        } catch (_: Exception) { }
    }

    fun looksLikeSecret(message: String): Boolean {
        if (message.contains("PXK1:", ignoreCase = true)) return true
        var hex = 0
        for (c in message) {
            val isHex = c in '0'..'9' || c in 'a'..'f' || c in 'A'..'F'
            if (isHex) {
                hex++
                if (hex >= 20) return true
            } else hex = 0
        }
        return false
    }
}
