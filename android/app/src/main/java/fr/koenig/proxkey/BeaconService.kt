package fr.koenig.proxkey

import android.app.AlarmManager
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.bluetooth.BluetoothAdapter
import android.bluetooth.BluetoothManager
import android.bluetooth.le.AdvertiseData
import android.bluetooth.le.AdvertisingSet
import android.bluetooth.le.AdvertisingSetCallback
import android.bluetooth.le.AdvertisingSetParameters
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ServiceInfo
import android.os.IBinder
import android.os.PowerManager
import android.os.SystemClock

/**
 * Service au premier plan (connectedDevice) : émet en continu l'annonce BLE chiffrée.
 * Renouvellement du code toutes les 30 s via setAdvertisingData (pas d'arrêt/relance → pas de trou).
 * Défaut 1.2 : INTERVAL_LOW (~100 ms) + TX_HIGH ; scan response = même payload (utile au scan Active Windows).
 */
class BeaconService : Service() {

    companion object {
        const val CANAL = "pxk_emission"
        const val NOTIF_ID = 1
        const val PREFS = "pxk"

        @Volatile var instance: BeaconService? = null
        @Volatile var etat: String = "arrêté"
        @Volatile var derniereMaj: Long = 0L
        @Volatile var compteurEmis: Long = -1L
        @Volatile var majCount: Long = 0L
        @Volatile var demarreA: Long = 0L

        fun isEnabled(ctx: Context) = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getBoolean("enabled", false)
        fun setEnabled(ctx: Context, v: Boolean) = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putBoolean("enabled", v).apply()

        /** Intervalle d'annonce en ms : 100 (INTERVAL_LOW, défaut 1.2), 250 (MEDIUM) ou 1000 (HIGH). */
        val INTERVALLES_MS = intArrayOf(100, 250, 1000)
        const val INTERVALLE_DEFAUT_MS = 100
        /** Puissance d'emission : 0 = LOW, 1 = MEDIUM, 2 = HIGH (defaut). */
        const val TX_DEFAUT = 2

        /**
         * Migre une fois les anciens défauts 1.1 (250 ms) vers 100 ms pour 1.2.0,
         * sans écraser un choix explicite « 1 s » (économie).
         */
        fun migrerPrefsSiBesoin(ctx: Context) {
            val p = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            if (p.getBoolean("migre_1_2_intervalle", false)) return
            val cur = p.getInt("intervalle_ms", -1)
            val ed = p.edit().putBoolean("migre_1_2_intervalle", true)
            if (cur == -1 || cur == 250) ed.putInt("intervalle_ms", INTERVALLE_DEFAUT_MS)
            if (!p.contains("tx_niveau")) ed.putInt("tx_niveau", TX_DEFAUT)
            ed.apply()
        }

        fun intervalleMs(ctx: Context): Int {
            migrerPrefsSiBesoin(ctx)
            val v = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getInt("intervalle_ms", INTERVALLE_DEFAUT_MS)
            return if (v in INTERVALLES_MS) v else INTERVALLE_DEFAUT_MS
        }
        fun setIntervalleMs(ctx: Context, v: Int) =
            ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putInt("intervalle_ms", v).apply()

        fun txNiveau(ctx: Context): Int {
            migrerPrefsSiBesoin(ctx)
            val v = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getInt("tx_niveau", TX_DEFAUT)
            return if (v in 0..2) v else TX_DEFAUT
        }
        fun setTxNiveau(ctx: Context, v: Int) =
            ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putInt("tx_niveau", v).apply()

        fun libelleTx(niveau: Int) = when (niveau) { 0 -> "LOW"; 1 -> "MEDIUM"; else -> "HIGH" }
        fun libelleIntervalle(ms: Int) = if (ms >= 1000) "1 s" else "$ms ms"

        fun start(ctx: Context) {
            migrerPrefsSiBesoin(ctx)
            ctx.startForegroundService(Intent(ctx, BeaconService::class.java))
        }

        fun stop(ctx: Context) {
            ctx.stopService(Intent(ctx, BeaconService::class.java))
        }
    }

    private var set: AdvertisingSet? = null
    private var callbackActif: AdvertisingSetCallback? = null
    private var demarrageEnCours = false
    /** Repli session : scan response = PXK1 seul (sans version) si AD trop grand. */
    private var scanResponseSansVersion = false
    private var repliVersionDemande = false

