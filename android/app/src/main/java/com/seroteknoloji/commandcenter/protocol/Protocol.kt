package com.seroteknoloji.commandcenter.protocol

import kotlinx.serialization.ExperimentalSerializationApi
import kotlinx.serialization.KSerializer
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNamingStrategy
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.decodeFromJsonElement
import kotlinx.serialization.json.encodeToJsonElement

/** Protokol v1 — docs/faz1/04-protokol.md ve contracts/protocol-v1.schema.json ile birebir. */
object ProtocolInfo {
    const val VERSION = 1
    const val DEFAULT_PORT = 47820
    const val SERVICE_TYPE = "_ccbridge._tcp."
    const val PAIR_LABEL = "ccbridge-pair-v1"
    const val AUTH_LABEL = "ccbridge-auth-v1"
}

@OptIn(ExperimentalSerializationApi::class)
val ProtocolJson = Json {
    namingStrategy = JsonNamingStrategy.SnakeCase
    ignoreUnknownKeys = true      // aynı sürümde alan ekleme serbest
    explicitNulls = false
    encodeDefaults = true
}

@Serializable
data class Envelope(
    val t: String,
    val id: Long? = null,
    val op: String,
    val ts: Long? = null,
    val d: JsonElement? = null,
) {
    inline fun <reified T> body(): T = ProtocolJson.decodeFromJsonElement(d ?: JsonObject(emptyMap()))
    fun <T> body(serializer: KSerializer<T>): T = ProtocolJson.decodeFromJsonElement(serializer, d ?: JsonObject(emptyMap()))

    companion object {
        const val REQ = "req"; const val RES = "res"; const val EVT = "evt"; const val ERR = "err"

        inline fun <reified T> req(id: Long, op: String, body: T) =
            Envelope(REQ, id, op, System.currentTimeMillis(), ProtocolJson.encodeToJsonElement(body))

        fun parse(text: String): Envelope = ProtocolJson.decodeFromString(serializer(), text)
    }

    fun toJson(): String = ProtocolJson.encodeToString(serializer(), this)
}

object Ops {
    const val HELLO = "hello"
    const val PAIR_REQUEST = "pair.request"
    const val PAIR_PENDING = "pair.pending"
    const val AUTH_RESPONSE = "auth.response"
    const val AUTH_REFRESH = "auth.refresh"
    const val PING = "ping"
    const val SYSTEM_INFO = "system.info"
    const val TELEMETRY_SUBSCRIBE = "telemetry.subscribe"
    const val TELEMETRY_UPDATE = "telemetry.update"
    const val TELEMETRY_UNSUBSCRIBE = "telemetry.unsubscribe"
    const val TELEMETRY_FRAME = "telemetry.frame"
    const val ALERTS_LIST = "alerts.list"
    const val ALERTS_SET = "alerts.set"
    const val ALERTS_DELETE = "alerts.delete"
    const val ALERTS_ACTIVE = "alerts.active"
    const val ALERT_RAISED = "alert.raised"
    const val ALERT_CLEARED = "alert.cleared"
    const val APPS_LIST = "apps.list"
    const val APPS_LAUNCH = "apps.launch"
    const val WINDOWS_LIST = "windows.list"
    const val WINDOWS_FOCUS = "windows.focus"
    const val WINDOWS_ACTION = "windows.action"
    const val MACROS_LIST = "macros.list"
    const val MACROS_RUN = "macros.run"
    const val MACRO_PROGRESS = "macro.progress"
    const val MACRO_DONE = "macro.done"
    const val MEDIA_KEY = "media.key"
    const val AUDIO_GET = "audio.get"
    const val AUDIO_SET = "audio.set"
    const val MEDIA_GET = "media.get"
    const val MEDIA_VOLUME = "media.volume"
    const val AUDIO_DEVICE = "audio.device"
    const val POWER_ACTION = "power.action"
    const val SESSION_LOCK = "session.lock"
    const val SESSION_UNLOCK = "session.unlock"
    const val TRANSFER_SAVED = "transfer.saved"
    const val CLIPBOARD_GET = "clipboard.get"
    const val CLIPBOARD_SET = "clipboard.set"
    const val CLIPBOARD_WATCH = "clipboard.watch"
    const val CLIPBOARD_CHANGED = "clipboard.changed"
    const val INPUT_TEXT = "input.text"
    const val INPUT_POINTER = "input.pointer"
    const val SCREEN_SOURCES = "screen.sources"
    const val SCREEN_CAPTURE = "screen.capture"
    const val SCREEN_STREAM_START = "screen.stream.start"
    const val SCREEN_STREAM_STOP = "screen.stream.stop"
    const val SCREEN_ACK = "screen.ack"
    const val SCREEN_STREAM_ENDED = "screen.stream.ended"
    const val PHONE_SCREEN_START = "phone.screen.start"
    const val PHONE_SCREEN_STOP = "phone.screen.stop"
    const val PHONE_SCREEN_ACK = "phone.screen.ack"
    const val PHONE_SCREEN_STATE = "phone.screen.state"
    const val UPDATE_INFO = "update.info"
    const val PROCESSES_LIST = "processes.list"
    const val PROCESSES_END = "processes.end"
    const val BLUETOOTH_GET = "bluetooth.get"
    const val BLUETOOTH_SET = "bluetooth.set"
    const val DISCORD_GET = "discord.get"
    const val DISCORD_ACT = "discord.act"
    const val QUOTA_GET = "quota.get"
    const val ZELORA_STATUS = "zelora.status"
    const val ZELORA_MODE = "zelora.mode"
    const val ZELORA_BOOST = "zelora.boost"
    const val LAYOUT_GET = "layout.get"
    const val LAYOUT_CHANGED = "layout.changed"
}

