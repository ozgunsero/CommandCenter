package com.seroteknoloji.commandcenter.ui.screens

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.Preview
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLifecycleOwner
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import com.google.mlkit.vision.barcode.BarcodeScannerOptions
import com.google.mlkit.vision.barcode.BarcodeScanning
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.common.InputImage
import com.seroteknoloji.commandcenter.AppGraph
import com.seroteknoloji.commandcenter.data.PairingLink
import com.seroteknoloji.commandcenter.net.PairStep
import com.seroteknoloji.commandcenter.ui.Fmt
import com.seroteknoloji.commandcenter.ui.components.FlatCard
import com.seroteknoloji.commandcenter.ui.components.InfoBanner
import com.seroteknoloji.commandcenter.ui.icons.BrandIcon
import com.seroteknoloji.commandcenter.ui.icons.BrandIconData
import com.seroteknoloji.commandcenter.ui.shell.FormDialog
import com.seroteknoloji.commandcenter.ui.shell.ScreenInsets
import com.seroteknoloji.commandcenter.ui.theme.LocalStatus
import com.seroteknoloji.commandcenter.ui.theme.NumberStyle
import kotlinx.coroutines.launch
import java.util.concurrent.Executors

@Composable
fun Wordmark(modifier: Modifier = Modifier) {
    val s = LocalStatus.current
    Text(buildAnnotatedString {
        withStyle(SpanStyle(color = s.brandAccent)) { append("Command") }
        withStyle(SpanStyle(color = s.brandPrimary)) { append("Center") }
    }, style = MaterialTheme.typography.headlineSmall.copy(fontWeight = FontWeight.Bold), modifier = modifier)
}

