package com.seroteknoloji.commandcenter.ui.widgets

import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef

/** Sayfa ikonları: düzen dosyası ikonu adıyla taşır; tanınmayan ad genel ikona düşer. */
private val PageIcons: Map<String, BrandIconDef> = listOf(
    BrandIconData.dashboard, BrandIconData.apps, BrandIconData.monitor, BrandIconData.window, BrandIconData.transfer, BrandIconData.media,
    BrandIconData.macro, BrandIconData.activity, BrandIconData.keyboard, BrandIconData.clipboard, BrandIconData.photo, BrandIconData.globe,
).associateBy { it.name }

fun pageIcon(name: String): BrandIconDef = PageIcons[name] ?: BrandIconData.dashboard

private fun w(
    id: String, type: String, portrait: CellRect?, landscape: CellRect?, vararg options: Pair<String, String>,
) = WidgetSpec(id, type, portrait, landscape, options.toMap())

/** PC'de düzen yapılmamışsa kullanılan hazır düzen. Dikey 6×12, yatay 12×6 hücre. */
val DefaultLayout = LayoutDoc(pages = listOf(
    PageSpec("panel", "Panel", "dashboard", listOf(
        w("cpu", "gauge", CellRect(0, 0, 3, 3), CellRect(0, 0, 3, 4), "source" to "cpu"),
        w("gpu", "gauge", CellRect(3, 0, 3, 3), CellRect(3, 0, 3, 4), "source" to "gpu"),
        w("ram", "gauge", CellRect(0, 3, 3, 3), CellRect(6, 0, 3, 4), "source" to "ram"),
        w("disk", "gauge", CellRect(3, 3, 3, 3), CellRect(9, 0, 3, 4), "source" to "disk"),
        w("net", "network", CellRect(0, 6, 6, 2), CellRect(0, 4, 6, 2)),
        w("alerts", "alerts", CellRect(0, 8, 6, 2), CellRect(6, 4, 6, 2)),
        w("system", "system", CellRect(0, 10, 6, 2), null),
    )),
    PageSpec("kontrol", "Kontrol", "apps", listOf(
        w("macros", "macros", CellRect(0, 0, 6, 3), CellRect(5, 0, 7, 2)),
        w("apps", "apps", CellRect(0, 3, 6, 4), CellRect(5, 2, 7, 4)),
        w("media", "media", CellRect(0, 7, 6, 5), CellRect(0, 0, 5, 6)),
    )),
    PageSpec("ekran", "Ekran", "monitor", listOf(
        w("screen", "screen", CellRect(0, 0, 6, 7), CellRect(0, 0, 8, 6)),
        w("windows", "windows", CellRect(0, 7, 6, 5), CellRect(8, 0, 4, 6)),
    )),
    PageSpec("gonder", "Gönder", "transfer", listOf(
        w("text", "text", CellRect(0, 0, 6, 4), CellRect(0, 0, 6, 4)),
        w("clipboard", "clipboard", CellRect(0, 4, 6, 3), CellRect(0, 4, 6, 2)),
        w("files", "files", CellRect(0, 7, 6, 2), CellRect(6, 0, 6, 2)),
        w("queue", "queue", CellRect(0, 9, 6, 3), CellRect(6, 2, 6, 4)),
    )),
))
