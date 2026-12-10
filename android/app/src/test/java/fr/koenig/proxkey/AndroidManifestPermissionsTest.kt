package fr.koenig.proxkey

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class AndroidManifestPermissionsTest {
    @Test
    fun manifest_declare_advertise_et_connect_sans_localisation() {
        val root = File(".").canonicalFile
        val candidates = listOf(
            File(root, "src/main/AndroidManifest.xml"),
            File(root, "app/src/main/AndroidManifest.xml"),
            File(root.parentFile, "app/src/main/AndroidManifest.xml"),
            File(root.parentFile?.parentFile, "app/src/main/AndroidManifest.xml"),
        )
        val manifest = candidates.firstOrNull { it.isFile }
            ?: error("AndroidManifest.xml introuvable depuis ${root.absolutePath}")
        val text = manifest.readText()
        assertTrue(
            "BLUETOOTH_ADVERTISE manquant",
            text.contains("android.permission.BLUETOOTH_ADVERTISE"),
        )
        assertTrue(
            "BLUETOOTH_CONNECT manquant",
            text.contains("android.permission.BLUETOOTH_CONNECT"),
        )
        assertFalse(
            "ACCESS_FINE_LOCATION ne doit pas être déclaré",
            text.contains("ACCESS_FINE_LOCATION"),
        )
        assertFalse(
            "BLUETOOTH_SCAN ne doit pas être déclaré",
            text.contains("BLUETOOTH_SCAN"),
        )
    }
}