@Composable
fun WelcomeScreen(onScan: () -> Unit, onLink: (String) -> Unit) {
    var manual by remember { mutableStateOf(false) }
    val intro: @Composable () -> Unit = {
        LogoMark(Modifier.size(88.dp))
        Spacer(Modifier.height(16.dp))
        Wordmark()
        Spacer(Modifier.height(8.dp))
        Text("Bilgisayarınızı telefondan izleyin ve yönetin. Uygulama açın, sıcaklıkları takip edin, fotoğraf ve dosya gönderin.",
            style = MaterialTheme.typography.bodyMedium, textAlign = TextAlign.Center, color = MaterialTheme.colorScheme.onSurfaceVariant,
            modifier = Modifier.widthIn(max = 420.dp))
    }
    val steps: @Composable () -> Unit = {
        FlatCard(Modifier.widthIn(max = 480.dp).fillMaxWidth()) {
            Text("Başlamak için", style = MaterialTheme.typography.titleSmall)
            Spacer(Modifier.height(8.dp))
            Step(1, "PC'de CommandCenter'ı açın.")
            Step(2, "Cihazlar → Yeni cihaz eşleştir'e basın.")
            Step(3, "Ekrandaki QR kodu bu telefonla tarayın.")
        }
    }
    val start: @Composable () -> Unit = {
        Button(onClick = onScan, modifier = Modifier.widthIn(max = 480.dp).fillMaxWidth().heightIn(min = 52.dp)) {
            BrandIcon(BrandIconData.pair, size = 20.dp, tint = MaterialTheme.colorScheme.onPrimary)
            Spacer(Modifier.size(8.dp)); Text("QR kodu tara")
        }
        TextButton(onClick = { manual = true }, modifier = Modifier.heightIn(min = 48.dp)) { Text("Kodu elle yapıştır") }
    }
    Scaffold(contentWindowInsets = ScreenInsets) { pad ->
        BoxWithConstraints(Modifier.fillMaxSize().padding(pad).padding(horizontal = 24.dp)) {
            if (maxWidth > maxHeight) Row(Modifier.fillMaxSize(), horizontalArrangement = Arrangement.spacedBy(32.dp), verticalAlignment = Alignment.CenterVertically) {
                Column(Modifier.weight(1f).verticalScroll(rememberScrollState()).padding(vertical = 16.dp), horizontalAlignment = Alignment.CenterHorizontally) { intro() }
                Column(Modifier.weight(1f).verticalScroll(rememberScrollState()).padding(vertical = 16.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                    steps()
                    Spacer(Modifier.height(16.dp))
                    start()
                }
            } else Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(top = 48.dp, bottom = 16.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                intro()
                Spacer(Modifier.height(32.dp))
                steps()
                Spacer(Modifier.weight(1f).heightIn(min = 24.dp))
                start()
            }
        }
    }
    if (manual) PasteLinkDialog(onDismiss = { manual = false }, onLink = { manual = false; onLink(it) })
}

@Composable
private fun Step(n: Int, text: String) {
    Row(Modifier.padding(vertical = 4.dp), verticalAlignment = Alignment.Top) {
        Text("$n.", style = MaterialTheme.typography.bodyMedium.merge(NumberStyle), modifier = Modifier.widthIn(min = 22.dp), color = MaterialTheme.colorScheme.primary)
        Text(text, style = MaterialTheme.typography.bodyMedium)
    }
}

@Composable
fun LogoMark(modifier: Modifier = Modifier) {
    val s = LocalStatus.current
    // assets/icons/icons.json → logo (64 birim)
    val outer = listOf(45f to 9.5f, 22.5f to 9.5f, 9.5f to 22.5f, 9.5f to 41.5f, 22.5f to 54.5f, 45f to 54.5f)
    val inner = listOf(40.5f to 21.5f, 28.5f to 21.5f, 22.5f to 27.5f, 22.5f to 36.5f, 28.5f to 42.5f, 40.5f to 42.5f)
    val chevron = listOf(55f to 21f, 42.5f to 32f, 55f to 43f)
    Canvas(modifier.semantics { contentDescription = "CommandCenter logosu" }) {
        val k = size.minDimension / 64f
        fun poly(pts: List<kotlin.Pair<Float, Float>>, c: Color, w: Float) {
            val p = androidx.compose.ui.graphics.Path()
            pts.forEachIndexed { i, (x, y) -> if (i == 0) p.moveTo(x * k, y * k) else p.lineTo(x * k, y * k) }
            drawPath(p, c, style = Stroke(width = w * k, join = androidx.compose.ui.graphics.StrokeJoin.Miter))
        }
        poly(outer, s.brandPrimary, 8f)
        poly(inner, s.brandAccent, 6.5f)
        poly(chevron, Color(0xFF2EC5FF), 4.5f)
        val f = androidx.compose.ui.graphics.Path().apply { moveTo(51f * k, 27.5f * k); lineTo(45f * k, 32f * k); lineTo(51f * k, 36.5f * k); close() }
        drawPath(f, s.brandAccent)
    }
}

@Composable
fun PasteLinkDialog(onDismiss: () -> Unit, onLink: (String) -> Unit) {
    var text by remember { mutableStateOf("") }
    val err = text.takeIf { it.isNotBlank() }?.let { PairingLink.parse(it.trim()).exceptionOrNull()?.message }
    FormDialog("Kodu yapıştır", onDismiss, buttons = {
        TextButton(onClick = onDismiss) { Text("Vazgeç") }
        Button(onClick = { onLink(text.trim()) }, enabled = text.isNotBlank() && err == null) { Text("Devam") }
    }) {
        Text("PC'deki QR kodun altındaki bağlantıyı (ccbridge://…) yapıştırın.", style = MaterialTheme.typography.bodyMedium)
        OutlinedTextField(text, { text = it }, singleLine = false, minLines = 2, maxLines = 4, isError = err != null,
            supportingText = { err?.let { Text(it) } }, label = { Text("Bağlantı") }, modifier = Modifier.fillMaxWidth())
    }
}

// ── QR tarayıcı ───────────────────────────────────────────────────────
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ScannerScreen(onBack: () -> Unit, onCode: (String) -> Unit) {
    val context = LocalContext.current
    var granted by remember { mutableStateOf(ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) }
    var denied by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<String?>(null) }
    var manual by remember { mutableStateOf(false) }
    val launcher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted = it; denied = !it }
    LaunchedEffect(Unit) { if (!granted) launcher.launch(Manifest.permission.CAMERA) }

    Scaffold(contentWindowInsets = ScreenInsets, topBar = {
        TopAppBar(windowInsets = ScreenInsets.only(WindowInsetsSides.Horizontal + WindowInsetsSides.Top), title = { Text("QR kodu tara") }, navigationIcon = {
            IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Geri") }
        })
    }) { pad ->
        MainAndSide(Modifier.fillMaxSize().padding(pad), main = {
            Box(contentAlignment = Alignment.Center) {
                if (granted) {
                    CameraQr(onDetected = { raw ->
                        PairingLink.parse(raw).fold({ onCode(raw) }, { error = it.message })
                    })
                    ScanFrame()
                } else {
                    Column(Modifier.verticalScroll(rememberScrollState()).padding(24.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(12.dp)) {
                        Text("Kamera izni gerekli", style = MaterialTheme.typography.titleMedium)
                        Text("QR kodu okumak için kameraya erişim gerekiyor. Görüntü cihazdan çıkmaz; yalnızca kod çözülür.",
                            style = MaterialTheme.typography.bodyMedium, textAlign = TextAlign.Center, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        if (denied) Button(onClick = { launcher.launch(Manifest.permission.CAMERA) }) { Text("İzin ver") }
                    }
                }
            }
        }, side = {
            Column(Modifier.verticalScroll(rememberScrollState()).padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                error?.let { InfoBanner("warn", "Bu kod kullanılamıyor", it) }
                Text("PC'de Cihazlar → Yeni cihaz eşleştir ekranındaki kodu çerçeveye getirin.",
                    style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                OutlinedButton(onClick = { manual = true }, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) { Text("Kodu elle yapıştır") }
            }
        })
    }
    if (manual) PasteLinkDialog(onDismiss = { manual = false }, onLink = { manual = false; onCode(it) })
}

/** Dikeyde alt alta, yatayda yan yana. İki parça da tek çağrı noktasındadır: dönünce kamera yeniden başlamaz. */
@Composable
private fun MainAndSide(modifier: Modifier, main: @Composable () -> Unit, side: @Composable () -> Unit) =
    Layout(contents = listOf(main, side), modifier = modifier) { (mains, sides), c ->
        val wide = c.maxWidth > c.maxHeight
        val sideP = sides.first().measure(
            if (wide) minOf(300.dp.roundToPx(), c.maxWidth / 2).let { Constraints(minWidth = it, maxWidth = it, maxHeight = c.maxHeight) }
            else Constraints(minWidth = c.maxWidth, maxWidth = c.maxWidth, maxHeight = c.maxHeight / 2))
        val mainP = mains.first().measure(
            if (wide) Constraints.fixed(c.maxWidth - sideP.width, c.maxHeight) else Constraints.fixed(c.maxWidth, c.maxHeight - sideP.height))
        layout(c.maxWidth, c.maxHeight) {
            mainP.placeRelative(0, 0)
            if (wide) sideP.placeRelative(mainP.width, (c.maxHeight - sideP.height) / 2) else sideP.placeRelative(0, mainP.height)
        }
    }

@Composable
private fun ScanFrame() {
    val c = MaterialTheme.colorScheme.primary
    Canvas(Modifier.fillMaxSize()) {
        val side = minOf(240.dp.toPx(), size.minDimension * 0.85f)   // yatayda alan kısadır
        drawRoundRect(c, topLeft = Offset((size.width - side) / 2, (size.height - side) / 2), size = Size(side, side),
            cornerRadius = CornerRadius(16.dp.toPx()), style = Stroke(3.dp.toPx()))
    }
}

@Composable
private fun CameraQr(onDetected: (String) -> Unit) {
    val context = LocalContext.current
    val owner = LocalLifecycleOwner.current
    val executor = remember { Executors.newSingleThreadExecutor() }
    val scanner = remember { BarcodeScanning.getClient(BarcodeScannerOptions.Builder().setBarcodeFormats(Barcode.FORMAT_QR_CODE).build()) }
    var last by remember { mutableStateOf("") }
    DisposableEffect(Unit) { onDispose { executor.shutdown(); scanner.close() } }

    // Etkinlik dönünce yeniden kurulmaz: PreviewView ekran yönünü kendisi izler, ML Kit de kodu her yönde okur.
    AndroidView(factory = { ctx ->
        val view = PreviewView(ctx).apply { scaleType = PreviewView.ScaleType.FILL_CENTER }
        val providerFuture = ProcessCameraProvider.getInstance(ctx)
        providerFuture.addListener({
            val provider = providerFuture.get()
            val preview = Preview.Builder().build().also { it.surfaceProvider = view.surfaceProvider }
            val analysis = ImageAnalysis.Builder().setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST).build()
            analysis.setAnalyzer(executor) { proxy ->
                val media = proxy.image
                if (media == null) { proxy.close(); return@setAnalyzer }
                scanner.process(InputImage.fromMediaImage(media, proxy.imageInfo.rotationDegrees))
                    .addOnSuccessListener { codes ->
                        codes.firstNotNullOfOrNull { it.rawValue }?.let { raw ->
                            if (raw != last) { last = raw; ContextCompat.getMainExecutor(ctx).execute { onDetected(raw) } }
                        }
                    }
                    .addOnCompleteListener { proxy.close() }
            }
            runCatching {
                provider.unbindAll()
                provider.bindToLifecycle(owner, CameraSelector.DEFAULT_BACK_CAMERA, preview, analysis)
            }
        }, ContextCompat.getMainExecutor(ctx))
        view
    }, modifier = Modifier.fillMaxSize())
}

// ── Eşleştirme ────────────────────────────────────────────────────────
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun PairingScreen(graph: AppGraph, link: Result<PairingLink>, onDone: () -> Unit, onRescan: () -> Unit, onBack: () -> Unit) {
    var step by remember { mutableStateOf<PairStep?>(null) }
    var attempt by remember { mutableStateOf(0) }
    var paired by rememberSaveable { mutableStateOf(false) }   // süreç ölüp ekran geri yüklenince tek kullanımlık kod yeniden denenmesin
    val scope = rememberCoroutineScope()
    val parsed = link.getOrNull()

    LaunchedEffect(attempt) {
        when (parsed) {
            is PairingLink.Pair -> {
                if (paired) graph.profiles.all().firstOrNull { it.pcId == parsed.pcId }?.let { step = PairStep.Done(it); return@LaunchedEffect }
                val profile = graph.pairing.run(parsed, graph.deviceName, graph.deviceModel, "${android.os.Build.VERSION.RELEASE}") { s -> step = s }
                if (profile != null) {
                    graph.profiles.upsert(profile)
                    graph.profiles.setActive(profile.pcId)
                    paired = true
                }
            }
            is PairingLink.EndpointUpdate -> {
                val existing = graph.profiles.all().firstOrNull { it.pcId == parsed.pcId }
                step = when {
                    existing == null -> PairStep.Failed("Bu PC henüz eşleşmemiş. PC'de eşleştirme QR'ını açın.")
                    existing.certFp != parsed.certFp -> PairStep.Failed("PC'nin kimliği değişmiş (kimlik sıfırlanmış olabilir). Yeniden eşleştirin.")
                    else -> {
                        graph.profiles.updateEndpoints(parsed.pcId, parsed.hosts, parsed.port, parsed.pcName)
                        graph.connections.retryNow()
                        PairStep.Done(existing)
                    }
                }
            }
            null -> step = PairStep.Failed(link.exceptionOrNull()?.message ?: "Kod okunamadı")
        }
    }

    Scaffold(contentWindowInsets = ScreenInsets, topBar = {
        TopAppBar(windowInsets = ScreenInsets.only(WindowInsetsSides.Horizontal + WindowInsetsSides.Top), title = { Text(if (parsed is PairingLink.EndpointUpdate) "Adres güncelleme" else "Eşleştirme") }, navigationIcon = {
            IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Geri") }
        })
    }) { pad ->
        Column(
            Modifier.fillMaxSize().padding(pad).verticalScroll(rememberScrollState()).padding(24.dp),
            horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(16.dp),
        ) {
            BrandIcon(BrandIconData.devices, size = 48.dp)
            Text(parsed?.pcName ?: "PC", style = MaterialTheme.typography.titleLarge)
            when (val s = step) {
                null, is PairStep.Connecting -> {
                    LinearProgressIndicator(Modifier.widthIn(max = 360.dp).fillMaxWidth())
                    Text(when {
                        s == null -> "Hazırlanıyor…"
                        s.host == "127.0.0.1" -> "USB üzerinden deneniyor…"
                        else -> "${s.host} adresine bağlanılıyor…"
                    }, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite })
                }
                is PairStep.AwaitingApproval -> {
                    Text("PC'de bu kod görünüyor mu?", style = MaterialTheme.typography.titleMedium)
                    FlatCard {
                        Text(Fmt.code(s.verifyCode), style = MaterialTheme.typography.displayMedium.merge(NumberStyle).copy(letterSpacing = 4.sp),
                            modifier = Modifier.semantics { contentDescription = "Doğrulama kodu " + s.verifyCode.toList().joinToString(" ") })
                    }
                    Text("Kodlar aynıysa PC'de 'Onayla ve eşleştir'e basın. Farklıysa PC'de reddedin.",
                        style = MaterialTheme.typography.bodyMedium, textAlign = TextAlign.Center, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp)
                        Text("PC'de onay bekleniyor…", style = MaterialTheme.typography.bodySmall, modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite })
                    }
                }
                is PairStep.Done -> {
                    InfoBanner("ok", if (parsed is PairingLink.EndpointUpdate) "Adres güncellendi" else "Eşleştirildi",
                        if (parsed is PairingLink.EndpointUpdate) "Yeni adresle bağlanılıyor." else "İzinler: ${s.profile.scopes.joinToString { Fmt.scope(it) }}")
                    Button(onClick = onDone, modifier = Modifier.widthIn(max = 360.dp).fillMaxWidth().heightIn(min = 52.dp)) { Text("Panele git") }
                }
                is PairStep.Failed -> {
                    InfoBanner("warn", "Eşleştirilemedi", s.message)
                    Button(onClick = onRescan, modifier = Modifier.widthIn(max = 360.dp).fillMaxWidth().heightIn(min = 52.dp)) { Text("Yeniden tara") }
                    if (parsed is PairingLink.Pair && parsed.expiresAt > System.currentTimeMillis())
                        OutlinedButton(onClick = { step = null; scope.launch { attempt++ } }, modifier = Modifier.heightIn(min = 48.dp)) { Text("Tekrar dene") }
                }
            }
        }
    }
}
