package com.seroteknoloji.commandcenter.data

import com.seroteknoloji.commandcenter.net.HttpClients
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.shareIn
import kotlinx.coroutines.runInterruptible
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import okhttp3.Request
import java.io.File
import java.io.IOException
import java.time.LocalDate
import java.time.LocalDateTime
import java.time.ZoneOffset

/** Widget'ın yeri. PC düzenleyicisi "enlem,boylam,ad" olarak yazar (contracts/widgets-v1.json, "place"). */
data class WeatherPlace(val lat: Double, val lon: Double, val name: String) {
    val key get() = "${lat}_$lon"

    companion object {
        fun parse(value: String): WeatherPlace? {
            val p = value.split(',', limit = 3)
            val lat = p.getOrNull(0)?.toDoubleOrNull()?.takeIf { it in -90.0..90.0 } ?: return null
            val lon = p.getOrNull(1)?.toDoubleOrNull()?.takeIf { it in -180.0..180.0 } ?: return null
            return WeatherPlace(lat, lon, p.getOrNull(2)?.trim()?.ifEmpty { null } ?: return null)
        }
    }
}

/** Boş olabilenler yalnızca ayrıntı penceresinde görünür; servis vermezse o bilgi gösterilmez. */
data class WeatherNow(
    val temp: Double, val feels: Double, val humidity: Int, val wind: Double, val code: Int, val day: Boolean,
    val gust: Double? = null, val windDirection: Int? = null, val cloud: Int? = null, val pressure: Double? = null,
    val visibility: Double? = null, val dewPoint: Double? = null, val uv: Double? = null,
)
data class WeatherHour(val time: LocalDateTime, val temp: Double, val code: Int, val day: Boolean, val rain: Int?)
data class WeatherDay(
    val date: LocalDate, val min: Double, val max: Double, val code: Int, val rain: Int?,
    val rainMm: Double? = null, val uv: Double? = null, val sunrise: LocalDateTime? = null, val sunset: LocalDateTime? = null,
)

/** [at]: alındığı an (epoch ms). Saatler ve günler yerin kendi saatiyledir; [offset] onun UTC farkı. */
data class Weather(val now: WeatherNow, val hours: List<WeatherHour>, val days: List<WeatherDay>, val offset: ZoneOffset, val at: Long) {
    fun localTime(epochMs: Long): LocalDateTime = LocalDateTime.ofEpochSecond(epochMs / 1000, 0, offset)

    companion object {
        private val json = Json { ignoreUnknownKeys = true }

        /** Open-Meteo yanıtı. Eksik değerli saat ve günler atlanır. */
        fun parse(text: String, at: Long): Weather {
            val r = json.decodeFromString(Reply.serializer(), text)
            val c = r.current
            return Weather(
                WeatherNow(c.temp, c.feels, c.humidity.toInt(), c.wind, c.code, c.day != 0,
                    c.gust, c.windDirection?.toInt(), c.cloud?.toInt(), c.pressure, c.visibility, c.dewPoint, c.uv),
                r.hourly.time.mapIndexedNotNull { i, t ->
                    WeatherHour(LocalDateTime.parse(t), r.hourly.temp.getOrNull(i) ?: return@mapIndexedNotNull null, r.hourly.code.getOrNull(i) ?: return@mapIndexedNotNull null,
                        r.hourly.day.getOrNull(i) != 0, r.hourly.rain.getOrNull(i)?.toInt())
                },
                r.daily.time.mapIndexedNotNull { i, t ->
                    WeatherDay(LocalDate.parse(t), r.daily.min.getOrNull(i) ?: return@mapIndexedNotNull null, r.daily.max.getOrNull(i) ?: return@mapIndexedNotNull null,
                        r.daily.code.getOrNull(i) ?: return@mapIndexedNotNull null, r.daily.rain.getOrNull(i)?.toInt(),
                        r.daily.rainMm.getOrNull(i), r.daily.uv.getOrNull(i),
                        r.daily.sunrise.getOrNull(i)?.let(LocalDateTime::parse), r.daily.sunset.getOrNull(i)?.let(LocalDateTime::parse))
                },
                ZoneOffset.ofTotalSeconds(r.offset), at)
        }
    }

