package fr.koenig.proxkey

import android.content.Context
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.concurrent.Executors
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Journal local borné (stockage privé). Niveaux info/détaillé ; écriture asynchrone ;
 * rotation 5 × 2 Mo. Jamais la clé ni le tag HMAC.
 */
object AppJournal {
    enum class Level { INFO, DETAILED }

    private const val DIR = "journaux"
    private const val PREFIX = "proxkey"
    private const val MAX_BYTES = 2_000_000L
    private const val MAX_FILES = 5
    private const val PREF_LEVEL = "journal_niveau" // 0=info, 1=détaillé (ex-debug)

    @Volatile private var minLevel: Level = Level.DETAILED
    private val queue = LinkedBlockingQueue<Pair<Context, String>>(50_000)
    private val started = AtomicBoolean(false)
    private val executor = Executors.newSingleThreadExecutor { r ->
        Thread(r, "AppJournal").apply { isDaemon = true }
    }

    fun init(ctx: Context) {
        val n = ctx.getSharedPreferences(BeaconService.PREFS, Context.MODE_PRIVATE).getInt(PREF_LEVEL, 1)
        minLevel = if (n >= 1) Level.DETAILED else Level.INFO
        ensureWriter()
    }

    fun setLevel(ctx: Context, level: Level) {
        minLevel = level
        ctx.getSharedPreferences(BeaconService.PREFS, Context.MODE_PRIVATE)
            .edit().putInt(PREF_LEVEL, if (level == Level.DETAILED) 1 else 0).apply()
        info(ctx, "niveau journal : ${level.name.lowercase()}")
    }

    fun level(ctx: Context): Level {
        init(ctx)
        return minLevel
    }

    fun dir(ctx: Context): File = File(ctx.filesDir, DIR).also { it.mkdirs() }

    fun currentFile(ctx: Context): File = File(dir(ctx), "$PREFIX.log")

    fun info(ctx: Context, msg: String) = write(ctx, Level.INFO, msg)
    fun detailed(ctx: Context, msg: String) = write(ctx, Level.DETAILED, msg)
    /** Alias historique. */
    fun debug(ctx: Context, msg: String) = detailed(ctx, msg)

    fun write(ctx: Context, level: Level, raw: String) {
        if (level == Level.DETAILED && minLevel == Level.INFO) return
        val msg = if (looksLikeSecret(raw)) "[message omis : contenu suspecté secret]" else raw
        val ts = SimpleDateFormat("yyyy-MM-dd HH:mm:ss.SSS", Locale.US).format(Date())
        val line = "$ts  [${levelName(level)}]  $msg\n"
        ensureWriter()
        val app = ctx.applicationContext
        if (!queue.offer(app to line)) {
            // File pleine : attendre brièvement plutôt que perdre
            try { queue.offer(app to line, 2, TimeUnit.SECONDS) } catch (_: Exception) {}
        }
    }

    private fun levelName(level: Level) = when (level) {
        Level.INFO -> "info"
        Level.DETAILED -> "detaille"
    }

    private fun ensureWriter() {
        if (!started.compareAndSet(false, true)) return
        executor.execute {
            while (true) {
                try {
                    val (ctx, line) = queue.take()
                    appendSync(ctx, line)
                } catch (_: InterruptedException) {
                    break
                } catch (_: Exception) { /* jamais planter */ }
            }
        }
    }

    @Synchronized
    private fun appendSync(ctx: Context, line: String) {
        try {
            val f = currentFile(ctx)
            rotateIfNeeded(ctx, f)
            f.appendText(line, Charsets.UTF_8)
        } catch (_: Exception) { /* jamais planter */ }
    }

    fun readTail(ctx: Context, maxChars: Int = 12_000): String {
        flushQuiet()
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
        flushQuiet()
        val out = File(ctx.cacheDir, "proximite-pc-journal-${System.currentTimeMillis()}.txt")
        out.writeText(readTail(ctx, 500_000), Charsets.UTF_8)
        return out
    }

    private fun flushQuiet() {
        // Attendre que la file se vide (best-effort)
        val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(2)
        while (queue.isNotEmpty() && System.nanoTime() < deadline) {
            try { Thread.sleep(20) } catch (_: Exception) { break }
        }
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
