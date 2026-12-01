package com.seroteknoloji.commandcenter.ui.icons

import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus

/** assets/icons/icons.json'daki bir ikon: p = birincil çizgi, a = vurgu çizgi, af/pf = dolgular. */
data class BrandIconDef(
    val name: String,
    val label: String,
    val primary: List<String>,
    val accent: List<String>,
    val accentFill: List<String>,
    val primaryFill: List<String>,
)

fun BrandIconDef.toImageVector(primaryColor: Color, accentColor: Color): ImageVector {
    val b = ImageVector.Builder(name = name, defaultWidth = 24.dp, defaultHeight = 24.dp, viewportWidth = 24f, viewportHeight = 24f)
    fun nodes(d: String) = PathParser().parsePathString(d).toNodes()
    primaryFill.forEach { b.addPath(nodes(it), fill = SolidColor(primaryColor)) }
    primary.forEach { b.addPath(nodes(it), stroke = SolidColor(primaryColor), strokeLineWidth = 2f, strokeLineCap = StrokeCap.Round, strokeLineJoin = StrokeJoin.Round) }
    accent.forEach { b.addPath(nodes(it), stroke = SolidColor(accentColor), strokeLineWidth = 2f, strokeLineCap = StrokeCap.Round, strokeLineJoin = StrokeJoin.Round) }
    accentFill.forEach { b.addPath(nodes(it), fill = SolidColor(accentColor)) }
    return b.build()
}

/**
 * Marka ikonu (mavi + tek turuncu vurgu). Dekoratiftir; anlamı yanındaki metin taşır.
 * [tint] verilirse tek renk çizilir (örn. seçili gezinme öğesi, renkli buton üstü).
 */
@Composable
fun BrandIcon(def: BrandIconDef, modifier: Modifier = Modifier, size: Dp = 24.dp, tint: Color? = null) {
    val s = LocalStatus.current
    val p = tint ?: s.brandPrimary
    val a = tint ?: s.brandAccent
    val vector = remember(def, p, a) { def.toImageVector(p, a) }
    Image(vector, contentDescription = null, modifier = modifier.size(size))
}
