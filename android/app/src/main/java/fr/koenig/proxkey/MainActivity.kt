package fr.koenig.proxkey

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.bluetooth.BluetoothAdapter
import android.bluetooth.BluetoothManager
import android.content.ActivityNotFoundException
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.graphics.Typeface
import android.net.Uri
import android.os.BatteryManager
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.PowerManager
import android.provider.Settings
import android.text.InputType
import android.view.WindowManager
import android.content.ClipData
import android.content.ClipboardManager
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView
import android.widget.Toast
import com.google.android.gms.common.moduleinstall.ModuleInstall
import com.google.android.gms.common.moduleinstall.ModuleInstallRequest
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.codescanner.GmsBarcodeScannerOptions
import com.google.mlkit.vision.codescanner.GmsBarcodeScanning
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

class MainActivity : Activity() {

    companion object {
        private const val REQ_PERMISSIONS = 10
        private const val REQ_ENABLE_BT = 20
    }

    private lateinit var tEtat: TextView
    private lateinit var tDetail: TextView
    private lateinit var swOn: Switch
    private lateinit var bIntervalle: Button
    private lateinit var bTx: Button
    private lateinit var bBatterie: Button
    private lateinit var bActiverBt: Button
    private var emissionEnAttenteBt = false
    private val h = Handler(Looper.getMainLooper())
    private val rafraichir = object : Runnable {
        override fun run() { maj(); h.postDelayed(this, 1000) }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // pas de capture d'ecran ni d'apercu dans les applis recentes (l'ecran d'appairage manipule la cle)
        window.setFlags(WindowManager.LayoutParams.FLAG_SECURE, WindowManager.LayoutParams.FLAG_SECURE)

        val pad = (16 * resources.displayMetrics.density).toInt()
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(pad, pad, pad, pad) }
        tEtat = TextView(this).apply { textSize = 24f; setTypeface(typeface, Typeface.BOLD) }
        tDetail = TextView(this).apply { textSize = 15f; setPadding(0, pad / 2, 0, pad) }
        swOn = Switch(this).apply { text = "Émission du signal"; textSize = 18f }
        BeaconService.migrerPrefsSiBesoin(this)
        bIntervalle = Button(this)
        bTx = Button(this)
        val bScan = Button(this).apply { text = "Appairer : scanner le QR code du PC" }
        val bManuel = Button(this).apply { text = "Appairer : saisir la clé à la main" }
        bBatterie = Button(this).apply {
            text = "Autoriser en arrière-plan (batterie — obligatoire)"
            textSize = 16f
        }
        bActiverBt = Button(this).apply {
            text = "Activer le Bluetooth"
            textSize = 16f
            visibility = android.view.View.GONE
        }
        val bOublier = Button(this).apply { text = "Oublier la clé" }
        val bMaj = Button(this).apply { text = "Vérifier les mises à jour" }
        val bSource = Button(this).apply { text = "Source des mises à jour (URL version.json)" }
        val swNotifMaj = Switch(this).apply {
            text = "Notifier les mises à jour disponibles"
            textSize = 16f
            isChecked = UpdateNotifier.isEnabled(this@MainActivity)
        }
        val bJournal = Button(this).apply { text = "Consulter le journal" }
        val bJournalNiv = Button(this).apply { text = "Niveau journal : …" }
        val info = TextView(this).apply {
            textSize = 13f; setPadding(0, pad, 0, 0)
            text = "v${BuildConfig.VERSION_NAME} (${BuildConfig.VERSION_CODE}) — émission ~100 ms / TX HIGH par défaut. " +
                "Internet : mises à jour (vérif. manuelle ou notification ~12 h, aucune télémétrie). " +
                "La clé est rangée dans le coffre Android (Keystore) et n'est jamais affichée. " +
                "Sans exemption batterie Samsung, l'émission est souvent limitée à ~1 annonce/s."
        }
        AppJournal.init(this)
        UpdateNotifier.ensureChannel(this)
        fun rafraichirNivJournal() {
            bJournalNiv.text = "Niveau journal : " + AppJournal.level(this).name.lowercase()
        }
        rafraichirNivJournal()
        // Batterie / BT en évidence juste sous le switch d'émission
        listOf(tEtat, tDetail, swOn, bActiverBt, bBatterie, bIntervalle, bTx, bScan, bManuel, bOublier, bMaj, bSource, swNotifMaj, bJournal, bJournalNiv, info).forEach { col.addView(it) }
        setContentView(ScrollView(this).apply { addView(col) })

