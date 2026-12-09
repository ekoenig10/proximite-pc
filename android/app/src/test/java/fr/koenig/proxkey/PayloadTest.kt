package fr.koenig.proxkey

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Test

class PayloadTest {
    @Test
    fun build_longueur_et_champs() {
        val keyId = byteArrayOf(0x63, 0x0d, 0xcd.toByte(), 0x29)
        val tag = ByteArray(10) { it.toByte() }
        val p = Payload.build(keyId, 1000L, tag)
        assertEquals(19, p.size)
        assertEquals(Payload.VERSION, p[0])
        assertArrayEquals(keyId, p.copyOfRange(1, 5))
        assertArrayEquals(KeyVault.be4(1000L), p.copyOfRange(5, 9))
        assertArrayEquals(tag, p.copyOfRange(9, 19))
    }
}
