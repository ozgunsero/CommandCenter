package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.ui.screens.previewColumns
import com.seroteknoloji.commandcenter.ui.shell.PageBadge
import com.seroteknoloji.commandcenter.ui.shell.allBadge
import com.seroteknoloji.commandcenter.ui.shell.navExtent
import com.seroteknoloji.commandcenter.ui.shell.pageBadge
import com.seroteknoloji.commandcenter.ui.shell.usesRail
import com.seroteknoloji.commandcenter.ui.widgets.PageSpec
import com.seroteknoloji.commandcenter.ui.widgets.WidgetSpec
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ShellTest {
    @Test fun railOnShortOrWideWindows() {
        assertFalse(usesRail(366f, 800f))
        assertTrue(usesRail(800f, 366f))
        assertTrue(usesRail(800f, 1280f))
    }

    @Test fun previewsUseTheRoomAvailable() {
        assertEquals(3, previewColumns(366f, landscape = false))
        assertEquals(4, previewColumns(728f, landscape = true))
        assertEquals(5, previewColumns(760f, landscape = false))
    }

    /** Sayfalar sığıyorsa çubuğu eşit paylaşır; sığmıyorsa hep yarım bir ikon görünür ve hiçbiri 48 dp'nin altına inmez. */
    @Test fun navigationHintsAtPagesBeyondTheEdge() {
        assertEquals(73.25f, navExtent(293f, 4, 56f, Float.MAX_VALUE), 0.01f)
        assertEquals(58.6f, navExtent(293f, 5, 56f, Float.MAX_VALUE), 0.01f)
        assertEquals(72f, navExtent(286f, 2, 52f, 72f), 0.01f)
        for (room in listOf(200f, 253f, 286f, 293f, 340f, 700f)) for (n in 1..12) for (min in listOf(52f, 56f)) {
            val e = navExtent(room, n, min, 1000f)
            assertTrue("$room $n $min → $e", e >= min)
            if (n * min > room) assertEquals("$room $n $min", 0.5f, (room / e) % 1f, 0.01f)
        }
    }

    /** Gezinmede görünmeyen sayfaların rozeti "Tümü"de toplanır; yoksa yeni sürüm sayısız noktadır. */
    @Test fun allPagesCarriesHiddenBadges() {
        assertNull(allBadge(listOf(null, null), update = false))
        assertEquals(PageBadge(0, "güncelleme hazır", false), allBadge(emptyList(), update = true))
        val b = allBadge(listOf(PageBadge(2, "2 uyarı", true), null, PageBadge(1, "1 aktarım", false)), update = true)
        assertEquals(PageBadge(3, "2 uyarı, 1 aktarım", true), b)
    }

    @Test fun badgesFollowTheWidgetsOnThePage() {
        fun page(vararg types: String) = PageSpec("p", "P", "x", types.map { WidgetSpec(it, it) })
        assertNull(pageBadge(page("gauge"), alerts = 3, transfers = 2))
        assertNull(pageBadge(page("alerts", "queue"), alerts = 0, transfers = 0))
        assertEquals("3 uyarı", pageBadge(page("alerts"), 3, 2)?.label)
        val both = pageBadge(page("alerts", "queue"), 3, 2)!!
        assertEquals(5, both.count)
        assertEquals("3 uyarı, 2 aktarım", both.label)
        assertFalse(pageBadge(page("queue"), 3, 2)!!.urgent)
    }
}
