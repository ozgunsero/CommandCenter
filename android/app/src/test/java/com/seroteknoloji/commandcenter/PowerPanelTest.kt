package com.seroteknoloji.commandcenter

import com.seroteknoloji.commandcenter.protocol.Scopes
import com.seroteknoloji.commandcenter.ui.screens.PanelAction
import com.seroteknoloji.commandcenter.ui.screens.PowerPanel
import com.seroteknoloji.commandcenter.ui.screens.WakeNeedsMac
import com.seroteknoloji.commandcenter.ui.screens.powerPanel
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class PowerPanelTest {
    private val all = listOf(Scopes.POWER_CONTROL, Scopes.UNLOCK)
    private fun online(locked: Boolean?, scopes: List<String> = all, caps: List<String> = listOf("unlock")) =
        powerPanel(true, locked, scopes, caps, canWake = true, canSignIn = true)
    private fun offline(canWake: Boolean, canSignIn: Boolean) = powerPanel(false, null, emptyList(), emptyList(), canWake, canSignIn)

    private fun name(a: PanelAction?) = when (a) {
        null -> null
        is PanelAction.Command -> a.choice.action
        PanelAction.Unlock -> "unlock"
        PanelAction.Wake -> "wake"
        PanelAction.SignIn -> "signin"
    }
    private fun PowerPanel.usable() = cards.filter { it.blocked == null }.map { name(it.action) }
    private fun PowerPanel.why(action: String) = cards.single { name(it.action) == action }.blocked

    /** Kas hafızası: düğmeler PC'nin durumuna göre yer değiştirmez, kaybolmaz. */
    @Test fun cardsNeverMove() {
        val order = listOf("wake", "shutdown", "signin", "signout", "unlock", "lock", "sleep", "restart")
        val states = listOf(online(true), online(false), online(null), online(null, emptyList(), emptyList()), offline(true, true), offline(false, false))
        states.forEach { p -> assertEquals(order, p.cards.map { name(it.action) }) }
    }

    @Test fun unlockedPcSuggestsLock() {
        val p = online(locked = false)
        assertEquals("lock", name(p.suggested))
        assertEquals(listOf("shutdown", "signout", "lock", "sleep", "restart"), p.usable())
        assertEquals("PC kilitli değil.", p.why("unlock"))
        assertTrue(p.notes.isEmpty())
    }

    @Test fun lockedPcSuggestsUnlock() {
        val p = online(locked = true)
        assertEquals("unlock", name(p.suggested))
        assertEquals(listOf("shutdown", "signout", "unlock", "sleep", "restart"), p.usable())
        assertEquals("PC zaten kilitli.", p.why("lock"))
    }

    /** PC, bağlanınca yalnızca kilitliyse durum bildirir: bilinmiyorken iki yön de kullanılır. */
    @Test fun unknownLockKeepsBothDirections() {
        val p = online(locked = null)
        assertEquals("lock", name(p.suggested))
        assertTrue(p.usable().containsAll(listOf("lock", "unlock")))
    }

    @Test fun onlyLockSkipsConfirmation() {
        val commands = online(locked = false).cards.map { it.action }.filterIsInstance<PanelAction.Command>()
        assertEquals(listOf("lock"), commands.filter { it.choice.confirm == null }.map { it.choice.action })
    }

    /** Kilit açılamıyorsa yerine yıkıcı bir eylem öne çıkmaz; nedeni yazar. */
    @Test fun lockedWithoutUnlockPermissionSuggestsNothing() {
        val noScope = online(locked = true, scopes = listOf(Scopes.POWER_CONTROL))
        assertNull(noScope.suggested)
        assertTrue(noScope.notes.single().contains("bu cihaz için kapalı"))
        val noCap = online(locked = true, caps = emptyList())
        assertNull(noCap.suggested)
        assertTrue(noCap.notes.single().contains("PC'de kapalı"))
    }

    @Test fun withoutPowerPermissionUnlockStillWorks() {
        val p = online(locked = true, scopes = listOf(Scopes.UNLOCK))
        assertEquals(listOf("unlock"), p.usable())
        assertTrue(p.notes.single().startsWith("Güç komutları"))
    }

    @Test fun offlineOffersWakeThenSignIn() {
        val both = offline(canWake = true, canSignIn = true)
        assertEquals(listOf("wake", "signin"), both.usable())
        assertEquals("wake", name(both.suggested))
        assertEquals("PC'ye bağlanınca kullanılır.", both.why("shutdown"))
        assertEquals(listOf("wake"), offline(canWake = true, canSignIn = false).usable())
    }

    @Test fun unknownMacExplainsWhereToSetIt() {
        val p = offline(canWake = false, canSignIn = true)
        assertEquals("signin", name(p.suggested))
        assertEquals(listOf(WakeNeedsMac), p.notes)
        assertNull(offline(canWake = false, canSignIn = false).suggested)
    }
}
