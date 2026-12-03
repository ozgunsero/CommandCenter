package com.seroteknoloji.commandcenter.ui.screens

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Check
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.seroteknoloji.commandcenter.ui.theme.LocalDark
import com.seroteknoloji.commandcenter.ui.theme.Palettes

/** Renk teması seçici: her tema birincil renginde bir daire ve küçük vurgu noktası (o anki gündüz/gece çeşidiyle). */
@Composable
fun PalettePicker(selected: String, onSelect: (String) -> Unit) {
    val dark = LocalDark.current
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Palettes.all.chunked(3).forEach { row ->
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                row.forEach { p ->
                    val primary = if (dark) p.darkPrimary else p.lightPrimary
                    val accent = if (dark) p.darkAccent else p.lightAccent
                    val isSel = p.id == selected
                    Column(
                        Modifier.weight(1f).heightIn(min = 88.dp).clip(MaterialTheme.shapes.medium)
                            .selectable(isSel, role = Role.RadioButton) { onSelect(p.id) }
                            .padding(vertical = 8.dp),
                        horizontalAlignment = Alignment.CenterHorizontally,
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Box(Modifier.size(48.dp)
                            .then(if (isSel) Modifier.border(3.dp, MaterialTheme.colorScheme.onSurface, CircleShape).padding(5.dp) else Modifier.padding(4.dp))
                            .clip(CircleShape).background(primary)) {
                            Box(Modifier.size(14.dp).align(Alignment.BottomEnd).offset((-3).dp, (-3).dp)
                                .border(2.dp, primary, CircleShape).clip(CircleShape).background(accent))
                            if (isSel) Icon(Icons.Filled.Check, null, Modifier.size(20.dp).align(Alignment.Center),
                                tint = if (primary.luminance() > 0.5f) Color.Black else Color.White)
                        }
                        Text(p.name, style = MaterialTheme.typography.labelMedium, maxLines = 1, overflow = TextOverflow.Ellipsis,
                            textAlign = TextAlign.Center, color = if (isSel) MaterialTheme.colorScheme.onSurface else MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                }
            }
        }
    }
}
