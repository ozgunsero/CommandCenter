package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.data.LayoutStore
import com.seroteknoloji.commandcenter.protocol.ProtocolJson
import com.seroteknoloji.commandcenter.ui.widgets.clockAngles
import com.seroteknoloji.commandcenter.ui.widgets.CellSize
import com.seroteknoloji.commandcenter.ui.widgets.DefaultLayout
import com.seroteknoloji.commandcenter.ui.widgets.LayoutDoc
import com.seroteknoloji.commandcenter.ui.widgets.LayoutState
import com.seroteknoloji.commandcenter.ui.widgets.PageSpec
import com.seroteknoloji.commandcenter.ui.widgets.WidgetCatalog
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.widgets.pageIcon
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.io.File

/** PC'deki düzenleyici widget'ları contracts/widgets-v1.json'dan bilir; telefonun tanımları onunla aynı olmalıdır. */
class WidgetContractTest {
    private val contract = ProtocolJson.parseToJsonElement(File("../../contracts/widgets-v1.json").readText()).jsonObject
    private fun JsonObject.text(key: String) = getValue(key).jsonPrimitive.content

    @Test fun widgetTypesMatch() {
        val pc = contract.getValue("widgets").jsonArray.map { it.jsonObject }.associateBy { it.text("type") }
        assertEquals(WidgetCatalog.all.map { it.type }.toSet(), pc.keys)
        WidgetCatalog.all.forEach { d ->
            val w = pc.getValue(d.type); val min = w.getValue("min").jsonObject
            assertEquals(d.type, listOf(d.title, d.description, d.icon.name, d.category.label), listOf(w.text("title"), w.text("description"), w.text("icon"), w.text("category")))
            assertEquals(d.type, d.scope, (w["scope"] as? JsonPrimitive)?.contentOrNull)
            assertEquals(d.type, d.min, CellSize(min.getValue("w").jsonPrimitive.int, min.getValue("h").jsonPrimitive.int))
            assertEquals(d.type, d.options.map { o -> listOf(o.key, o.label, o.default, o.choices) }, w.getValue("options").jsonArray.map { it.jsonObject }.map { o ->
                listOf(o.text("key"), o.text("label"), o.text("default"), o.getValue("choices").jsonArray.map { it.jsonObject }.map { it.text("value") to it.text("label") })
            })
        }
    }

    @Test fun defaultLayoutAndPageIconsMatch() {
        assertEquals(DefaultLayout, ProtocolJson.decodeFromJsonElement(LayoutDoc.serializer(), contract.getValue("default_layout")))
        val icons = contract.getValue("page_icons").jsonArray.map { it.jsonPrimitive.content }
        icons.forEach { assertEquals(it, pageIcon(it).name) }
        assertEquals("setteki her simge sayfa için seçilebilir", BrandIconData.all.map { it.name }.sorted(), icons.sorted())
    }

    @Test fun unusableLayoutsAreRefused() {
        assertNull(LayoutStore.parse("{ bozuk"))
        assertNull(LayoutStore.parse("""{"pages":[]}"""))
        val p = PageSpec("a", "A", "x", emptyList())
        assertEquals(listOf("a", "b"), LayoutStore.usable(LayoutDoc(pages = listOf(p, p.copy(title = "yinelenen"), p.copy(id = "b"))))!!.pages.map { it.id })
        assertEquals("A", ProtocolJson.decodeFromString(LayoutState.serializer(), """{"layout":{"version":1,"pages":[{"id":"a","title":"A","icon":"x","widgets":[]}]}}""").layout.pages[0].title)
    }

    @Test fun clockHandsPointAtTheTime() {
        assertEquals(Triple(90f, 0f, 0f), clockAngles(java.time.LocalTime.of(15, 0, 0)))
        assertEquals(Triple(345f, 180f, 270f), clockAngles(java.time.LocalTime.of(23, 30, 45)))
    }
}
