package com.seroteknoloji.commandcenter.ui.widgets

import com.seroteknoloji.commandcenter.protocol.PointerInput
import com.seroteknoloji.commandcenter.protocol.PointerState
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.launch
import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.hypot
import kotlin.math.min
import kotlin.math.roundToInt

/**
 * Touchpad hareketleri. PhoneBox'ın trackpad widget'ından uyarlanmıştır (MIT, © 2026 Ersin KOÇ; assets/licenses/PhoneBox-MIT.txt).
 * Uzunluklar dp, süreler ms'dir. Ana iş parçacığında çalışır; zamanı dışarıdan alır, böylece testte de aynı davranır.
 *
 * Tek parmak imleci taşır, dokunuş tıklar, basılı tutmak sol düğmeyi tutup sürükler. İki parmak kaydırır, iki parmakla
 * dokunuş sağ tıklar. Kaydırma çubuğunda ([down] bar = true) tek parmak kaydırır.
 */
internal class TouchpadEngine(
    private val speed: Float,
    natural: Boolean,
    private val send: (PointerInput) -> Unit,
    private val feel: (Feel) -> Unit = {},
) {
    enum class Feel { Click, RightClick, Drag }

    private class Finger(val startX: Float, val startY: Float, val downAt: Long, val bar: Boolean) {
        var x = startX; var y = startY; var movedAt = downAt
        val trail = ArrayDeque<Triple<Long, Float, Float>>().apply { add(Triple(downAt, startX, startY)) }
    }

    private val fingers = LinkedHashMap<Long, Finger>()
    private var most = 0                 // bu dokunuşta aynı anda basan en çok parmak
    private var moved = false
    private var done = false             // dokunuşun karşılığı gönderildi
    private var holdAt: Long? = null
    private var landingAt: Long? = null
    private var landX = 0f; private var landY = 0f     // ikinci parmak inebilir diye bekletilen ilk hareket
    private var moveX = 0f; private var moveY = 0f
    private var wheelX = 0f; private var wheelY = 0f
    private var axis: Char? = null
    private var sumX = 0f; private var sumY = 0f
    private val samples = ArrayDeque<Triple<Long, Float, Float>>()
    private var coastX = 0f; private var coastY = 0f; private var coastAt: Long? = null
    private var sentAt = 0L
    private val held = LinkedHashSet<String>()
    private val signX = if (natural) -1 else 1
    private val signY = if (natural) 1 else -1

    /** Basılı tutup sürükleme sürüyor. */
    var dragging = false; private set
    val holding: Boolean get() = dragging || held.isNotEmpty()

    /** [frame] çağrılması gerekiyor. */
    val active: Boolean get() = fingers.isNotEmpty() || coastAt != null || holding

    fun down(id: Long, x: Float, y: Float, t: Long, bar: Boolean = false) {
        stopCoasting()
        fingers[id] = Finger(x, y, t, bar)
        most = maxOf(most, fingers.size)
        if (fingers.size > 1) {
            landingAt = null; landX = 0f; landY = 0f; moveX = 0f; moveY = 0f; holdAt = null
            endDrag(t)
            axis = null; sumX = 0f; sumY = 0f
        } else if (!bar) { moved = false; done = false; holdAt = t + HoldMs }
    }

    fun move(id: Long, x: Float, y: Float, t: Long) {
        val f = fingers[id] ?: return
        val dx = x - f.x; val dy = y - f.y
        f.x = x; f.y = y
        if (f.bar) { wheelY += dy * WheelPerDp * signY; return }
        if (hypot(x - f.startX, y - f.startY) > TapSlop) { moved = true; if (!dragging) holdAt = null }

        // İkinci parmak bir kez değdiyse bu dokunuş artık imleci oynatmaz.
        if (fingers.size == 1 && most == 1) {
            val g = gain(f, dx, dy, t) * speed
            if (!dragging && (!moved || t - f.downAt < LandingMs)) {
                landX += dx * g; landY += dy * g
                if (moved && landingAt == null) landingAt = f.downAt + LandingMs
            } else {
                landingAt = null
                moveX += landX + dx * g; moveY += landY + dy * g
                landX = 0f; landY = 0f
            }
        } else if (fingers.size == 2) scroll(dx, dy, t)
    }

    private fun scroll(dx: Float, dy: Float, t: Long) {
        sumX += abs(dx); sumY += abs(dy)
        when (axis) {
            null -> if (sumX + sumY > 3) {
                moved = true
                axis = if (sumY >= sumX * 1.25f) 'y' else if (sumX >= sumY * 1.25f) 'x' else '*'
            }
            'y' -> if (abs(dx) > abs(dy) * 2.5f && abs(dx) > 7) axis = 'x'
            'x' -> if (abs(dy) > abs(dx) * 2.5f && abs(dy) > 7) axis = 'y'
        }
        // İki parmak ayrı ayrı bildirilir: her birine yarım pay.
        val wx = if (axis == 'y' || axis != 'x' && abs(dx) < 1.5f) 0f else dx * WheelPerDp / 2 * signX
        val wy = if (axis == 'x' || axis != 'y' && abs(dy) < 1.5f) 0f else dy * WheelPerDp / 2 * signY
        wheelX += wx; wheelY += wy
        if (wx != 0f || wy != 0f) {
            samples += Triple(t, wx, wy)
            while (t - samples.first().first > VelocityMs) samples.removeFirst()
        }
    }

    /** [cancelled]: dokunuşu sistem aldı (geri hareketi, bildirim gölgesi); tıklama sayılmaz. */
    fun up(id: Long, t: Long, cancelled: Boolean = false) {
        val f = fingers[id] ?: return
        holdAt = null
        if (fingers.size == 1 && most == 1) {
            landingAt = null
            if ((moved || dragging) && !cancelled) { moveX += landX; moveY += landY }
            landX = 0f; landY = 0f
        }
        val quick = t - f.downAt
        when {
            f.bar -> {}
            dragging -> { endDrag(t); done = true }
            moved || done || cancelled -> {}
            most == 1 && quick < TapMs -> click("left", Feel.Click, t)
            most == 2 && quick < TwoFingerTapMs -> click("right", Feel.RightClick, t)
        }
        fingers.remove(id)
        if (fingers.size < 2) { axis = null; sumX = 0f; sumY = 0f }
        if (fingers.isEmpty()) {
            val coast = !cancelled && most == 2 && moved
            most = 0; moved = false; done = false
            flush(t)
            if (coast) startCoasting(t) else samples.clear()
        }
    }

    /** Widget'ın kendi düğmeleri: basılıyken sol düğme tutulur, öbür parmak touchpad'de gezinirken sürükler. */
    fun press(button: String, t: Long) { if (held.add(button)) { flush(t); emit(PointerInput("down", button = button), t) } }
    fun release(button: String, t: Long) { if (held.remove(button)) { flush(t); emit(PointerInput("up", button = button), t) } }

    /** Her karede bir kez: biriken hareketi gönderir, süreleri ve kaymayı işletir. */
    fun frame(t: Long) {
        holdAt?.let {
            if (t >= it) {
                holdAt = null
                if (!moved && !done && most == 1 && fingers.size == 1 && !dragging) {
                    landingAt = null; landX = 0f; landY = 0f
                    flush(t)
                    dragging = true
                    emit(PointerInput("down"), t)
                    feel(Feel.Drag)
                }
            }
        }
        landingAt?.let { if (t >= it) { landingAt = null; moveX += landX; moveY += landY; landX = 0f; landY = 0f } }
        coast(t)
        flush(t)
        // PC, 3 sn haber alamazsa basılı düğmeyi bırakır.
        if (holding && t - sentAt >= KeepAliveMs) emit(PointerInput("move"), t)
    }

    /** Widget kapanıyor ya da uygulama arka plana geçiyor: basılı hiçbir şey kalmaz. */
    fun reset(t: Long) {
        endDrag(t)
        held.toList().forEach { release(it, t) }
        fingers.clear(); stopCoasting()
        holdAt = null; landingAt = null
        landX = 0f; landY = 0f; moveX = 0f; moveY = 0f; wheelX = 0f; wheelY = 0f
        most = 0; moved = false; done = false; axis = null
    }

    private fun endDrag(t: Long) {
        if (!dragging) return
        flush(t)
        dragging = false
        emit(PointerInput("up"), t)
    }

    private fun click(button: String, kind: Feel, t: Long) {
        flush(t)
        emit(PointerInput("click", button = button), t)
        feel(kind)
        done = true
    }

    private fun flush(t: Long) {
        val x = moveX.roundToInt(); val y = moveY.roundToInt()
        moveX -= x; moveY -= y
        if (x != 0 || y != 0) emit(PointerInput("move", x, y), t)
        val wx = wheelX.roundToInt(); val wy = wheelY.roundToInt()
        wheelX -= wx; wheelY -= wy
        if (wx != 0 || wy != 0) emit(PointerInput("scroll", wx, wy), t)
    }

    private fun emit(e: PointerInput, t: Long) { sentAt = t; send(e) }

    /** Son 45 ms'lik hıza göre kazanç. Uzun bir duraklamadan sonraki ilk hareket, duraklamayla ağırlaşmasın diye tek başına ölçülür. */
    private fun gain(f: Finger, dx: Float, dy: Float, t: Long): Float {
        val pause = t - f.movedAt
        f.movedAt = t
        if (pause > 60) {
            f.trail.clear()
            f.trail += Triple(t - 35, f.x - dx, f.y - dy)
        }
        f.trail += Triple(t, f.x, f.y)
        while (f.trail.size > 2 && t - f.trail.first().first > 45) f.trail.removeFirst()
        val (t0, x0, y0) = f.trail.first()
        return curve(if (t > t0) hypot(f.x - x0, f.y - y0) / (t - t0) else 0f)
    }

    private fun startCoasting(t: Long) {
        val last = samples.lastOrNull()
        if (last == null || t - last.first > VelocityMs) { samples.clear(); return }
        val span = maxOf(24L, last.first - samples.first().first).toFloat()
        var vx = samples.sumOf { it.second.toDouble() }.toFloat() / span
        var vy = samples.sumOf { it.third.toDouble() }.toFloat() / span
        samples.clear()
        val v = hypot(vx, vy)
        if (v < 1.2f) return
        val k = min(1f, 45f / v); vx *= k; vy *= k
        coastX = vx; coastY = vy; coastAt = t
    }

    private fun coast(t: Long) {
        val dt = t - (coastAt ?: return)
        if (dt <= 0) return
        if (dt > 200) { stopCoasting(); return }     // araya uzun bir takılma girdi: sıçramasın
        val decay = exp(-dt / CoastTau)
        wheelX += coastX * CoastTau * (1 - decay); wheelY += coastY * CoastTau * (1 - decay)
        coastX *= decay; coastY *= decay; coastAt = t
        if (hypot(coastX, coastY) < 0.12f) stopCoasting()
    }

    private fun stopCoasting() { coastAt = null; coastX = 0f; coastY = 0f; samples.clear() }

    companion object {
        const val HoldMs = 350L
        const val LandingMs = 40L
        const val KeepAliveMs = 1000L
        private const val TapMs = 300L
        private const val TwoFingerTapMs = 400L
        private const val TapSlop = 6f
        private const val VelocityMs = 90L
        private const val CoastTau = 230f
        private const val WheelPerDp = 10f           // 12 dp = tekerleğin bir dişi (120)

        /**
         * [v] dp/ms hızındaki parmağın 1 dp'sine düşen imleç pikseli. Yavaşta 1,4 (küçük düğmeye nişan), olağan hızda 3,5,
         * hızlı itişte 5,1. PhoneBox tabanı hep 3,5'ti ve yavaşlatmayı Windows'un fare hızlandırmasına bırakıyordu; burada
         * imlecin yerini PC kendisi hesapladığı için yavaş bölüm de eğridedir.
         */
        internal fun curve(v: Float): Float { val s = v * v; return 1.4f + 2.1f * s / (0.04f + s) + 1.6f * s / (2f + s) }
    }
}