    private val btReceiver = object : BroadcastReceiver() {
        override fun onReceive(c: Context, i: Intent) {
            when (i.getIntExtra(BluetoothAdapter.EXTRA_STATE, -1)) {
                BluetoothAdapter.STATE_ON -> {
                    AppJournal.info(this@BeaconService, "Bluetooth rallumé → redémarrage émission")
                    demarrerEmission()
                }
                BluetoothAdapter.STATE_TURNING_OFF, BluetoothAdapter.STATE_OFF -> {
                    set = null; callbackActif = null; demarrageEnCours = false
                    scanResponseSansVersion = false; repliVersionDemande = false
                    etat = "Bluetooth éteint"
                    AppJournal.info(this@BeaconService, "Bluetooth éteint")
                }
            }
        }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        instance = this
        migrerPrefsSiBesoin(this)
        AppJournal.init(this)
        AppJournal.info(this, "service créé · intervalle=${intervalleMs(this)} ms TX=${libelleTx(txNiveau(this))}")
        val nm = getSystemService(NotificationManager::class.java)
        if (nm.getNotificationChannel(CANAL) == null) {
            // LOW (pas MIN) : FGS plus visible / moins agressivement tué sur Samsung
            nm.createNotificationChannel(
                NotificationChannel(CANAL, "Émission proximité", NotificationManager.IMPORTANCE_LOW).apply {
                    setShowBadge(false); description = "Signal BLE chiffré pour le PC"
                }
            )
        }
        val ouvrir = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE
        )
        val notif = Notification.Builder(this, CANAL)
            .setSmallIcon(R.drawable.ic_proxkey)
            .setContentTitle("Proximité PC active")
            .setContentText("Signal chiffré émis (~${intervalleMs(this)} ms, TX ${libelleTx(txNiveau(this))})")
            .setContentIntent(ouvrir)
            .setOngoing(true)
            .setForegroundServiceBehavior(Notification.FOREGROUND_SERVICE_IMMEDIATE)
            .build()
        startForeground(NOTIF_ID, notif, ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE)
        registerReceiver(btReceiver, IntentFilter(BluetoothAdapter.ACTION_STATE_CHANGED))
        demarreA = System.currentTimeMillis()
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (!KeyVault.hasKey(this)) {
            etat = "pas de clé : appairer d'abord"
            stopSelf()
            return START_NOT_STICKY
        }
        if (set == null) demarrerEmission() else tick()
        planifierTick()
        return START_STICKY
    }

    private fun parametres(): AdvertisingSetParameters =
        AdvertisingSetParameters.Builder()
            .setLegacyMode(true)
            .setConnectable(false)
            // Scannable : le PC en ScanningMode.Active peut aussi recevoir le payload en scan response
            // (même octets PXK1) → plus d'occasions de livraison sans changer le protocole.
            .setScannable(true)
            // LOW = 160×0,625 ms = 100 ms ; MEDIUM = 250 ms ; HIGH = 1 s
            .setInterval(
                when (intervalleMs(this)) {
                    100 -> AdvertisingSetParameters.INTERVAL_LOW
                    1000 -> AdvertisingSetParameters.INTERVAL_HIGH
                    else -> AdvertisingSetParameters.INTERVAL_MEDIUM
                }
            )
            .setTxPowerLevel(
                when (txNiveau(this)) {
                    0 -> AdvertisingSetParameters.TX_POWER_LOW
                    1 -> AdvertisingSetParameters.TX_POWER_MEDIUM
                    else -> AdvertisingSetParameters.TX_POWER_HIGH
                }
            )
            .build()

    /**
     * Paquet d'annonce principal : PXK1 seul (23 octets AD) — inchangé pour les vieux exe.
     * Scan response : PXK1 (0xFFFF) + version (0xFFFE, 8 octets AD) = 31 octets max.
     * Company IDs distincts : SparseArray Android écrase sinon la 1ʳᵉ section (bug 1.6.0).
     */
    private fun construirePayloads(): Pair<AdvertiseData, AdvertiseData>? {
        val id = KeyVault.keyId(this) ?: return null
        val c = Payload.counterNow()
        val pxk1 = Payload.build(id, c, KeyVault.tag(c))
        val versionCode = BuildConfig.VERSION_CODE.coerceIn(0, 0xFFFF)
        val versionData = Payload.buildVersionData(versionCode, KeyVault.versionMark(c, versionCode))
        compteurEmis = c
        val includeVersion = !AdvertiseFallbackDecision.omitVersionForSession(scanResponseSansVersion, null)
        val annonceMap = AdvertisePayloads.announceSections(pxk1)
        val scanMap = AdvertisePayloads.scanResponseSections(pxk1, versionData, includeVersion)
        return toAdvertiseData(annonceMap) to toAdvertiseData(scanMap)
    }

    private fun toAdvertiseData(sections: Map<Int, ByteArray>): AdvertiseData {
        val b = AdvertiseData.Builder()
            .setIncludeDeviceName(false)
            .setIncludeTxPowerLevel(false)
        for ((companyId, data) in sections) {
            b.addManufacturerData(companyId, data)
        }
        return b.build()
    }

    private fun activerRepliVersion(raison: String) {
        if (scanResponseSansVersion) return
        scanResponseSansVersion = true
        AppJournal.info(this, "repli scan response sans version : $raison (émission PXK1 conservée)")
    }

    private fun gererEchecDonnees(status: Int, contexte: String): Boolean {
        if (!AdvertiseFallbackDecision.isDataTooLargeFailure(status)) return false
        activerRepliVersion("$contexte code=$status DATA_TOO_LARGE")
        return true
    }

    @Synchronized
    fun demarrerEmission() {
        if (set != null || demarrageEnCours) return
        try {
            val adapter = getSystemService(BluetoothManager::class.java)?.adapter
            if (adapter == null || !adapter.isEnabled) { etat = "Bluetooth éteint"; return }
            val adv = adapter.bluetoothLeAdvertiser ?: run { etat = "émission BLE indisponible"; return }
            val payloads = construirePayloads() ?: run { etat = "pas de clé"; return }
            val (annonce, scanRsp) = payloads
            val cb = object : AdvertisingSetCallback() {
                override fun onAdvertisingSetStarted(s: AdvertisingSet?, txPower: Int, status: Int) {
                    demarrageEnCours = false
                    if (status == ADVERTISE_SUCCESS && s != null) {
                        set = s
                        etat = "émission active (~${intervalleMs(this@BeaconService)} ms, TX $txPower dBm)"
                        derniereMaj = System.currentTimeMillis()
                        AppJournal.info(
                            this@BeaconService,
                            "onAdvertisingSetStarted OK · TX effectif=$txPower dBm · intervalle=${intervalleMs(this@BeaconService)} ms · compteur=$compteurEmis" +
                                if (scanResponseSansVersion) " · scanRsp=PXK1seul" else " · scanRsp=PXK1+version"
                        )
                    } else {
                        set = null; etat = "échec démarrage émission (code $status)"
                        AppJournal.info(this@BeaconService, "onAdvertisingSetStarted échec code=$status")
                        if (gererEchecDonnees(status, "onAdvertisingSetStarted") && !repliVersionDemande) {
                            repliVersionDemande = true
                            try {
                                getSystemService(BluetoothManager::class.java)
                                    ?.adapter?.bluetoothLeAdvertiser
                                    ?.stopAdvertisingSet(this)
                            } catch (_: Exception) { /* best effort */ }
                            callbackActif = null
                            demarrerEmission()
                        }
                    }
                }
                override fun onAdvertisingDataSet(s: AdvertisingSet?, status: Int) {
                    if (status == ADVERTISE_SUCCESS) {
                        derniereMaj = System.currentTimeMillis(); majCount++
                        AppJournal.debug(this@BeaconService, "renouvellement compteur=$compteurEmis")
                    } else {
                        etat = "échec mise à jour (code $status)"
                        AppJournal.info(this@BeaconService, "échec setAdvertisingData code=$status")
                        gererEchecDonnees(status, "setAdvertisingData")
                    }
                }
                override fun onScanResponseDataSet(s: AdvertisingSet?, status: Int) {
                    if (status == ADVERTISE_SUCCESS) return
                    AppJournal.info(this@BeaconService, "échec setScanResponseData code=$status")
                    if (gererEchecDonnees(status, "setScanResponseData")) {
                        // Repli immédiat : PXK1 seul, sans casser l'émission en cours
                        try {
                            val repli = construirePayloads()
                            if (repli != null && s != null) {
                                s.setScanResponseData(repli.second)
                            }
                        } catch (_: SecurityException) {
                            etat = "permission Bluetooth manquante"
                        }
                    } else {
                        etat = "échec scan response (code $status)"
                    }
                }
                override fun onAdvertisingSetStopped(s: AdvertisingSet?) {
                    if (s == set) {
                        set = null
                        AppJournal.info(this@BeaconService, "advertising set arrêté")
                    }
                }
            }
            callbackActif = cb
            demarrageEnCours = true
            // Annonce = PXK1 seul ; scan response = PXK1 + version (company IDs distincts) ou repli PXK1
            adv.startAdvertisingSet(parametres(), annonce, scanRsp, null, null, cb)
        } catch (e: SecurityException) {
            demarrageEnCours = false
            etat = "permission Bluetooth manquante"
        }
    }

    /**
     * Appelé toutes les 30 s : nouveau compteur/HMAC.
     * Prépare les données puis setAdvertisingData + setScanResponseData sans stopAdvertisingSet.
     */
    fun tick() {
        val pm = getSystemService(PowerManager::class.java)
        val wl = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "proxkey:maj")
        wl.acquire(3_000)
        try {
            AppJournal.detailed(this, "cycle service tick · set=${if (set != null) "actif" else "null"} · majCount=$majCount")
            logBatterie()
            // Vérif. MAJ légère (~12 h) : notification lien uniquement, pas d'install auto.
            runCatching { UpdateNotifier.maybeCheckFromTick(this) }
            val s = set
            if (s == null) {
                demarrerEmission()
            } else {
                try {
                    val payloads = construirePayloads() ?: return
                    // Basculer sans trou : mise à jour in-place du set existant
                    s.setAdvertisingData(payloads.first)
                    s.setScanResponseData(payloads.second)
                    AppJournal.detailed(this, "émission / renouvellement compteur=$compteurEmis keyIdprésent=${KeyVault.hasKey(this)}")
                } catch (e: SecurityException) {
                    etat = "permission Bluetooth manquante"
                    AppJournal.info(this, "tick SecurityException : permission Bluetooth")
                }
            }
        } finally {
            if (wl.isHeld) wl.release()
        }
        planifierTick()
    }

    private fun logBatterie() {
        try {
            val sticky = registerReceiver(null, android.content.IntentFilter(Intent.ACTION_BATTERY_CHANGED))
            val level = sticky?.getIntExtra(android.os.BatteryManager.EXTRA_LEVEL, -1) ?: -1
            val scale = sticky?.getIntExtra(android.os.BatteryManager.EXTRA_SCALE, 100) ?: 100
            val pct = if (level >= 0 && scale > 0) (100 * level / scale) else -1
            val status = sticky?.getIntExtra(android.os.BatteryManager.EXTRA_STATUS, -1) ?: -1
            AppJournal.detailed(this, "batterie=$pct% status=$status")
        } catch (_: Exception) { /* optionnel */ }
    }

    private fun alarmeIntent(): PendingIntent = PendingIntent.getBroadcast(
        this, 1, Intent(this, TickReceiver::class.java), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
    )

    private fun planifierTick() {
        val am = getSystemService(AlarmManager::class.java)
        val maintenant = System.currentTimeMillis()
        val delai = (Payload.FENETRE_MS - (maintenant % Payload.FENETRE_MS)) + 300
        val quand = SystemClock.elapsedRealtime() + delai
        try {
            am.setExactAndAllowWhileIdle(AlarmManager.ELAPSED_REALTIME_WAKEUP, quand, alarmeIntent())
        } catch (e: SecurityException) {
            am.setAndAllowWhileIdle(AlarmManager.ELAPSED_REALTIME_WAKEUP, quand, alarmeIntent())
        }
    }

    override fun onDestroy() {
        AppJournal.info(this, "service détruit · majCount=$majCount")
        try { unregisterReceiver(btReceiver) } catch (_: Exception) {}
        getSystemService(AlarmManager::class.java).cancel(alarmeIntent())
        try {
            val adv = getSystemService(BluetoothManager::class.java)?.adapter?.bluetoothLeAdvertiser
            callbackActif?.let { adv?.stopAdvertisingSet(it) }
        } catch (_: SecurityException) {}
        set = null; callbackActif = null; instance = null
        scanResponseSansVersion = false; repliVersionDemande = false
        etat = "arrêté"
        super.onDestroy()
    }
}
