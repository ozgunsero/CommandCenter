package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.protocol.AlertRaised
import com.seroteknoloji.commandcenter.protocol.AlertRule
import com.seroteknoloji.commandcenter.protocol.CpuMetrics
import com.seroteknoloji.commandcenter.protocol.DiskMetrics
import com.seroteknoloji.commandcenter.protocol.RamMetrics
import com.seroteknoloji.commandcenter.protocol.TelemetryFrame
import com.seroteknoloji.commandcenter.ui.widgets.byImportance
import com.seroteknoloji.commandcenter.ui.widgets.gaugeFor
import com.seroteknoloji.commandcenter.ui.widgets.metricValue
import com.seroteknoloji.commandcenter.ui.widgets.modelName
import com.seroteknoloji.commandcenter.ui.widgets.thresholdFor
import com.seroteknoloji.commandcenter.ui.widgets.uptimeText
import com.seroteknoloji.commandcenter.ui.widgets.windowsVersion
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class TelemetryWidgetsTest {
    private val frame = TelemetryFrame(
        cpu = CpuMetrics(load = 42.4, temp = 71.6, clockMhz = 4200.0),
        ram = RamMetrics(usedMb = 8192.0, totalMb = 32768.0),
        disk = listOf(DiskMetrics("C:", usedPct = 63.0, temp = null)),
    )
    private fun rule(metric: String, value: Double, op: String = ">", enabled: Boolean = true) = AlertRule("$metric$value$op", metric, op, value, enabled = enabled)

    @Test fun thresholdIsLowestEnabledUpperRule() {
        val rules = listOf(rule("cpu.temp", 90.0), rule("cpu.temp", 85.0, ">="), rule("cpu.temp", 60.0, enabled = false), rule("cpu.temp", 10.0, "<"), rule("cpu.load", 50.0))
        assertEquals(85.0, thresholdFor(rules, "cpu.temp"))
        assertEquals(70.0, thresholdFor(listOf(rule("disk[C:].temp", 70.0), rule("disk[C:].used_pct", 20.0)), "disk.temp"))
        assertNull(thresholdFor(rules, "gpu.temp"))
    }

    @Test fun gaugeShowsLoadOrTemperature() {
        val load = gaugeFor(frame, emptyList(), emptySet(), "cpu", temp = false)!!
        assertEquals(listOf("42", "%", "72 °C · 4,20 GHz", "Normal"), listOf(load.valueText, load.unit, load.secondary, load.status))
        val temp = gaugeFor(frame, listOf(rule("cpu.temp", 85.0)), emptySet(), "cpu", temp = true)!!
        assertEquals("CPU sıcaklığı 72 derece, sınır 85 derece, Normal. Yük %42 · 4,20 GHz", temp.a11y)
        assertEquals("%", gaugeFor(frame, emptyList(), emptySet(), "ram", temp = true)!!.unit)   // RAM'in sıcaklığı yok
        assertNull(gaugeFor(frame, emptyList(), emptySet(), "gpu", temp = false))
    }

    @Test fun gaugeStatus() {
        assertEquals("warn", gaugeFor(frame, listOf(rule("cpu.load", 42.0)), emptySet(), "cpu", false)!!.role)
        assertEquals("warn", gaugeFor(frame, emptyList(), setOf("cpu.load"), "cpu", false)!!.role)   // PC uyardıysa değer inse de
        val unread = gaugeFor(frame, listOf(rule("disk.temp", 60.0)), emptySet(), "disk", true)!!
        assertEquals(listOf("—", "Veri yok", "neutral"), listOf(unread.valueText, unread.status, unread.role))
    }

    @Test fun metricPaths() {
        assertEquals(25.0, metricValue(frame, "ram.used_pct"))
        assertEquals(63.0, metricValue(frame, "disk.used_pct"))
        assertNull(metricValue(frame, "gpu.load"))
        assertNull(metricValue(frame, "future.metric"))
    }

    @Test fun criticalThenNewestFirst() {
        fun a(id: String, severity: String, since: Long) = AlertRaised(id, "cpu.temp", 90.0, 85.0, severity, since)
        assertEquals(listOf("c2", "c1", "w2", "w1"), byImportance(listOf(a("w1", "warn", 1), a("c1", "critical", 2), a("w2", "warn", 9), a("c2", "critical", 3))).map { it.ruleId })
    }

    @Test fun systemTexts() {
        assertEquals("Windows 11" to "26300", windowsVersion("Microsoft Windows NT 10.0.26300.0"))
        assertEquals("Windows 10" to "19045", windowsVersion("Microsoft Windows NT 10.0.19045.0"))
        assertEquals("Linux" to null, windowsVersion("Linux"))
        assertEquals("AMD Ryzen 7 7800X3D", modelName("AMD Ryzen 7 7800X3D 8-Core Processor"))
        assertEquals("Intel Core i7-12700K", modelName("12th Gen Intel(R) Core(TM) i7-12700K CPU @ 3.60GHz"))
        assertEquals("RTX 4070 SUPER", modelName("NVIDIA GeForce RTX 4070 SUPER"))
        assertEquals("CPU", modelName("CPU"))
        assertEquals(listOf("59 dk", "1 sa", "47 sa", "2 gün"), listOf(3599L, 3600L, 47 * 3600L, 48 * 3600L).map(::uptimeText))
    }
}