object Scopes {
    const val TELEMETRY_READ = "telemetry.read"
    const val APPS_LAUNCH = "apps.launch"
    const val MACROS_RUN = "macros.run"
    const val MEDIA_CONTROL = "media.control"
    const val POWER_CONTROL = "power.control"
    const val FILES_WRITE = "files.write"
    const val CLIPBOARD_RW = "clipboard.rw"
    const val SCREEN_VIEW = "screen.view"
    const val CONFIG_ALERTS = "config.alerts"
    const val UNLOCK = "pc.unlock"
    const val INPUT_CONTROL = "input.control"
    const val PC_MANAGE = "pc.manage"
    const val DISCORD_USE = "discord.use"
    const val ZELORA_CONTROL = "zelora.control"
}

/** Bu uygulamanın PC'ye bildirdiği yetenekler. */
object PhoneCaps {
    const val SCREEN = "phone.screen"
    val ALL = listOf(SCREEN)
}

object ErrorCodes {
    const val BAD_REQUEST = "bad_request"
    const val UNAUTHENTICATED = "unauthenticated"
    const val SCOPE_DENIED = "scope_denied"
    const val NOT_FOUND = "not_found"
    const val CONFLICT = "conflict"
    const val UNSUPPORTED = "unsupported"
    const val RATE_LIMITED = "rate_limited"
    const val WRONG_PASSWORD = "wrong_password"
    const val NOT_LOCKED = "not_locked"
    const val UNAVAILABLE = "unavailable"
}

object CloseCodes {
    const val PROTOCOL_ERROR = 4400
    const val AUTH_FAILED = 4401
    const val PAIRING_CLOSED = 4403
    const val HANDSHAKE_TIMEOUT = 4408
    const val UNSUPPORTED_VERSION = 4426
    const val RATE_LIMITED = 4429
}

// ── Gövdeler ─────────────────────────────────────────────────────────
@Serializable object Empty
@Serializable data class ErrorBody(val code: String, val message: String? = null, val retry: Boolean = false, val retryAfterMs: Long? = null)
@Serializable data class ProtoRange(val min: Int, val max: Int)
@Serializable data class Hello(val pcId: String, val pcName: String, val proto: ProtoRange, val serverNonce: String, val caps: List<String>)
@Serializable data class PairRequest(val pairingToken: String, val devicePubkey: String, val deviceName: String, val deviceModel: String, val osVersion: String?, val sig: String)
@Serializable data class PairPending(val verifyCode: String)
@Serializable data class EndpointInfo(val addr: String, val kind: String)
@Serializable data class PairResult(val deviceId: String, val scopes: List<String>, val pcName: String, val endpoints: List<EndpointInfo> = emptyList())
@Serializable data class AuthResponse(val deviceId: String, val clientNonce: String, val ts: Long, val sig: String, val proto: Int, val caps: List<String> = PhoneCaps.ALL)
@Serializable data class SessionReady(val sessionId: String, val sessionToken: String, val expiresIn: Int, val scopes: List<String>, val caps: List<String>)
@Serializable data class AuthRefreshed(val sessionToken: String, val expiresIn: Int)

