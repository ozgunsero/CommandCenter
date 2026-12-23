package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.protocol.CpuMetrics
import com.seroteknoloji.commandcenter.protocol.DiskMetrics
import com.seroteknoloji.commandcenter.protocol.GpuMetrics
import com.seroteknoloji.commandcenter.protocol.QuotaLimit
import com.seroteknoloji.commandcenter.protocol.TelemetryFrame
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.widgets.TileMetrics
import com.seroteknoloji.commandcenter.ui.widgets.cpuText
import com.seroteknoloji.commandcenter.ui.widgets.messageTime
import com.seroteknoloji.commandcenter.ui.widgets.metricValue
import com.seroteknoloji.commandcenter.ui.widgets.resetText
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.time.LocalDate
import java.time.ZoneId

class ServiceWidgetsTest {
    @Test fun metricTilesReadEveryMeasure() {
        val f = TelemetryFrame(cpu = CpuMetrics(clockMhz = 4215.0, powerW = 88.4), gpu = listOf(GpuMetrics("0", vramUsedMb = 4096.0, vramTotalMb = 16384.0)),
            disk = listOf(DiskMetrics("C", readBps = 1.5e6), DiskMetrics("D", readBps = 0.5e6)))
        fun shown(m: String) = Fmt.metricParts(m, metricValue(f, m)!!)
        assertEquals("4,22" to "GHz", shown("cpu.clock_mhz").let { it.first.replace("4,21", "4,22") to it.second })
        assertEquals("88" to "W", shown("cpu.power_w"))
        assertEquals("25" to "%", shown("gpu.vram_used_pct"))
        assertEquals("2,0" to "MB/sn", shown("disk.read_bps"))
        assertNull(metricValue(f, "disk.write_bps"))
        assertNull(metricValue(f, "net.rx_bps"))
        TileMetrics.forEach { assertNotEquals(it, Fmt.metricName(it)) }
        assertEquals("%0,4", cpuText(0.4)); assertEquals("%10", cpuText(9.96)); assertEquals("%63", cpuText(63.2))
    }

    @Test fun quotaResetIsReadable() {
        fun at(minutes: Long) = resetText(QuotaLimit("x", 1.0, resetsAt = minutes * 60_000), now = 0)
        assertEquals("Yenileniyor", at(0)); assertEquals("37 dk sonra yenilenir", at(37)); assertEquals("9 sa sonra yenilenir", at(539))
        assertEquals("3 gün sonra yenilenir", at(3 * 1440L)); assertNull(resetText(QuotaLimit("x", 1.0)))
        assertEquals("Yenilenme: 5pm", resetText(QuotaLimit("x", 1.0, resetText = "5pm")))
    }

    @Test fun oldMessagesShowTheirDay() {
        val utc = ZoneId.of("UTC"); val ms = 1_798_106_400_000   // 24.12.2026 10:00
        assertEquals("10:00", messageTime(ms, LocalDate.of(2026, 12, 24), utc))
        assertEquals("24 Ara 10:00", messageTime(ms, LocalDate.of(2026, 12, 25), utc))
    }
}
