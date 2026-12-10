package fr.koenig.proxkey

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class AdvertisePayloadsTest {
    private val pxk1 = ByteArray(Payload.PXK1_LENGTH) { it.toByte() }
    private val version = byteArrayOf(0x29, 0x69, 0x11, 0x22) // 10601

    @Test
    fun annonce_principale_pxk1_seul_sous_0xFFFF() {
        val s = AdvertisePayloads.announceSections(pxk1)
        assertEquals(1, s.size)
        assertTrue(s.containsKey(Payload.COMPANY_ID))
        assertEquals(Payload.PXK1_LENGTH, s.getValue(Payload.COMPANY_ID).size)
        assertEquals(23, AdvertisePayloads.totalAdBytes(s))
    }

    @Test
    fun scan_response_ids_distincts_pas_ecrasement() {
        val s = AdvertisePayloads.scanResponseSections(pxk1, version, includeVersion = true)
        assertEquals(2, s.size)
        assertTrue(s.containsKey(Payload.COMPANY_ID))
        assertTrue(s.containsKey(Payload.COMPANY_ID_VERSION))
        assertEquals(Payload.COMPANY_ID, 0xFFFF)
        assertEquals(Payload.COMPANY_ID_VERSION, 0xFFFE)
        assertFalse(AdvertisePayloads.wouldOverwriteCompanyId(s.keys))
        assertEquals(Payload.PXK1_LENGTH, s.getValue(Payload.COMPANY_ID).size)
        assertEquals(Payload.VERSION_DATA_LENGTH, s.getValue(Payload.COMPANY_ID_VERSION).size)
        assertEquals(31, AdvertisePayloads.totalAdBytes(s))
    }

    @Test
    fun scan_response_sans_version_pxk1_seul() {
        val s = AdvertisePayloads.scanResponseSections(pxk1, version, includeVersion = false)
        assertEquals(1, s.size)
        assertEquals(23, AdvertisePayloads.totalAdBytes(s))
    }

    @Test
    fun garde_fou_deux_sections_meme_company_id() {
        assertTrue(AdvertisePayloads.wouldOverwriteCompanyId(listOf(0xFFFF, 0xFFFF)))
        assertFalse(AdvertisePayloads.wouldOverwriteCompanyId(listOf(0xFFFF, 0xFFFE)))
        // Simulation du bug 1.6.0 : deux addManufacturerData(0xFFFF, …)
        val bugIds = listOf(Payload.COMPANY_ID, Payload.COMPANY_ID)
        assertTrue(
            "deux sections sous le même company ID écrasent le SparseArray",
            AdvertisePayloads.wouldOverwriteCompanyId(bugIds),
        )
    }

    @Test
    fun company_id_version_different_de_pxk1() {
        assertTrue(Payload.COMPANY_ID != Payload.COMPANY_ID_VERSION)
    }
}
