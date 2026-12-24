package com.seroteknoloji.commandcenter.ui.widgets

import androidx.compose.material3.SnackbarHostState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.Stable
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.net.ConnState
import com.seroteknoloji.commandcenter.ui.icons.BrandIconDef
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.launch

enum class WidgetCategory(val label: String) {
    Telemetry("Donanım"), Media("Medya ve ses"), Control("Kontrol"), Screen("Ekran"), Share("Pano ve dosya"), Clock("Saat ve hava"), Services("Hizmetler")
}

data class CellSize(val w: Int, val h: Int)

/** Düzenleyicide görünecek ayar. [choices] boşsa serbest metindir (örn. makro kimliği). */
data class WidgetOption(val key: String, val label: String, val default: String, val choices: List<Pair<String, String>> = emptyList())

/**
 * Bir widget türü. Yeni widget eklemek: ilgili *Widgets.kt dosyasına bir tanım eklemek yeterlidir.
 * [min] dokunma hedeflerinin 48 dp kalacağı en küçük boydur; dokunulan widget'ta yükseklik en az 2 satır olmalıdır.
 */
class WidgetDef(
    val type: String,
    val title: String,
    val description: String,
    val icon: BrandIconDef,
    val category: WidgetCategory,
    val min: CellSize,
    /** Bu cihazda açık olması gereken izin (Scopes.*). Kapalıysa içerik yerine nedeni gösterilir. */
    val scope: String? = null,
    /** PC'nin desteklemesi gereken özellik (hello caps). Yoksa "PC'yi güncelleyin" gösterilir. */
    val cap: String? = null,
    /** true ise bağlantı yokken içerik çizilmez. Yazılan metin gibi durum taşıyanlar false verip durumu kendisi anlatır. */
    val needsConnection: Boolean = true,
    val options: List<WidgetOption> = emptyList(),
    val content: @Composable WidgetScope.() -> Unit,
)

/** Widget içeriğinin gördüğü her şey. */
@Stable
class WidgetScope(
    val graph: AppGraph,
    val state: ConnState,
    val snackbar: SnackbarHostState,
    val def: WidgetDef,
    val spec: WidgetSpec,
    /** Widget bütün sayfayı kaplıyor (yazı yazarken ya da ekran önizlemesini büyütürken). */
    val expanded: Boolean,
    val setExpanded: (Boolean) -> Unit,
    private val scope: CoroutineScope,
) {
    val connected: ConnState.Connected? get() = state as? ConnState.Connected

    fun option(key: String): String = spec.options[key] ?: def.options.firstOrNull { it.key == key }?.default.orEmpty()

    fun toast(text: String) { scope.launch { snackbar.showSnackbar(text) } }

    /** PC'ye istek: hata Snackbar'da gösterilir, başarıda isteğe bağlı ileti. */
    fun act(success: String? = null, block: suspend () -> Unit) = scope.launch {
        runCatching { block() }
            .onSuccess { success?.let { snackbar.showSnackbar(it) } }
            .onFailure { if (it is kotlinx.coroutines.CancellationException) throw it; snackbar.showSnackbar(it.message ?: "İşlem başarısız") }
    }
}

object WidgetCatalog {
    val all: List<WidgetDef> by lazy { TelemetryWidgets + ProcessWidgets + ClockWidgets + WeatherWidgets + MediaWidgets + ControlWidgets + PointerWidgets + ScreenWidgets + ShareWidgets + ServiceWidgets + ZeloraWidgets }
    private val byType by lazy { all.associateBy { it.type } }
    fun find(type: String): WidgetDef? = byType[type]
}
