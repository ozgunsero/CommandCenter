package com.seroteknoloji.commandcenter.ui.icons

import android.content.res.Resources
import android.graphics.BitmapFactory
import android.util.SparseArray
import androidx.annotation.DrawableRes
import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.FilterQuality
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.ui.theme.LocalDark

/** Simge setinden kesilmiş bir resim ([dark]); [light]: aynı resmin açık tema için koyulaştırılmış renklisi. Liste: assets/icons/icons.json. */
data class BrandIconDef(val name: String, val label: String, @param:DrawableRes val dark: Int, @param:DrawableRes val light: Int)

/** Resimler ekranda hep küçülür; mipmap ince çizgileri kırmadan küçültür. Yalnızca ana iş parçacığı kullanır. */
private val bitmaps = SparseArray<ImageBitmap>()
private fun bitmap(resources: Resources, @DrawableRes id: Int): ImageBitmap = bitmaps[id]
    ?: BitmapFactory.decodeResource(resources, id, BitmapFactory.Options().apply { inScaled = false }).apply { setHasMipMap(true) }.asImageBitmap().also { bitmaps.put(id, it) }

/**
 * Marka simgesi, setin kendi renklerinde (camgöbeği ve turuncu); renk temasıyla değişmez. Dekoratiftir; anlamı yanındaki metin taşır.
 * [tint] verilirse tek renk çizilir (örn. renkli düğme üstü).
 */
@Composable
fun BrandIcon(def: BrandIconDef, modifier: Modifier = Modifier, size: Dp = 24.dp, tint: Color? = null) {
    val resources = LocalResources.current
    val id = if (LocalDark.current) def.dark else def.light
    Image(remember(id) { bitmap(resources, id) }, contentDescription = null, modifier = modifier.size(size),
        colorFilter = tint?.let { ColorFilter.tint(it) }, filterQuality = FilterQuality.High)
}
