package com.seroteknoloji.commandcenter.ui.widgets

import kotlinx.serialization.Serializable

/** Izgaradaki yer (hücre): sütun, satır, genişlik, yükseklik. */
@Serializable
data class CellRect(val x: Int, val y: Int, val w: Int, val h: Int) {
    fun overlaps(o: CellRect) = x < o.x + o.w && o.x < x + w && y < o.y + o.h && o.y < y + h
    fun fits(g: PageGrid) = x >= 0 && y >= 0 && w > 0 && h > 0 && x + w <= g.cols && y + h <= g.rows
}

/** Sayfa kaydırılmaz: her yönün ızgarası ekrana sığar. Telefonda bir hücre iki yönde de yaklaşık 50×50 dp'dir. */
enum class PageGrid(val cols: Int, val rows: Int) { Portrait(6, 12), Landscape(12, 6) }

/** Sayfadaki bir widget. Yeri verilmeyen yönde görünmez. Seçenekler metindir; anlamlarını widget'ın tanımı verir. */
@Serializable
data class WidgetSpec(
    val id: String, val type: String,
    val portrait: CellRect? = null, val landscape: CellRect? = null,
    val options: Map<String, String> = emptyMap(),
) {
    fun rect(g: PageGrid) = if (g == PageGrid.Portrait) portrait else landscape
}

@Serializable
data class PageSpec(val id: String, val title: String, val icon: String, val widgets: List<WidgetSpec>)

/** Bir PC'nin telefon düzeni: gezinme çubuğundaki sayfalar ve widget'ları. */
@Serializable
data class LayoutDoc(val version: Int = 1, val pages: List<PageSpec>)

/** PC'nin layout.get yanıtı. */
@Serializable
data class LayoutState(val layout: LayoutDoc)

object LayoutRules {
    /** Bu yönde çizilecekler. Izgaraya sığmayan ya da öncekinin üstüne binen widget atlanır; sayfa hiçbir zaman bozulmaz. */
    fun placed(page: PageSpec, g: PageGrid): List<Pair<WidgetSpec, CellRect>> {
        val out = mutableListOf<Pair<WidgetSpec, CellRect>>()
        page.widgets.forEach { w ->
            val r = w.rect(g) ?: return@forEach
            if (r.fits(g) && out.none { it.first.id == w.id || it.second.overlaps(r) }) out += w to r
        }
        return out
    }

    /** [placed] ve sayfayı kaplayan [keep]: bu yönde yeri olmasa da döndürünce açık kalır (yazılan metin, canlı yayın). */
    fun placedWith(page: PageSpec, g: PageGrid, keep: String?): List<Pair<WidgetSpec, CellRect>> {
        val here = placed(page, g)
        if (keep == null || here.any { it.first.id == keep }) return here
        return here + PageGrid.entries.filter { it != g }.flatMap { placed(page, it) }.filter { it.first.id == keep }.take(1)
    }
}
