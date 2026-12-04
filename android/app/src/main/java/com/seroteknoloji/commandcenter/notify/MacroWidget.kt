package com.seroteknoloji.commandcenter.notify

import android.app.Activity
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.Context
import android.content.Intent
import android.os.Bundle
import android.widget.RemoteViews
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedCard
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.toArgb
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.R
import com.seroteknoloji.commandcenter.net.call
import com.seroteknoloji.commandcenter.protocol.Empty
import com.seroteknoloji.commandcenter.protocol.MacroInfo
import com.seroteknoloji.commandcenter.protocol.MacroRunStarted
import com.seroteknoloji.commandcenter.protocol.MacrosList
import com.seroteknoloji.commandcenter.protocol.MacrosRun
import com.seroteknoloji.commandcenter.protocol.Ops
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.theme.CommandCenterTheme
import com.seroteknoloji.commandcenter.ui.theme.LocalDark
import com.seroteknoloji.commandcenter.ui.theme.MacroColors
import kotlinx.coroutines.launch

/** Widget başına seçilen makro (widget kimliği → makro kimliği, adı, rengi). */
internal object MacroWidgetStore {
    private fun prefs(c: Context) = c.getSharedPreferences("widget_macros", Context.MODE_PRIVATE)
    data class Entry(val macroId: String, val name: String, val colorRole: String)

    fun get(c: Context, widgetId: Int): Entry? {
        val p = prefs(c)
        val id = p.getString("$widgetId.id", null) ?: return null
        return Entry(id, p.getString("$widgetId.name", null) ?: "Makro", p.getString("$widgetId.role", null) ?: "neutral")
    }

    fun put(c: Context, widgetId: Int, m: MacroInfo) = prefs(c).edit()
        .putString("$widgetId.id", m.macroId).putString("$widgetId.name", m.name).putString("$widgetId.role", m.colorRole).apply()

    fun remove(c: Context, widgetId: Int) = prefs(c).edit()
        .remove("$widgetId.id").remove("$widgetId.name").remove("$widgetId.role").apply()
}

/** Ana ekran widget'ı: seçilen makroyu uygulamayı açmadan çalıştırır. Makro, widget eklenirken seçilir. */
class MacroWidget : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        ids.forEach { render(context, manager, it) }
    }

    override fun onDeleted(context: Context, ids: IntArray) = ids.forEach { MacroWidgetStore.remove(context, it) }

    override fun onReceive(context: Context, intent: Intent) {
        if (intent.action != ACTION_RUN) return super.onReceive(context, intent)
        val widgetId = intent.getIntExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, AppWidgetManager.INVALID_APPWIDGET_ID)
        val app = context.applicationContext
        val entry = MacroWidgetStore.get(app, widgetId) ?: return
        val pending = goAsync()
        widgetScope.launch {
            try {
                val err = runFromWidget(AppGraph.get(app)) {
                    connections.call<MacrosRun, MacroRunStarted>(Ops.MACROS_RUN, MacrosRun(entry.macroId))
                }
                Toast.makeText(app, err ?: "\"${entry.name}\" çalıştırılıyor", Toast.LENGTH_SHORT).show()
            } finally { pending.finish() }
        }
    }

    companion object {
        private const val ACTION_RUN = "com.seroteknoloji.commandcenter.WIDGET_MACRO_RUN"

        fun render(context: Context, manager: AppWidgetManager, widgetId: Int) {
            val e = MacroWidgetStore.get(context, widgetId)
            val dark = (context.resources.configuration.uiMode and android.content.res.Configuration.UI_MODE_NIGHT_MASK) ==
                android.content.res.Configuration.UI_MODE_NIGHT_YES
            val tone = e?.let { MacroColors.of(it.colorRole, dark) }
            val v = RemoteViews(context.packageName, R.layout.widget_macro).apply {
                setTextViewText(R.id.w_macro_name, e?.name ?: "Makro seçin")
                setContentDescription(android.R.id.background, e?.let { "Makro ${it.name}. Çalıştır" } ?: "Makro seçin")
                if (tone != null) {
                    setImageViewResource(R.id.w_macro_icon, R.drawable.ic_w_macro_mono)
                    setInt(R.id.w_macro_icon, "setColorFilter", tone.toArgb())
                } else setImageViewResource(R.id.w_macro_icon, R.drawable.ic_w_macro)
                val click = if (e != null) android.app.PendingIntent.getBroadcast(context, widgetId,
                    Intent(context, MacroWidget::class.java).setAction(ACTION_RUN).putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, widgetId),
                    android.app.PendingIntent.FLAG_IMMUTABLE or android.app.PendingIntent.FLAG_UPDATE_CURRENT)
                else android.app.PendingIntent.getActivity(context, widgetId,
                    Intent(context, MacroWidgetConfigActivity::class.java).putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, widgetId),
                    android.app.PendingIntent.FLAG_IMMUTABLE or android.app.PendingIntent.FLAG_UPDATE_CURRENT)
                setOnClickPendingIntent(android.R.id.background, click)
            }
            manager.updateAppWidget(widgetId, v)
        }
    }
}

