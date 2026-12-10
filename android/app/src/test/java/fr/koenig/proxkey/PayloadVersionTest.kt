package fr.koenig.proxkey

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class PayloadVersionTest {
    @Test
    fun version_data_4_octets_et_scan_response_31() {
        val mark = byteArrayOf(0x11, 0x22)
        val data = Payload.buildVersionData(10600, mark)
        assertEquals(Payload.VERSION_DATA_LENGTH, data.size)
        assertEquals(0x29, data[0].toInt() and 0xFF) // 10600 >> 8
        assertEquals(0x68, data[1].toInt() and 0xFF) // 10600 & 0xFF
        assertArrayEquals(mark, data.copyOfRange(2, 4))
        assertEquals(31, Payload.scanResponseAdLengthBytes())
    }

    @Test
    fun version_mark_deterministe_et_tronquee() {
        val key = ByteArray(32) { (it + 1).toByte() }
        val a = KeyVault.computeVersionMark(key, 1000L, 10600)
        val b = KeyVault.computeVersionMark(key, 1000L, 10600)
        assertEquals(2, a.size)
        assertArrayEquals(a, b)
        val other = KeyVault.computeVersionMark(key, 1001L, 10600)
        assertTrue(!a.contentEquals(other))
    }

    @Test
    fun pxk1_reste_19_octets() {
        val keyId = byteArrayOf(1, 2, 3, 4)
        val tag = ByteArray(10) { it.toByte() }
        assertEquals(19, Payload.build(keyId, 42L, tag).size)
        assertEquals(Payload.PXK1_LENGTH, 19)
    }
}
