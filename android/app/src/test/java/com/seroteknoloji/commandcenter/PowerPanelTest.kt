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
    private fun PowerPanel.names() = listOf(name(primary)) + others.map(::name)

    @Test fun unlockedPcOffersLockFirst() =
        assertEquals(listOf("lock", "sleep", "restart", "shutdown", "signout"), online(locked = false).names())

    @Test fun lockedPcOffersUnlockFirstAndNoLock() =
        assertEquals(listOf("unlock", "sleep", "restart", "shutdown", "signout"), online(locked = true).names())

    /** PC, bağlanınca yalnızca kilitliyse durum bildirir: bilinmiyorken iki yön de bulunur. */
    @Test fun unknownLockKeepsUnlockSecondary() =
        assertEquals(listOf("lock", "unlock", "sleep", "restart", "shutdown", "signout"), online(locked = null).names())

    @Test fun onlyLockSkipsConfirmation() {
        val commands = online(locked = false).let { listOfNotNull(it.primary) + it.others }.filterIsInstance<PanelAction.Command>()
        assertEquals(listOf("lock"), commands.filter { it.choice.confirm == null }.map { it.choice.action })
    }

    /** Kilit açılamıyorsa yerine yıkıcı bir eylem öne çıkmaz; nedeni yazar. */
    @Test fun lockedWithoutUnlockPermissionHasNoPrimary() {
        val noScope = online(locked = true, scopes = listOf(Scopes.POWER_CONTROL))
        assertNull(noScope.primary)
        assertTrue(noScope.notes.single().contains("bu cihaz için kapalı"))
        val noCap = online(locked = true, caps = emptyList())
        assertNull(noCap.primary)
        assertTrue(noCap.notes.single().contains("PC'de kapalı"))
    }

    @Test fun withoutPowerPermissionUnlockStillWorks() {
        val p = online(locked = true, scopes = listOf(Scopes.UNLOCK))
        assertEquals(listOf("unlock"), p.names())
        assertTrue(p.notes.single().startsWith("Güç komutları"))
    }

    @Test fun offlineOffersWakeThenSignIn() {
        assertEquals(listOf("wake", "signin"), offline(canWake = true, canSignIn = true).names())
        assertEquals(listOf("wake"), offline(canWake = true, canSignIn = false).names())
    }

    @Test fun unknownMacExplainsWhereToSetIt() {
        val p = offline(canWake = false, canSignIn = true)
        assertEquals(listOf("signin"), p.names())
        assertEquals(listOf(WakeNeedsMac), p.notes)
        assertNull(offline(canWake = false, canSignIn = false).primary)
    }
}
