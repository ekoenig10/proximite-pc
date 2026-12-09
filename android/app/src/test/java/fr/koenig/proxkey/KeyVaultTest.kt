package fr.koenig.proxkey

import org.json.JSONObject
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test
import java.nio.charset.StandardCharsets

class KeyVaultTest {
    @Test
    fun parse_pairing_hex() {
        val key = ByteArray(32) { it.toByte() }
        val hex = KeyVault.bytesToHex(key)
        assertArrayEquals(key, KeyVault.parsePairing(hex))
        assertNull(KeyVault.parsePairing("trop-court"))
        assertNotNull(KeyVault.parsePairing(hex.uppercase()))
    }

    @Test
    fun be4_big_endian() {
        assertArrayEquals(byteArrayOf(0, 0, 0x03, 0xe8.toByte()), KeyVault.be4(1000L))
    }

    @Test
    fun vecteurs_pxk1_partages() {
        val stream = javaClass.classLoader!!.getResourceAsStream("pxk1-vectors.json")
            ?: error("pxk1-vectors.json manquant dans les resources de test")
        val json = JSONObject(String(stream.readBytes(), StandardCharsets.UTF_8))
        val vectors = json.getJSONArray("vectors")
        for (i in 0 until vectors.length()) {
            val v = vectors.getJSONObject(i)
            val key = KeyVault.hexToBytes(v.getString("keyHex"))
            val counter = v.getLong("counter")
            val tagHex = v.getString("tagHex")
            val payloadHex = v.getString("payloadHex")
            val tag = KeyVault.computeTag(key, counter)
            assertEquals(tagHex, KeyVault.bytesToHex(tag))
            val keyId = java.security.MessageDigest.getInstance("SHA-256").digest(key).copyOf(4)
            val payload = Payload.build(keyId, counter, tag)
            assertEquals(payloadHex, KeyVault.bytesToHex(payload))
        }
    }
}
