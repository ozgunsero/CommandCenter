package com.seroteknoloji.commandcenter.ui.screens

import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.protocol.PowerAction
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef

/** Güç komutları: widget düzeninden bağımsızdır; kabuktaki sabit Güç düğmesinden açılır. */
data class PowerChoice(val action: String, val label: String, val icon: BrandIconDef, val confirm: String?)

val PowerChoices = listOf(
    PowerChoice("lock", "Kilitle", BrandIconData.lock, null),
    PowerChoice("sleep", "Uyku", BrandIconData.sleep, "PC uyku moduna geçsin mi? Açık işler kaybolmaz ama bağlantı kopar."),
    PowerChoice("restart", "Yeniden başlat", BrandIconData.restart, "PC 10 saniye sonra yeniden başlatılacak. Kaydedilmemiş işler kaybolabilir. PC'de 'shutdown /a' ile iptal edilebilir."),
    PowerChoice("shutdown", "Kapat", BrandIconData.power, "PC 10 saniye sonra kapatılacak. Kaydedilmemiş işler kaybolabilir."),
    PowerChoice("signout", "Oturumu kapat", BrandIconData.signout, "Windows oturumu hemen kapatılacak. Açık uygulamalar kapanır."),
)

suspend fun power(graph: AppGraph, action: String) {
    graph.connections.call<PowerAction, Empty>(Ops.POWER_ACTION, PowerAction(action, confirm = true, delayS = if (action in setOf("restart", "shutdown")) 10 else null))
}
