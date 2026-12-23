package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.ui.screens.twoPanes
import com.seroteknoloji.commandcenter.ui.shell.navItemExtent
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
        assertFalse(twoPanes(366f))
        assertTrue(twoPanes(800f))
    }

    /** Sığıyorsa eşit bölünür; sığmıyorsa öğe küçülmez ve sondaki yarım görünür. */
    @Test fun navItemsStayTouchable() {
        assertEquals(73.5f, navItemExtent(294f, 4, 64f), 0.01f)
        val many = navItemExtent(294f, 12, 64f)
        assertTrue(many >= 64f)
        assertEquals(0.5f, (294f / many) % 1f, 0.01f)
        assertTrue(navItemExtent(40f, 12, 56f) > 0f)
        assertTrue(navItemExtent(294f, 0, 64f) > 0f)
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
