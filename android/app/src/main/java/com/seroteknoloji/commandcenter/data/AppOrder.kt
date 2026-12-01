package com.seroteknoloji.commandcenter.data

import android.content.Context
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.map

private val Context.orderStore by preferencesDataStore("app_order")

/**
 * Kontrol sekmesindeki uygulama sırası: her telefonda, her PC için ayrı saklanır.
 * Yalnızca uygulama kimlikleri tutulur; PC'de yeni eklenen uygulamalar listenin sonuna düşer.
 */
class AppOrderStore(private val context: Context) {
    private fun key(pcId: String) = stringPreferencesKey("order.$pcId")

    fun order(pcId: String): Flow<List<String>> =
        context.orderStore.data.map { p -> p[key(pcId)]?.split('\n')?.filter { it.isNotBlank() } ?: emptyList() }

    suspend fun save(pcId: String, ids: List<String>) {
        context.orderStore.edit { it[key(pcId)] = ids.joinToString("\n") }
    }

    suspend fun reset(pcId: String) {
        context.orderStore.edit { it.remove(key(pcId)) }
    }

    companion object {
        /** Kayıtlı sıradakiler önce (o sırayla), kalanlar PC'nin verdiği sırayla sonda. */
        fun <T> apply(items: List<T>, saved: List<String>, id: (T) -> String): List<T> {
            if (saved.isEmpty()) return items
            val rank = saved.withIndex().associate { it.value to it.index }
            val (known, rest) = items.partition { id(it) in rank }
            return known.sortedBy { rank[id(it)] } + rest
        }

        fun <T> move(list: List<T>, from: Int, to: Int): List<T> {
            if (from == to || from !in list.indices || to !in list.indices) return list
            return list.toMutableList().apply { add(to, removeAt(from)) }
        }
    }
}
