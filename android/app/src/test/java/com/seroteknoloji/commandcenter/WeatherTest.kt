package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.data.Weather
import com.seroteknoloji.commandcenter.data.WeatherPlace
import com.seroteknoloji.commandcenter.ui.widgets.WeatherView
import com.seroteknoloji.commandcenter.ui.widgets.degrees
import com.seroteknoloji.commandcenter.ui.widgets.rainText
import com.seroteknoloji.commandcenter.ui.widgets.uvLevel
import com.seroteknoloji.commandcenter.ui.widgets.visibilityText
import com.seroteknoloji.commandcenter.ui.widgets.weatherFace
import com.seroteknoloji.commandcenter.ui.widgets.windFrom
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.LocalDateTime
import java.time.ZoneOffset

class WeatherTest {
    /** Open-Meteo'nun gerçek bir yanıtı (Berlin, 23 Aralık 2026 20:15). */
    private val text = javaClass.getResource("/open-meteo.json")!!.readText()
    private val at = 1_798_053_300_000L     // 2026-12-23T19:15Z

    @Test fun placeIsReadFromTheOption() {
        assertEquals(WeatherPlace(39.92, 32.85, "Ankara"), WeatherPlace.parse("39.92,32.85,Ankara"))
        assertEquals("Washington, D.C.", WeatherPlace.parse("38.9,-77.04,Washington, D.C.")!!.name)
        listOf("", "Ankara", "39.92,32.85", "39.92,32.85, ", "91,0,X", "a,b,c").forEach { assertNull(it, WeatherPlace.parse(it)) }
    }

    @Test fun replyIsRead() {
        val w = Weather.parse(text, at)
        assertEquals(listOf(4.5, 1.6, 9.5), listOf(w.now.temp, w.now.feels, w.now.wind))
        assertEquals(listOf(92, 61, false), listOf(w.now.humidity, w.now.code, w.now.day))
        assertEquals(24 to 7, w.hours.size to w.days.size)
        assertEquals(LocalDateTime.of(2026, 12, 23, 20, 15), w.localTime(at))
    }

    @Test fun detailsAreRead() {
        val w = Weather.parse(javaClass.getResource("/open-meteo-full.json")!!.readText(), at)
        val n = w.now
        assertEquals(listOf(23.4, 1016.6, 11620.0, 3.2, 0.0), listOf(n.gust, n.pressure, n.visibility, n.dewPoint, n.uv))
        assertEquals(207 to 100, n.windDirection to n.cloud)
        val d = w.days[0]
        assertEquals(1.2 to 0.8, d.rainMm to d.uv)
        assertEquals(LocalDateTime.of(2026, 12, 23, 8, 15) to LocalDateTime.of(2026, 12, 23, 15, 55), d.sunrise to d.sunset)
        // 1.5.2'nin önbelleğinde ayrıntılar yoktur; yine de okunur.
        val old = Weather.parse(text, at)
        assertNull(old.now.gust); assertNull(old.now.uv); assertNull(old.days[0].sunrise)
    }

    @Test fun detailsAreWritten() {
        assertEquals(listOf("Kuzey", "Kuzey", "Doğu", "Güneybatı", "Kuzey"), listOf(0, 350, 90, 207, 360).map(::windFrom))
        assertEquals(listOf("450 m", "3,4 km", "12 km"), listOf(450.0, 3_400.0, 11_620.0).map { visibilityText(it).first })
        assertEquals(listOf("Düşük", "Orta", "Yüksek", "Çok yüksek", "Aşırı"), listOf(0.0, 3.0, 6.6, 8.0, 11.2).map(::uvLevel))
        assertEquals(listOf("0 mm", "1,2 mm"), listOf(0.0, 1.2).map(::rainText))
    }

    @Test fun missingValuesAreSkipped() {
        val w = Weather.parse(text.replaceFirst("\"temperature_2m\":[4.5,", "\"temperature_2m\":[null,"), at)
        assertEquals(23, w.hours.size)
    }

    @Test fun pastHoursAndDaysDisappear() {
        val w = Weather.parse(text, at)
        val fresh = WeatherView("Berlin", w, at, ZoneOffset.UTC)
        assertEquals(24 to 7, fresh.hours.size to fresh.days.size)
        assertNull(fresh.stale)
        assertNotNull(fresh.range)
        assertEquals(w.now.temp to w.now.code, fresh.hours[0].temp to fresh.hours[0].code)
        assertEquals("20:15", fresh.localTime)
        assertNull(WeatherView("Berlin", w, at, ZoneOffset.ofHours(1)).localTime)
        val later = WeatherView("Berlin", w, at + 5 * 3_600_000L, ZoneOffset.UTC)      // 01:15, ertesi gün
        assertEquals(19 to 6, later.hours.size to later.days.size)
        assertEquals("Son bilinen: 19:15", later.stale)      // telefonun saati; Berlin değil
        val nextWeek = WeatherView("Berlin", w, at + 8 * 86_400_000L, ZoneOffset.UTC)
        assertTrue(nextWeek.hours.isEmpty() && nextWeek.days.isEmpty() && nextWeek.range == null && nextWeek.spoken("daily").isNotEmpty())
    }

    @Test fun codesHaveIconsAndNames() {
        listOf(0, 1, 2, 3, 45, 48, 51, 53, 55, 56, 57, 61, 63, 65, 66, 67, 71, 73, 75, 77, 80, 81, 82, 85, 86, 95, 96, 99).forEach { assertTrue("$it", weatherFace(it, true).second != "Bilinmiyor") }
        assertEquals("wx-clear" to "wx-clear-night", weatherFace(0, true).first.name to weatherFace(0, false).first.name)
        assertEquals("wx-partly-night", weatherFace(2, false).first.name)
        assertEquals("0°", degrees(-0.3))
    }
}
