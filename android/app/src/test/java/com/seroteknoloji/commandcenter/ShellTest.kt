package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.ui.screens.previewColumns
import com.seroteknoloji.commandcenter.ui.shell.PageBadge
import com.seroteknoloji.commandcenter.ui.shell.allBadge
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
