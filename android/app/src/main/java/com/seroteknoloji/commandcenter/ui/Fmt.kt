package com.seroteknoloji.commandcenter.ui

import java.util.Locale
import kotlin.math.roundToInt

/** Türkçe sayı/birim biçimleri. */
object Fmt {
    private val tr = Locale.forLanguageTag("tr-TR")
    fun pct(v: Double?) = v?.let { "${it.roundToInt()}" } ?: "—"
    fun temp(v: Double?) = v?.let { "${it.roundToInt()} °C" } ?: "—"
    fun mb(v: Double?) = when { v == null -> "—"; v >= 1024 -> String.format(tr, "%.1f GB", v / 1024); else -> "${v.roundToInt()} MB" }
    fun rate(bps: Double?): Pair<String, String> {
        if (bps == null) return "—" to ""
        val bits = bps * 8
        return when {
            bits >= 1e9 -> String.format(tr, "%.1f", bits / 1e9) to "Gb/s"
            bits >= 1e6 -> String.format(tr, "%.1f", bits / 1e6) to "Mb/s"
            else -> "${(bits / 1e3).roundToInt()}" to "kb/s"
        }
    }
    fun bytes(b: Long) = when {
        b >= 1L shl 30 -> String.format(tr, "%.1f GB", b / (1L shl 30).toDouble())
        b >= 1L shl 20 -> String.format(tr, "%.1f MB", b / (1L shl 20).toDouble())
        else -> "${(b / 1024.0).roundToInt()} KB"
    }
    fun code(c: String) = if (c.length == 6) "${c.take(3)} ${c.drop(3)}" else c
    fun transport(t: String?) = when (t) { "usb" -> "USB"; "lan" -> "Wi-Fi"; "vpn" -> "VPN"; else -> "—" }

    fun metricName(m: String) = when (m) {
        "cpu.temp" -> "CPU sıcaklığı"; "cpu.load" -> "CPU yükü"; "gpu.temp" -> "GPU sıcaklığı"; "gpu.load" -> "GPU yükü"
        "gpu.vram_used_pct" -> "VRAM"; "ram.used_pct" -> "RAM"; "disk.temp" -> "Disk sıcaklığı"
        "cpu.clock_mhz" -> "CPU hızı"; "cpu.power_w" -> "CPU gücü"; "gpu.power_w" -> "GPU gücü"; "gpu.fan_pct" -> "GPU fanı"
        "disk.used_pct" -> "Disk doluluğu"; "disk.read_bps" -> "Disk okuma"; "disk.write_bps" -> "Disk yazma"; "net.rx_bps" -> "İndirme"; "net.tx_bps" -> "Yükleme"
        else -> m
    }
    fun metric(m: String, v: Double) = when {
        m.endsWith(".temp") -> temp(v)
        m.endsWith("_pct") || m.endsWith(".load") -> "%${v.roundToInt()}"
        else -> String.format(tr, "%.1f", v)
    }
    /** Büyük rakamla gösterilecek değer ve birimi. */
    fun metricParts(m: String, v: Double): Pair<String, String> = when {
        m.endsWith(".temp") -> "${v.roundToInt()}" to "°C"
        m.endsWith("_pct") || m.endsWith(".load") -> "${v.roundToInt()}" to "%"
        m.endsWith("_mhz") -> String.format(tr, "%.2f", v / 1000) to "GHz"
        m.endsWith("_w") -> "${v.roundToInt()}" to "W"
        m.startsWith("net.") -> rate(v)
        m.endsWith("_bps") -> if (v >= 1e6) String.format(tr, "%.1f", v / 1e6) to "MB/sn" else "${(v / 1e3).roundToInt()}" to "KB/sn"
        else -> String.format(tr, "%.1f", v) to ""
    }
    fun ago(ms: Long?): String {
        if (ms == null) return "hiç"
        val d = (System.currentTimeMillis() - ms) / 1000
        return when { d < 60 -> "az önce"; d < 3600 -> "${d / 60} dk önce"; d < 86400 -> "${d / 3600} sa önce"; else -> "${d / 86400} gün önce" }
    }
    fun scope(s: String) = when (s) {
        "telemetry.read" -> "Telemetri"; "apps.launch" -> "Uygulamalar"; "macros.run" -> "Makrolar"; "media.control" -> "Medya ve ses"
        "power.control" -> "Güç"; "files.write" -> "Dosya gönderme"; "clipboard.rw" -> "Pano"; "screen.view" -> "Ekran"; "config.alerts" -> "Eşik ayarları"; "pc.unlock" -> "Kilit açma"; "input.control" -> "Touchpad (fareyi yönetme)"
        "pc.manage" -> "İşlem sonlandırma ve Bluetooth"; "discord.use" -> "Discord (ses, bildirim ve iletiler)"
        "zelora.control" -> "Zelora Tune (oyun ve çalışma modu)"
        else -> s
    }
}