@Serializable data class TelemetrySubscribe(val intervalMs: Int, val metrics: List<String>)
@Serializable data class TelemetrySubscribed(val subId: String, val intervalMs: Int)
@Serializable data class TelemetryUpdate(val subId: String, val intervalMs: Int)
@Serializable data class TelemetryUnsubscribe(val subId: String)

@Serializable data class CpuMetrics(val load: Double? = null, val temp: Double? = null, val clockMhz: Double? = null, val powerW: Double? = null, val cores: List<Double?>? = null)
@Serializable data class GpuMetrics(val id: String, val name: String? = null, val load: Double? = null, val temp: Double? = null, val vramUsedMb: Double? = null, val vramTotalMb: Double? = null, val powerW: Double? = null, val fanPct: Double? = null)
@Serializable data class RamMetrics(val usedMb: Double? = null, val totalMb: Double? = null) {
    val usedPct: Double? get() = if (usedMb != null && totalMb != null && totalMb > 0) usedMb / totalMb * 100 else null
}
@Serializable data class DiskMetrics(val id: String, val usedPct: Double? = null, val readBps: Double? = null, val writeBps: Double? = null, val temp: Double? = null)
@Serializable data class NetMetrics(val id: String, val rxBps: Double? = null, val txBps: Double? = null)
@Serializable data class TelemetryFrame(
    val subId: String? = null, val seq: Long = 0,
    val cpu: CpuMetrics? = null, val gpu: List<GpuMetrics>? = null, val ram: RamMetrics? = null,
    val disk: List<DiskMetrics>? = null, val net: List<NetMetrics>? = null,
)
@Serializable data class SystemInfo(val pcName: String, val osVersion: String, val cpuName: String? = null, val logicalCores: Int = 0, val ramTotalMb: Double? = null, val gpus: List<String> = emptyList(), val disks: List<String> = emptyList(), val uptimeS: Long = 0, val caps: List<String> = emptyList(), val endpoints: List<EndpointInfo> = emptyList(), val wakeMacs: List<String> = emptyList())

@Serializable data class AlertRule(val ruleId: String, val metric: String, val op: String, val value: Double, val forMs: Int = 5000, val clearBelow: Double? = null, val severity: String = "warn", val enabled: Boolean = true)
@Serializable data class AlertRules(val rules: List<AlertRule>)
@Serializable data class AlertDelete(val ruleId: String)
@Serializable data class AlertRaised(val ruleId: String, val metric: String, val value: Double, val threshold: Double, val severity: String, val since: Long)
@Serializable data class AlertCleared(val ruleId: String, val value: Double? = null, val durationMs: Long)
@Serializable data class AlertsActive(val active: List<AlertRaised>)

@Serializable data class AppInfo(val appId: String, val name: String, val kind: String, val iconUrl: String? = null, val running: Boolean = false, val pinned: Boolean = false, val argsProfiles: List<String> = emptyList())
@Serializable data class AppsList(val apps: List<AppInfo>)
@Serializable data class AppsLaunch(val appId: String, val argsProfile: String? = null)
@Serializable data class LaunchResult(val pid: Int? = null)
@Serializable data class WindowInfo(val hwnd: Long, val title: String, val appId: String? = null, val pid: Int, val minimized: Boolean)
@Serializable data class WindowsList(val windows: List<WindowInfo>)
@Serializable data class WindowFocus(val hwnd: Long)
@Serializable data class WindowAction(val hwnd: Long, val action: String)
@Serializable data class MacroInfo(val macroId: String, val name: String, val icon: String? = null, val colorRole: String = "neutral", val stepCount: Int = 0, val hasCommandSteps: Boolean = false)
@Serializable data class MacrosList(val macros: List<MacroInfo>)
@Serializable data class MacrosRun(val macroId: String)
@Serializable data class MacroRunStarted(val runId: String)
@Serializable data class MacroProgress(val runId: String, val step: Int, val total: Int)
@Serializable data class MacroDone(val runId: String, val ok: Boolean, val error: String? = null)
@Serializable data class SessionLockEvt(val locked: Boolean, val canUnlock: Boolean = false)
@Serializable data class SessionUnlockReq(val password: String)
@Serializable data class MediaKey(val key: String)
@Serializable data class AudioState(val volume: Int, val muted: Boolean, val deviceName: String? = null)
@Serializable data class AudioSet(val volume: Int? = null, val muted: Boolean? = null)
@Serializable data class NowPlaying(val title: String? = null, val artist: String? = null, val app: String? = null, val status: String = "stopped")
@Serializable data class PlayerVolume(val volume: Int, val muted: Boolean, val app: String? = null)
@Serializable data class AudioDevice(val id: String, val name: String, val isDefault: Boolean = false)
@Serializable data class MediaStatus(val now: NowPlaying? = null, val player: PlayerVolume? = null, val system: AudioState, val devices: List<AudioDevice> = emptyList())
@Serializable data class AudioDeviceSet(val id: String)
@Serializable data class PowerAction(val action: String, val confirm: Boolean, val delayS: Int? = null)