/** Widget eklenirken (ya da uzun basıp yeniden yapılandırırken) PC'deki makrolardan birini seçtirir. */
class MacroWidgetConfigActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val widgetId = intent?.getIntExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, AppWidgetManager.INVALID_APPWIDGET_ID)
            ?: AppWidgetManager.INVALID_APPWIDGET_ID
        // Seçim yapılmadan çıkılırsa launcher widget'ı eklemez.
        setResult(Activity.RESULT_CANCELED, Intent().putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, widgetId))
        if (widgetId == AppWidgetManager.INVALID_APPWIDGET_ID) { finish(); return }
        enableEdgeToEdge()
        val graph = AppGraph.get(this)
        setContent {
            val theme by graph.settings.theme.collectAsState(initial = "system")
            val palette by graph.settings.palette.collectAsState(initial = "brand")
            // Durum çubuğu simgeleri uygulamanın gündüz/gece seçimine uysun.
            val dark = when (theme) { "light" -> false; "dark" -> true; else -> androidx.compose.foundation.isSystemInDarkTheme() }
            LaunchedEffect(dark) {
                val t = android.graphics.Color.TRANSPARENT
                val style = if (dark) androidx.activity.SystemBarStyle.dark(t) else androidx.activity.SystemBarStyle.light(t, t)
                enableEdgeToEdge(statusBarStyle = style, navigationBarStyle = style)
            }
            CommandCenterTheme(theme, palette) {
                MacroPicker(graph, onPick = { m ->
                    MacroWidgetStore.put(this, widgetId, m)
                    MacroWidget.render(this, AppWidgetManager.getInstance(this), widgetId)
                    setResult(Activity.RESULT_OK, Intent().putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, widgetId))
                    finish()
                }, onCancel = { finish() })
            }
        }
    }
}

@Composable
private fun MacroPicker(graph: AppGraph, onPick: (MacroInfo) -> Unit, onCancel: () -> Unit) {
    var macros by remember { mutableStateOf<List<MacroInfo>?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    var attempt by remember { mutableIntStateOf(0) }
    LaunchedEffect(attempt) {
        macros = null; error = null
        val err = runFromWidget(graph) { macros = connections.call<Empty, MacrosList>(Ops.MACROS_LIST, Empty).macros }
        if (err != null) error = err
    }
    val cs = MaterialTheme.colorScheme
    Surface(Modifier.fillMaxSize(), color = cs.background) {
        Column(Modifier.safeDrawingPadding().padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text("Widget için makro seçin", style = MaterialTheme.typography.titleLarge)
            Text("Widget'a dokununca bu makro PC'de çalışır. Sonradan değiştirmek için widget'a uzun basın.",
                style = MaterialTheme.typography.bodyMedium, color = cs.onSurfaceVariant)
            val list = macros
            when {
                error != null -> {
                    Text(error!!, style = MaterialTheme.typography.bodyMedium, color = cs.error)
                    FilledTonalButton(onClick = { attempt++ }, modifier = Modifier.heightIn(min = 48.dp)) { Text("Tekrar dene") }
                }
                list == null -> Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    CircularProgressIndicator(Modifier.size(24.dp), strokeWidth = 2.dp)
                    Text("PC'ye bağlanılıyor…", color = cs.onSurfaceVariant)
                }
                list.isEmpty() -> Text("PC'de makro tanımlanmamış. PC'de Uygulamalar ve makrolar → Yeni makro.",
                    color = cs.onSurfaceVariant)
                else -> LazyColumn(Modifier.weight(1f, fill = false), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    items(list, key = { it.macroId }) { m -> MacroRow(m) { onPick(m) } }
                }
            }
            TextButton(onClick = onCancel, modifier = Modifier.heightIn(min = 48.dp)) { Text("Vazgeç") }
        }
    }
}

@Composable
private fun MacroRow(m: MacroInfo, onClick: () -> Unit) {
    val cs = MaterialTheme.colorScheme
    val tone = MacroColors.of(m.colorRole, LocalDark.current)
    OutlinedCard(onClick = onClick, modifier = Modifier.fillMaxWidth().heightIn(min = 56.dp), shape = RoundedCornerShape(12.dp)) {
        Row(Modifier.padding(horizontal = 16.dp, vertical = 12.dp), verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Box(Modifier.size(12.dp).padding(0.dp)) {
                Surface(Modifier.fillMaxSize(), shape = CircleShape, color = tone ?: cs.outlineVariant) {}
            }
            BrandIcon(BrandIconData.macro, size = 22.dp)
            Column(Modifier.weight(1f)) {
                Text(m.name, style = MaterialTheme.typography.bodyLarge)
                Text("${m.stepCount} adım" + if (m.hasCommandSteps) " · komut içerir" else "",
                    style = MaterialTheme.typography.bodySmall, color = cs.onSurfaceVariant)
            }
        }
    }
}