/**
 * Touchpad olaylarını PC'ye sırayla gönderir. Ağ yavaşlayınca olaylar birikmez: yanıt bekleyen [MaxFlying] istekten sonrası
 * tek harekette toplanır, imleç parmağın gerisinde kalmaz. Ana iş parçacığında kullanılır.
 */
internal class PointerLink(
    private val scope: CoroutineScope,
    private val call: suspend (PointerInput) -> PointerState,
    private val report: (Result<PointerState>) -> Unit,
) {
    private val queue = ArrayDeque<PointerInput>()
    private var flying = 0

    fun send(e: PointerInput) {
        val last = queue.lastOrNull()
        if (last != null && last.action == e.action && (e.action == "move" || e.action == "scroll")) queue[queue.lastIndex] = last.copy(dx = last.dx + e.dx, dy = last.dy + e.dy)
        else queue += e
        pump()
    }

    private fun pump() {
        while (flying < MaxFlying && queue.isNotEmpty()) {
            val e = queue.removeFirst()
            flying++
            // UNDISPATCHED: istek, sıradaki olaydan önce sokete yazılmış olur.
            scope.launch(start = CoroutineStart.UNDISPATCHED) {
                try { report(Result.success(call(e))) }
                catch (x: CancellationException) { throw x }
                catch (x: Exception) {
                    queue.removeAll { it.action != "up" }     // bağlantı dönünce eski tıklamalar yapılmasın
                    report(Result.failure(x))
                }
                finally { flying--; pump() }
            }
        }
    }

    companion object { const val MaxFlying = 3 }
}