@Serializable data class TransferCreate(val clientRef: String, val name: String, val size: Long, val mime: String?, val sha256: String?, val category: String, val capturedAt: String?, val source: String?)
@Serializable data class TransferCreated(val transferId: String, val offset: Long, val chunkSize: Int, val expiresAt: String)
@Serializable data class TransferCompleted(val finalPathDisplay: String, val savedName: String, val size: Long)
@Serializable data class TransferSaved(val transferId: String, val savedName: String, val folderLabel: String)

@Serializable data class ClipboardContent(val kind: String, val text: String? = null, val length: Int? = null)
@Serializable data class ClipboardSet(val text: String)
@Serializable data class ClipboardWatch(val enabled: Boolean)
@Serializable data class ClipboardChanged(val kind: String, val preview: String? = null, val length: Int = 0)
@Serializable data class InputText(val text: String, val enter: Boolean = false)
/** Touchpad. [action]: move (PC pikseli), scroll (120 = tekerleğin bir dişi), down, up, click. */
@Serializable data class PointerInput(val action: String, val dx: Int = 0, val dy: Int = 0, val button: String = "left")
/** [screen] imlecin bulunduğu ekran (1'den başlar). [blocked]: altındaki pencere yönetici yetkisiyle çalışıyor, tıklama iletilmez. */
@Serializable data class PointerState(val screen: Int, val screens: Int, val blocked: Boolean = false)
@Serializable data class ScreenSource(val sourceId: String, val kind: String, val title: String, val width: Int, val height: Int, val primary: Boolean = false)
@Serializable data class ScreenSources(val sources: List<ScreenSource>)
@Serializable data class ScreenCaptureReq(val sourceId: String, val format: String? = "jpeg", val maxW: Int? = null)
@Serializable data class ScreenCaptureRes(val imageUrl: String, val width: Int, val height: Int, val format: String)
@Serializable data class ScreenStreamStart(val sourceId: String, val fps: Int = 2, val maxW: Int = 1280, val quality: Int = 60)
@Serializable data class ScreenStreamStarted(val streamId: Int, val fps: Int, val maxW: Int)
@Serializable data class ScreenStreamStop(val streamId: Int)
@Serializable data class ScreenAck(val streamId: Int, val seq: Long)
@Serializable data class ScreenStreamEnded(val streamId: Int, val reason: String)

@Serializable data class PhoneScreenStart(val streamId: Int, val maxSide: Int, val fps: Int, val bitRate: Int)
@Serializable data class PhoneScreenStop(val streamId: Int)
@Serializable data class PhoneScreenAck(val streamId: Int, val seq: Long)
@Serializable data class PhoneScreenState(val streamId: Int, val state: String, val reason: String? = null, val message: String? = null)

@Serializable data class PcUpdateInfo(val current: String, val latest: String? = null, val updateAvailable: Boolean = false, val checkedAt: Long? = null)
@Serializable data class AndroidUpdateInfo(val version: String, val size: Long, val sha256: String, val url: String, val notes: String? = null)
@Serializable data class UpdateInfo(val pc: PcUpdateInfo, val android: AndroidUpdateInfo? = null)

@Serializable data class ProcessListReq(val max: Int = 200, val sort: String = "cpu")
/** Aynı adlı işlemlerin toplamı. [cpu] bütün işlemcinin yüzdesidir. */
@Serializable data class ProcessItem(val name: String, val title: String, val count: Int, val cpu: Double, val memMb: Double, val canEnd: Boolean)
@Serializable data class ProcessList(val processes: List<ProcessItem>, val total: Int)
@Serializable data class ProcessEndReq(val name: String, val confirm: Boolean)
@Serializable data class ProcessEnded(val ended: Int, val failed: Int)

@Serializable data class BluetoothState(val available: Boolean, val on: Boolean, val devices: List<String> = emptyList(), val message: String? = null)
@Serializable data class BluetoothSet(val on: Boolean)