        swOn.setOnCheckedChangeListener { _, on ->
            if (on == BeaconService.isEnabled(this)) return@setOnCheckedChangeListener
            if (on && !KeyVault.hasKey(this)) {
                Toast.makeText(this, "Appairer d'abord avec le PC", Toast.LENGTH_LONG).show()
                swOn.isChecked = false; return@setOnCheckedChangeListener
            }
            if (on && !permissionsOk()) {
                emissionEnAttenteBt = true
                demanderPermissions()
                swOn.isChecked = false
                return@setOnCheckedChangeListener
            }
            if (on && !bluetoothActif()) {
                emissionEnAttenteBt = true
                BeaconService.setEnabled(this, true)
                demarrerActivationBluetooth()
                return@setOnCheckedChangeListener
            }
            AppJournal.info(this, if (on) "démarrage émission demandé (UI)" else "arrêt émission demandé (UI)")
            BeaconService.setEnabled(this, on)
            if (on) {
                BeaconService.start(this)
                if (!exclusionBatterie()) {
                    Toast.makeText(this, "Autorisez l'arrière-plan batterie pour un débit stable", Toast.LENGTH_LONG).show()
                    h.postDelayed({ demanderExclusionBatterie() }, 600)
                }
            } else BeaconService.stop(this)
        }
        bActiverBt.setOnClickListener { demarrerActivationBluetooth() }
        bIntervalle.setOnClickListener {
            val valeurs = BeaconService.INTERVALLES_MS
            val libelles = arrayOf("100 ms (défaut, réactif)", "250 ms", "1 s (économie)")
            AlertDialog.Builder(this).setTitle("Intervalle d'émission")
                .setSingleChoiceItems(libelles, valeurs.indexOf(BeaconService.intervalleMs(this)).coerceAtLeast(0)) { d, i ->
                    BeaconService.setIntervalleMs(this, valeurs[i]); d.dismiss(); redemarrerEmission(); maj()
                }.setNegativeButton("Annuler", null).show()
        }
        bTx.setOnClickListener {
            val libelles = arrayOf("LOW (économie)", "MEDIUM", "HIGH (défaut, meilleure portée)")
            AlertDialog.Builder(this).setTitle("Puissance d'émission (TX)")
                .setSingleChoiceItems(libelles, BeaconService.txNiveau(this)) { d, i ->
                    BeaconService.setTxNiveau(this, i); d.dismiss(); redemarrerEmission(); maj()
                }.setNegativeButton("Annuler", null).show()
        }
        bMaj.setOnClickListener { verifierMisesAJour() }
        bSource.setOnClickListener { saisirSourceMaj() }
        swNotifMaj.setOnCheckedChangeListener { _, on ->
            UpdateNotifier.setEnabled(this, on)
            AppJournal.info(this, "notif maj : " + if (on) "on" else "off")
            if (on) demanderPermissions()
        }
        bJournal.setOnClickListener { afficherJournal() }
        bJournalNiv.setOnClickListener {
            val niveaux = arrayOf("info", "détaillé")
            val cur = if (AppJournal.level(this) == AppJournal.Level.DETAILED) 1 else 0
            AlertDialog.Builder(this).setTitle("Niveau du journal")
                .setSingleChoiceItems(niveaux, cur) { d, i ->
                    AppJournal.setLevel(this, if (i == 1) AppJournal.Level.DETAILED else AppJournal.Level.INFO)
                    rafraichirNivJournal(); d.dismiss()
                }.setNegativeButton("Annuler", null).show()
        }
        bScan.setOnClickListener { scannerQr() }
        bManuel.setOnClickListener {
            val e = EditText(this).apply {
                inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
                hint = "64 caractères hexadécimaux ou PXK1:…"
            }
            AlertDialog.Builder(this).setTitle("Clé d'appairage").setView(e)
                .setPositiveButton("Enregistrer") { _, _ -> appairer(e.text.toString()); e.setText("") }
                .setNegativeButton("Annuler", null).show()
        }
        bBatterie.setOnClickListener { demanderExclusionBatterie() }
        bOublier.setOnClickListener {
            AlertDialog.Builder(this).setTitle("Oublier la clé ?")
                .setMessage("Le PC ne reconnaîtra plus ce téléphone jusqu'à un nouvel appairage.")
                .setPositiveButton("Oublier") { _, _ ->
                    AppJournal.info(this, "clé oubliée · clé absente")
                    BeaconService.setEnabled(this, false); BeaconService.stop(this); KeyVault.clear(this); maj()
                }.setNegativeButton("Annuler", null).show()
        }
        demanderPermissions()
        // Au premier lancement 1.2 : rappeler l'exemption batterie si l'émission est déjà active
        if (BeaconService.isEnabled(this) && !exclusionBatterie()) {
            h.postDelayed({
                if (!isFinishing && !exclusionBatterie()) demanderExclusionBatterie()
            }, 1200)
        }
    }

    override fun onResume() { super.onResume(); h.post(rafraichir) }
    override fun onPause() { h.removeCallbacks(rafraichir); super.onPause() }

    private fun scannerQr() {
        val indisponible = {
            Toast.makeText(this, "Scanner QR indisponible : utilisez la saisie manuelle", Toast.LENGTH_LONG).show()
        }
        try {
            val options = GmsBarcodeScannerOptions.Builder()
                .setBarcodeFormats(Barcode.FORMAT_QR_CODE)
                .build()
            val scanner = GmsBarcodeScanning.getClient(this, options)
            try {
                scanner.startScan()
                    .addOnSuccessListener { barcode ->
                        try { barcode.rawValue?.let { appairer(it) } } catch (e: Exception) { indisponible() }
                    }
                    .addOnCanceledListener { /* noop */ }
                    .addOnFailureListener { _ ->
                        indisponible()
                        demanderModuleScanner(scanner)
                    }
            } catch (e: Exception) {
                indisponible()
            }
        } catch (e: Exception) {
            indisponible()
        }
    }

    /** Si le module Google Code Scanner manque, demande son telechargement a Play Services (sans bloquer ni planter). */
    private fun demanderModuleScanner(scanner: com.google.mlkit.vision.codescanner.GmsBarcodeScanner) {
        try {
            val client = ModuleInstall.getClient(this)
            client.installModules(ModuleInstallRequest.newBuilder().addApi(scanner).build())
                .addOnFailureListener { /* noop */ }
        } catch (_: Exception) {}
    }

    private fun redemarrerEmission() {
        if (BeaconService.isEnabled(this)) { BeaconService.stop(this); h.postDelayed({ BeaconService.start(this) }, 500) }
    }

    private fun verifierMisesAJour() {
        if (UpdateConfig.urlEffective(this) == null) {
            Toast.makeText(this, "Compte GitHub non configuré", Toast.LENGTH_LONG).show()
            saisirCompteGithub()
            return
        }
        Toast.makeText(this, "Vérification en cours…", Toast.LENGTH_SHORT).show()
        UpdateChecker.verifier(this) { r ->
            if (isFinishing || isDestroyed) return@verifier
            when (r) {
                is UpdateResult.SourceNonConfiguree -> {
                    Toast.makeText(this, "Compte GitHub non configuré", Toast.LENGTH_LONG).show()
                    saisirCompteGithub()
                }
                is UpdateResult.AJour ->
                    Toast.makeText(this, "Déjà à jour (version ${BuildConfig.VERSION_NAME})", Toast.LENGTH_LONG).show()
                is UpdateResult.Erreur ->
                    Toast.makeText(this, "Vérification impossible : ${r.message}", Toast.LENGTH_LONG).show()
                is UpdateResult.Disponible -> proposerInstallation(r.info)
            }
        }
    }

    private fun proposerInstallation(info: UpdateInfo) {
        AlertDialog.Builder(this).setTitle("Version ${info.versionName} disponible")
            .setMessage(
                buildString {
                    append("Version installée : ${BuildConfig.VERSION_NAME}\n")
                    if (info.notes.isNotBlank()) append("\n${info.notes}\n")
                    append("\nTélécharger et installer ? (SHA-256 vérifié avant installation)")
                }
            )
            .setPositiveButton("Installer") { _, _ -> installerMiseAJour(info) }
            .setNegativeButton("Plus tard", null).show()
    }

    private fun installerMiseAJour(info: UpdateInfo) {
        if (!packageManager.canRequestPackageInstalls()) {
            Toast.makeText(this, "Autorisez d'abord l'installation depuis cette appli, puis relancez la mise à jour", Toast.LENGTH_LONG).show()
            try {
                startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:$packageName")))
            } catch (_: Exception) {}
            return
        }
        Toast.makeText(this, "Téléchargement en cours…", Toast.LENGTH_SHORT).show()
        UpdateChecker.installer(this, info) { erreur ->
            if (erreur != null) Toast.makeText(this, "Mise à jour impossible : $erreur", Toast.LENGTH_LONG).show()
        }
    }

    private fun saisirCompteGithub() {
        val e = EditText(this).apply {
            inputType = InputType.TYPE_CLASS_TEXT
            setText(UpdateConfig.ownerEffectif(this@MainActivity))
            hint = "compte-github"
        }
        AlertDialog.Builder(this).setTitle("Compte GitHub")
            .setMessage("Compte GitHub non configuré. Indiquez le compte qui publie les Releases (dépôt ${UpdateConfig.GITHUB_REPO}).")
            .setView(e)
            .setPositiveButton("Enregistrer") { _, _ ->
                val owner = e.text.toString().trim()
                if (owner.isEmpty() || owner.contains('/') || owner.contains(' ') || owner.contains(':')) {
                    Toast.makeText(this, "Nom de compte invalide", Toast.LENGTH_LONG).show()
                } else {
                    UpdateConfig.setGithub(this, owner, UpdateConfig.repoEffectif(this))
                    Toast.makeText(this, "Compte GitHub enregistré", Toast.LENGTH_SHORT).show()
                }
            }
            .setNegativeButton("Annuler", null).show()
    }

    private fun saisirSourceMaj() {
        if (UpdateConfig.urlEffective(this) == null) {
            saisirCompteGithub()
            return
        }
        val e = EditText(this).apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI
            setText(UpdateConfig.urlPersonnalisee(this@MainActivity))
            hint = UpdateConfig.urlParDefaut(this@MainActivity) ?: "https://github.com/…/version.json"
        }
        AlertDialog.Builder(this).setTitle("Source des mises à jour")
            .setMessage("Laisser vide pour utiliser GitHub Releases. URL personnalisée : HTTPS vers github.com / objects.githubusercontent.com / release-assets.githubusercontent.com uniquement.")
            .setView(e)
            .setPositiveButton("Enregistrer") { _, _ ->
                val v = e.text.toString().trim()
                if (v.isNotEmpty() && !UpdateConfig.urlAutorisee(v)) {
                    Toast.makeText(this, "URL GitHub HTTPS requise", Toast.LENGTH_LONG).show()
                } else {
                    UpdateConfig.setUrlPersonnalisee(this, v)
                    Toast.makeText(this, "Source enregistrée", Toast.LENGTH_SHORT).show()
                }
            }
            .setNegativeButton("Annuler", null)
            .setNeutralButton("Compte") { _, _ -> saisirCompteGithub() }
            .show()
    }

    private fun appairer(texte: String) {
        val raw = KeyVault.parsePairing(texte)
        if (raw == null) {
            AppJournal.info(this, "appairage échoué : QR/clé non reconnus")
            Toast.makeText(this, "QR code ou clé non reconnus", Toast.LENGTH_LONG).show(); return
        }
        BeaconService.stop(this)
        KeyVault.store(this, raw) // efface le tableau apres import
        val kid = KeyVault.keyIdHex(this)
        AppJournal.info(this, "appairage OK · clé présente keyId=$kid")
        Toast.makeText(this, "Appairé (clé $kid)", Toast.LENGTH_LONG).show()
        if (permissionsOk()) { BeaconService.setEnabled(this, true); BeaconService.start(this) } else demanderPermissions()
        maj()
    }

    private fun permissionsOk(): Boolean {
        val advertise = checkSelfPermission(Manifest.permission.BLUETOOTH_ADVERTISE) == PackageManager.PERMISSION_GRANTED
        val connect = checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT) == PackageManager.PERMISSION_GRANTED
        return advertise && connect
    }

    private fun demanderPermissions() {
        val manquantes = listOf(
            Manifest.permission.BLUETOOTH_ADVERTISE,
            Manifest.permission.BLUETOOTH_CONNECT,
            Manifest.permission.POST_NOTIFICATIONS,
        ).filter { checkSelfPermission(it) != PackageManager.PERMISSION_GRANTED }
        if (manquantes.isNotEmpty()) requestPermissions(manquantes.toTypedArray(), REQ_PERMISSIONS)
    }

    private fun bluetoothActif(): Boolean {
        return try {
            getSystemService(BluetoothManager::class.java)?.adapter?.isEnabled == true
        } catch (e: SecurityException) {
            AppJournal.info(this, "lecture état BT refusée (permission)")
            false
        }
    }

    private fun demarrerActivationBluetooth(intentEchoue: Boolean = false) {
        val action = BluetoothEnableDecision.decide(
            apiLevel = Build.VERSION.SDK_INT,
            advertiseAccordee = checkSelfPermission(Manifest.permission.BLUETOOTH_ADVERTISE) == PackageManager.PERMISSION_GRANTED,
            connectAccordee = checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT) == PackageManager.PERMISSION_GRANTED,
            bluetoothActif = bluetoothActif(),
            intentActivationEchoue = intentEchoue,
        )
        when (action) {
            BluetoothEnableAction.DemanderPermissions -> {
                AppJournal.info(this, "BT : permissions manquantes → demande")
                Toast.makeText(this, "Autorisez Bluetooth (émission et connexion) pour activer le signal", Toast.LENGTH_LONG).show()
                demanderPermissions()
            }
            BluetoothEnableAction.DemanderActivation -> {
                AppJournal.info(this, "BT : dialogue système d'activation")
                try {
                    @Suppress("DEPRECATION")
                    startActivityForResult(Intent(BluetoothAdapter.ACTION_REQUEST_ENABLE), REQ_ENABLE_BT)
                } catch (e: ActivityNotFoundException) {
                    AppJournal.info(this, "BT : intent activation introuvable → réglages")
                    demarrerActivationBluetooth(intentEchoue = true)
                } catch (e: SecurityException) {
                    AppJournal.info(this, "BT : SecurityException sur activation → réglages")
                    demarrerActivationBluetooth(intentEchoue = true)
                }
            }
            BluetoothEnableAction.OuvrirReglages -> {
                AppJournal.info(this, "BT : ouverture des réglages Bluetooth")
                Toast.makeText(this, "Activez le Bluetooth dans les réglages, puis revenez ici", Toast.LENGTH_LONG).show()
                try {
                    startActivity(Intent(Settings.ACTION_BLUETOOTH_SETTINGS))
                } catch (e: ActivityNotFoundException) {
                    AppJournal.info(this, "BT : réglages Bluetooth introuvables")
                    Toast.makeText(this, "Impossible d'ouvrir les réglages Bluetooth", Toast.LENGTH_LONG).show()
                }
            }
            BluetoothEnableAction.Rien -> {
                if (BeaconService.isEnabled(this)) BeaconService.start(this)
            }
        }
    }

    @Deprecated("Deprecated in Java")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        @Suppress("DEPRECATION")
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode != REQ_ENABLE_BT) return
        if (resultCode == RESULT_OK || bluetoothActif()) {
            AppJournal.info(this, "BT : activation acceptée")
            emissionEnAttenteBt = false
            if (BeaconService.isEnabled(this)) BeaconService.start(this)
            else if (KeyVault.hasKey(this) && permissionsOk()) {
                BeaconService.setEnabled(this, true)
                BeaconService.start(this)
            }
            maj()
        } else {
            AppJournal.info(this, "BT : activation refusée → réglages")
            Toast.makeText(this, "Bluetooth non activé : ouverture des réglages", Toast.LENGTH_LONG).show()
            demarrerActivationBluetooth(intentEchoue = true)
        }
    }

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode != REQ_PERMISSIONS) return
        if (!permissionsOk()) {
            AppJournal.info(this, "BT : permissions refusées")
            Toast.makeText(this, "Permissions Bluetooth requises pour émettre le signal", Toast.LENGTH_LONG).show()
            emissionEnAttenteBt = false
            return
        }
        AppJournal.info(this, "BT : permissions accordées")
        if (emissionEnAttenteBt || BeaconService.isEnabled(this)) {
            if (!bluetoothActif()) demarrerActivationBluetooth()
            else {
                emissionEnAttenteBt = false
                BeaconService.setEnabled(this, true)
                BeaconService.start(this)
            }
        }
        maj()
    }

    private fun exclusionBatterie(): Boolean =
        getSystemService(PowerManager::class.java).isIgnoringBatteryOptimizations(packageName)

    @android.annotation.SuppressLint("BatteryLife")
    private fun demanderExclusionBatterie() {
        if (exclusionBatterie()) {
            startActivity(Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)); return
        }
        startActivity(Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:$packageName")))
    }

    private fun maj() {
        val cle = KeyVault.hasKey(this)
        val actif = BeaconService.instance != null
        val bat = registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
        val niveau = bat?.let {
            val l = it.getIntExtra(BatteryManager.EXTRA_LEVEL, -1); val s = it.getIntExtra(BatteryManager.EXTRA_SCALE, 100)
            if (l >= 0) l * 100 / s else -1
        } ?: -1
        tEtat.text = when {
            !cle -> "Non appairé"
            actif -> "Signal émis"
            else -> "Émission arrêtée"
        }
        val fmt = SimpleDateFormat("HH:mm:ss", Locale.FRANCE)
        val maj = if (BeaconService.derniereMaj > 0) fmt.format(Date(BeaconService.derniereMaj)) else "—"
        val btOn = bluetoothActif()
        val btEteint = BeaconService.etat.contains("Bluetooth éteint", ignoreCase = true) ||
            (BeaconService.isEnabled(this) && !btOn)
        tDetail.text = buildString {
            append("État : ${BeaconService.etat}\n")
            append("Clé : ${if (cle) "identifiant ${KeyVault.keyIdHex(this@MainActivity)}" else "aucune"}\n")
            append("Dernier code émis : $maj  (fenêtre ${BeaconService.compteurEmis})\n")
            append("Mises à jour depuis le démarrage : ${BeaconService.majCount}\n")
            append("Batterie : ${if (niveau >= 0) "$niveau %" else "?"}\n")
            append("Exclusion optimisation batterie : ${if (exclusionBatterie()) "oui" else "NON (à autoriser)"}\n")
            append("Bluetooth : ${when {
                !permissionsOk() -> "permissions à accorder"
                !btOn -> "éteint"
                else -> "allumé"
            }}")
        }
        if (swOn.isChecked != BeaconService.isEnabled(this)) swOn.isChecked = BeaconService.isEnabled(this)
        bIntervalle.text = "Intervalle d'émission : ${BeaconService.libelleIntervalle(BeaconService.intervalleMs(this))}"
        bTx.text = "Puissance TX : ${BeaconService.libelleTx(BeaconService.txNiveau(this))}"
        bBatterie.text = if (exclusionBatterie())
            "Arrière-plan batterie : OK (ouvrir les réglages)"
        else
            "Autoriser en arrière-plan (batterie — obligatoire)"
        bActiverBt.visibility = if (btEteint || !btOn && BeaconService.isEnabled(this))
            android.view.View.VISIBLE else android.view.View.GONE
    }

    /** Consultation + export du journal (partage texte / presse-papiers, sans permission réseau). */
    private fun afficherJournal() {
        val texte = AppJournal.readTail(this)
        val tv = TextView(this).apply {
            text = texte
            textSize = 11f
            typeface = Typeface.MONOSPACE
            setTextIsSelectable(true)
            setPadding(24, 16, 24, 16)
        }
        val scroll = ScrollView(this).apply { addView(tv) }
        AlertDialog.Builder(this)
            .setTitle("Journal local")
            .setView(scroll)
            .setPositiveButton("Partager") { _, _ ->
                val send = Intent(Intent.ACTION_SEND).apply {
                    type = "text/plain"
                    putExtra(Intent.EXTRA_SUBJECT, "Proximité PC journal")
                    putExtra(Intent.EXTRA_TEXT, texte)
                }
                startActivity(Intent.createChooser(send, "Exporter le journal"))
            }
            .setNeutralButton("Presse-papiers") { _, _ ->
                val cm = getSystemService(ClipboardManager::class.java)
                cm.setPrimaryClip(ClipData.newPlainText("journal", texte))
                Toast.makeText(this, "Journal copié", Toast.LENGTH_SHORT).show()
            }
            .setNegativeButton("Fermer", null)
            .show()
    }
}