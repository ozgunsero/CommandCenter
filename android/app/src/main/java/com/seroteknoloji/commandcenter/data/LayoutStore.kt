package com.seroteknoloji.commandcenter.data

import android.content.Context
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import com.seroteknoloji.commandcenter.protocol.ProtocolJson
import com.seroteknoloji.commandcenter.ui.widgets.DefaultLayout
import com.seroteknoloji.commandcenter.ui.widgets.LayoutDoc
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map

private val Context.layoutStore by preferencesDataStore("layouts")

/** PC'lerde yapılan telefon düzenlerinin son hâli: PC kapalıyken de sayfalar yerinde durur. */
class LayoutStore(private val context: Context) {
    private fun key(pcId: String) = stringPreferencesKey("layout.$pcId")

    /** PC'nin son bildirdiği düzen; hiç bildirmediyse (ya da eski sürümse) hazır düzen. */
    fun layout(pcId: String?): Flow<LayoutDoc> =
        context.layoutStore.data.map { p -> pcId?.let { p[key(it)] } }.distinctUntilChanged().map { it?.let(::parse) ?: DefaultLayout }

    suspend fun save(pcId: String, doc: LayoutDoc) {
        context.layoutStore.edit { it[key(pcId)] = ProtocolJson.encodeToString(LayoutDoc.serializer(), doc) }
    }

    suspend fun forget(pcId: String) { context.layoutStore.edit { it.remove(key(pcId)) } }

    companion object {
        /** Sayfa kimlikleri tek olmalıdır (kaydırma onlarla eşlenir); çizilecek sayfa yoksa null. */
        fun parse(json: String): LayoutDoc? = runCatching { ProtocolJson.decodeFromString(LayoutDoc.serializer(), json) }.getOrNull()?.let(::usable)
        fun usable(doc: LayoutDoc): LayoutDoc? = doc.copy(pages = doc.pages.distinctBy { it.id }).takeIf { it.pages.isNotEmpty() }
    }
}
