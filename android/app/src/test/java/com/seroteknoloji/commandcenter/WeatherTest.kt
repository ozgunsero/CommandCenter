package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.data.Weather
import com.seroteknoloji.commandcenter.data.WeatherPlace
import com.seroteknoloji.commandcenter.ui.widgets.WeatherView
import com.seroteknoloji.commandcenter.ui.widgets.degrees
import com.seroteknoloji.commandcenter.ui.widgets.weatherFace
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.LocalDateTime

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

    @Test fun missingValuesAreSkipped() {
        val w = Weather.parse(text.replaceFirst("\"temperature_2m\":[4.5,", "\"temperature_2m\":[null,"), at)
        assertEquals(23, w.hours.size)
    }

    @Test fun pastHoursAndDaysDisappear() {
        val w = Weather.parse(text, at)
        val fresh = WeatherView("Berlin", w, at)
        assertEquals(24 to 7, fresh.hours.size to fresh.days.size)
        assertNull(fresh.stale)
        assertNotNull(fresh.range)
        val later = WeatherView("Berlin", w, at + 5 * 3_600_000L)      // 01:15, ertesi gün
        assertEquals(19 to 6, later.hours.size to later.days.size)
        assertEquals("Son bilinen: 20:15", later.stale)
        val nextWeek = WeatherView("Berlin", w, at + 8 * 86_400_000L)
        assertTrue(nextWeek.hours.isEmpty() && nextWeek.days.isEmpty() && nextWeek.range == null && nextWeek.spoken("daily").isNotEmpty())
    }

    @Test fun codesHaveIconsAndNames() {
        listOf(0, 1, 2, 3, 45, 48, 51, 53, 55, 56, 57, 61, 63, 65, 66, 67, 71, 73, 75, 77, 80, 81, 82, 85, 86, 95, 96, 99).forEach { assertTrue("$it", weatherFace(it, true).second != "Bilinmiyor") }
        assertEquals("wx-clear" to "wx-clear-night", weatherFace(0, true).first.name to weatherFace(0, false).first.name)
        assertEquals("wx-partly-night", weatherFace(2, false).first.name)
        assertEquals("0°", degrees(-0.3))
    }
}