    @Serializable private data class Reply(@SerialName("utc_offset_seconds") val offset: Int, val current: Current, val hourly: Hourly, val daily: Daily)
    @Serializable private data class Current(
        @SerialName("temperature_2m") val temp: Double, @SerialName("apparent_temperature") val feels: Double, @SerialName("relative_humidity_2m") val humidity: Double,
        @SerialName("wind_speed_10m") val wind: Double, @SerialName("weather_code") val code: Int, @SerialName("is_day") val day: Int,
        @SerialName("wind_gusts_10m") val gust: Double? = null, @SerialName("wind_direction_10m") val windDirection: Double? = null,
        @SerialName("cloud_cover") val cloud: Double? = null, @SerialName("pressure_msl") val pressure: Double? = null,
        val visibility: Double? = null, @SerialName("dew_point_2m") val dewPoint: Double? = null, @SerialName("uv_index") val uv: Double? = null,
    )
    @Serializable private data class Hourly(
        val time: List<String>, @SerialName("temperature_2m") val temp: List<Double?>, @SerialName("weather_code") val code: List<Int?>,
        @SerialName("is_day") val day: List<Int?> = emptyList(), @SerialName("precipitation_probability") val rain: List<Double?> = emptyList(),
    )
    @Serializable private data class Daily(
        val time: List<String>, @SerialName("temperature_2m_min") val min: List<Double?>, @SerialName("temperature_2m_max") val max: List<Double?>,
        @SerialName("weather_code") val code: List<Int?>, @SerialName("precipitation_probability_max") val rain: List<Double?> = emptyList(),
        @SerialName("precipitation_sum") val rainMm: List<Double?> = emptyList(), @SerialName("uv_index_max") val uv: List<Double?> = emptyList(),
        val sunrise: List<String?> = emptyList(), val sunset: List<String?> = emptyList(),
    )
}

/** [failed]: son deneme başarısız oldu; [value] yine de son bilinen havadır. */
data class WeatherState(val value: Weather? = null, val failed: Boolean = false, val loading: Boolean = false)

/**
 * Bir yerin havası (Open-Meteo.com, CC BY 4.0). Yalnızca widget görünürken, en çok [MaxAgeMs]'de bir sorulur; son yanıt
 * önbellekte kalır, uygulama açılınca ve internet yokken o gösterilir. Aynı yeri gösteren widget'lar tek örneği paylaşır.
 */
class WeatherFeed(scope: CoroutineScope, cacheDir: File, private val place: WeatherPlace) {
    private val current = MutableStateFlow(WeatherState())
    private val kick = Channel<Unit>(Channel.CONFLATED)
    private val file = File(cacheDir, "weather/${place.key}.json")
    val state: StateFlow<WeatherState> = current

    /** Toplandığı sürece veriyi taze tutar. */
    val updates: SharedFlow<Unit> = flow<Unit> {
        if (current.value.value == null) read()?.let { current.value = WeatherState(it) }
        while (true) {
            val age = System.currentTimeMillis() - (current.value.value?.at ?: 0)
            if (age !in 0 until MaxAgeMs) load()
            val wait = if (current.value.failed) RetryMs else MaxAgeMs - (System.currentTimeMillis() - (current.value.value?.at ?: 0))
            // Dokunuşla yenileme: az önce alınmışsa sunucuya yeniden sorulmaz.
            if (withTimeoutOrNull(wait.coerceIn(1_000, MaxAgeMs)) { kick.receive() } != null && System.currentTimeMillis() - (current.value.value?.at ?: 0) > RetryMs) load()
        }
    }.shareIn(scope, SharingStarted.WhileSubscribed(3_000))

    fun refresh() { kick.trySend(Unit) }

    private suspend fun load() {
        val last = current.value
        current.value = last.copy(loading = true)
        current.value = try { WeatherState(runInterruptible(Dispatchers.IO) { fetch() }) }
        catch (e: CancellationException) { current.value = last; throw e }
        catch (_: Exception) { last.copy(failed = true) }
    }

    private fun fetch(): Weather {
        val url = "https://api.open-meteo.com/v1/forecast?latitude=${place.lat}&longitude=${place.lon}&timezone=auto&forecast_days=7&forecast_hours=24" +
            "&current=temperature_2m,apparent_temperature,relative_humidity_2m,is_day,weather_code,wind_speed_10m,wind_gusts_10m,wind_direction_10m" +
            ",cloud_cover,pressure_msl,visibility,dew_point_2m,uv_index" +
            "&hourly=temperature_2m,weather_code,is_day,precipitation_probability" +
            "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,precipitation_sum,uv_index_max,sunrise,sunset"
        val text = HttpClients.web.newCall(Request.Builder().url(url).build()).execute().use { r ->
            if (!r.isSuccessful) throw IOException("HTTP ${r.code}")
            r.body.string()
        }
        val at = System.currentTimeMillis()
        return Weather.parse(text, at).also {
            runCatching { file.parentFile?.mkdirs(); file.writeText(text); file.setLastModified(at) }   // yazılamazsa yalnızca önbelleksiz kalır
        }
    }

    private suspend fun read(): Weather? = runInterruptible(Dispatchers.IO) { runCatching { Weather.parse(file.readText(), file.lastModified()) }.getOrNull() }

    private companion object {
        const val MaxAgeMs = 30 * 60_000L
        const val RetryMs = 60_000L
    }
}