@Serializable data class DiscordGet(val channels: Boolean = false, val chat: Boolean = false)
@Serializable data class DiscordAct(val action: String, val on: Boolean? = null, val channel: String? = null)
/** [status]: off, not_running, waiting, refused, error, ready. ready değilse [message] nedenini söyler. */
@Serializable data class DiscordState(
    val status: String, val message: String? = null, val user: String? = null, val muted: Boolean = false, val deafened: Boolean = false,
    val voice: DiscordVoice? = null, val servers: List<DiscordServer>? = null, val notes: List<DiscordNote>? = null, val chat: DiscordChat? = null,
)
@Serializable data class DiscordVoice(val id: String, val name: String, val server: String? = null, val members: List<DiscordMember> = emptyList())
@Serializable data class DiscordMember(val id: String, val name: String, val muted: Boolean = false, val deafened: Boolean = false)
@Serializable data class DiscordServer(val id: String, val name: String, val voice: List<DiscordChannel> = emptyList(), val text: List<DiscordChannel> = emptyList())
@Serializable data class DiscordChannel(val id: String, val name: String)
@Serializable data class DiscordNote(val id: String, val ts: Long, val title: String, val body: String)
@Serializable data class DiscordChat(val channel: String? = null, val name: String? = null, val server: String? = null, val followsVoice: Boolean = true, val messages: List<DiscordMessage> = emptyList(), val message: String? = null)
@Serializable data class DiscordMessage(val id: String, val author: String, val text: String, val ts: Long, val attachments: Int = 0)

/** PC, Zelora Tune'un yanıtını en çok 17 sn bekler. */
const val ZELORA_TIMEOUT_MS = 20_000L
/** [status]: ready, busy, not_running, disabled. [mode]: none, game, work (yalnızca ready ve busy'de). */
@Serializable data class ZeloraState(val status: String, val mode: String? = null, val version: String? = null, val message: String? = null)
@Serializable data class ZeloraMode(val mode: String, val on: Boolean)

@Serializable data class QuotaGet(val provider: String? = null, val refresh: Boolean = false)
@Serializable data class QuotaState(val providers: List<QuotaProvider>)
/** [status]: loading, ok, missing, sign_in, error. */
@Serializable data class QuotaProvider(val id: String, val name: String, val status: String, val limits: List<QuotaLimit> = emptyList(), val message: String? = null, val plan: String? = null, val updatedAt: Long? = null)
@Serializable data class QuotaLimit(val label: String, val usedPct: Double, val resetsAt: Long? = null, val resetText: String? = null)

/** İkili ekran karesi (04-protokol.md §8, little-endian). */
class ScreenFrameData(val streamId: Int, val seq: Long, val tsMs: Long, val width: Int, val height: Int, val jpeg: ByteArray) {
    companion object {
        fun parse(b: ByteArray): ScreenFrameData? {
            if (b.size < 24 || b[0] != 0xCB.toByte() || b[1] != 0x01.toByte() || b[20] != 1.toByte()) return null
            val bb = java.nio.ByteBuffer.wrap(b).order(java.nio.ByteOrder.LITTLE_ENDIAN)
            return ScreenFrameData(
                streamId = bb.getShort(2).toInt() and 0xFFFF,
                seq = bb.getInt(4).toLong() and 0xFFFFFFFFL,
                tsMs = bb.getLong(8),
                width = bb.getShort(16).toInt() and 0xFFFF,
                height = bb.getShort(18).toInt() and 0xFFFF,
                jpeg = b.copyOfRange(24, b.size),
            )
        }
    }
}

/** Telefonun gönderdiği ikili ekran karesi (04-protokol.md §8.1, little-endian): bir H.264 erişim birimi. */
object PhoneScreenFrame {
    const val HEADER = 24

    /** [config]: SPS/PPS; anahtar karenin önüne eklenir. */
    fun encode(streamId: Int, seq: Long, ptsUs: Long, width: Int, height: Int, keyFrame: Boolean, config: ByteArray, h264: java.nio.ByteBuffer): ByteArray {
        val extra = if (keyFrame) config.size else 0
        val out = ByteArray(HEADER + extra + h264.remaining())
        val b = java.nio.ByteBuffer.wrap(out).order(java.nio.ByteOrder.LITTLE_ENDIAN)
        b.put(0xCB.toByte()).put(0x02).putShort(streamId.toShort()).putInt(seq.toInt()).putLong(ptsUs)
            .putShort(width.toShort()).putShort(height.toShort()).put(3).put(if (keyFrame) 1 else 0).putShort(0)
        b.put(config, 0, extra).put(h264)
        return out
    }
}

class ProtocolException(val code: String, message: String) : Exception(message)
