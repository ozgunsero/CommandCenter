package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.protocol.ProtocolJson
import com.seroteknoloji.commandcenter.ui.widgets.CellRect
import com.seroteknoloji.commandcenter.ui.widgets.DefaultLayout
import com.seroteknoloji.commandcenter.ui.widgets.LayoutDoc
import com.seroteknoloji.commandcenter.ui.widgets.LayoutRules
import com.seroteknoloji.commandcenter.ui.widgets.PageGrid
import com.seroteknoloji.commandcenter.ui.widgets.PageSpec
import com.seroteknoloji.commandcenter.ui.widgets.WidgetCatalog
import com.seroteknoloji.commandcenter.ui.widgets.WidgetSpec
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class WidgetLayoutTest {
    /** Hazır düzende hiçbir widget ızgaradan taşmaz ya da diğerinin üstüne binmez. */
    @Test fun defaultLayoutPlacesEveryWidget() = PageGrid.entries.forEach { g ->
        DefaultLayout.pages.forEach { p ->
            assertEquals("${p.id} $g", p.widgets.filter { it.rect(g) != null }.map { it.id }, LayoutRules.placed(p, g).map { it.first.id })
        }
    }

    @Test fun defaultLayoutRespectsMinimumSizes() = DefaultLayout.pages.flatMap { it.widgets }.forEach { w ->
        val def = checkNotNull(WidgetCatalog.find(w.type)) { "${w.id}: ${w.type} katalogda yok" }
        listOfNotNull(w.portrait, w.landscape).forEach { assertTrue("${w.id} $it", it.w >= def.min.w && it.h >= def.min.h) }
        w.options.forEach { (k, v) ->
            val o = def.options.first { it.key == k }
            assertTrue("${w.id} $k=$v", o.choices.isEmpty() || o.choices.any { it.first == v })
        }
    }

    @Test fun catalogTypesAreUniqueAndTouchable() {
        assertEquals(WidgetCatalog.all.size, WidgetCatalog.all.map { it.type }.toSet().size)
        WidgetCatalog.all.forEach { assertTrue(it.type, CellRect(0, 0, it.min.w, it.min.h).let { r -> r.fits(PageGrid.Portrait) && r.fits(PageGrid.Landscape) }) }
    }

    @Test fun badPlacementsAreSkippedNotFatal() {
        val p = PageSpec("p", "P", "x", listOf(
            WidgetSpec("a", "t", portrait = CellRect(0, 0, 3, 3)),
            WidgetSpec("over", "t", portrait = CellRect(2, 2, 2, 2)),
            WidgetSpec("out", "t", portrait = CellRect(4, 0, 3, 1)),
            WidgetSpec("a", "t", portrait = CellRect(3, 3, 1, 1)),
            WidgetSpec("hidden", "t", landscape = CellRect(0, 0, 1, 1)),
            WidgetSpec("b", "t", portrait = CellRect(3, 0, 3, 3)),
        ))
        assertEquals(listOf("a", "b"), LayoutRules.placed(p, PageGrid.Portrait).map { it.first.id })
        assertEquals(listOf("hidden"), LayoutRules.placed(p, PageGrid.Landscape).map { it.first.id })
    }

    /** Büyütülmüş widget, yeni yönde yeri olmasa da döndürünce açık kalır; kapanınca o yönün düzenine dönülür. */
    @Test fun expandedWidgetSurvivesRotation() {
        val p = PageSpec("p", "P", "x", listOf(
            WidgetSpec("a", "t", portrait = CellRect(0, 0, 3, 3), landscape = CellRect(0, 0, 3, 3)),
            WidgetSpec("tall", "t", portrait = CellRect(3, 0, 3, 3)),
        ))
        fun ids(keep: String?) = LayoutRules.placedWith(p, PageGrid.Landscape, keep).map { it.first.id }
        assertEquals(listOf("a", "tall"), ids("tall"))
        assertEquals(listOf("a"), ids(null))
        assertEquals(listOf("a"), ids("a"))
        assertEquals(listOf("a"), ids("yok"))
    }

    /** Daha yeni bir PC'nin bilinmeyen alanları düzeni okunmaz kılmaz. */
    @Test fun layoutSurvivesJsonAndUnknownFields() {
        assertEquals(DefaultLayout, ProtocolJson.decodeFromString(LayoutDoc.serializer(), ProtocolJson.encodeToString(LayoutDoc.serializer(), DefaultLayout)))
        val doc = ProtocolJson.decodeFromString(LayoutDoc.serializer(),
            """{"version":2,"theme":"x","pages":[{"id":"p","title":"P","icon":"y","color":1,"widgets":[{"id":"a","type":"future","portrait":{"x":0,"y":0,"w":1,"h":1}}]}]}""")
        assertEquals("future", doc.pages.single().widgets.single().type)
    }
}
