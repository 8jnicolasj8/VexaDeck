package app.vexadeck.android.ui

import android.Manifest
import android.content.pm.PackageManager
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.ImageProxy
import androidx.camera.core.Preview
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.LocalLifecycleOwner
import app.vexadeck.android.data.PairedHost
import app.vexadeck.android.ui.components.CardSurface
import app.vexadeck.android.ui.components.DotGrid
import app.vexadeck.android.ui.theme.GeistMono
import app.vexadeck.android.ui.theme.LocalAccent
import app.vexadeck.android.ui.theme.VexaColors
import com.google.zxing.BinaryBitmap
import com.google.zxing.MultiFormatReader
import com.google.zxing.PlanarYUVLuminanceSource
import com.google.zxing.common.HybridBinarizer
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

@Composable
fun PairScreen(
    hosts: List<PairedHost>,
    connecting: String?,
    error: String?,
    onPairLink: (String) -> Unit,
    onConnect: (PairedHost) -> Unit,
    onForget: (PairedHost) -> Unit,
    modifier: Modifier = Modifier,
) {
    val accent = LocalAccent.current
    var manual by remember { mutableStateOf(false) }
    var text by remember { mutableStateOf("") }

    Box(modifier.fillMaxSize().background(VexaColors.Bg)) {
        DotGrid()
        Row(
            Modifier.fillMaxSize().padding(24.dp),
            horizontalArrangement = Arrangement.spacedBy(24.dp),
        ) {
            Column(Modifier.weight(1f).fillMaxHeight()) {
                Text("VexaDeck", color = VexaColors.Text, fontSize = 26.sp, fontWeight = FontWeight.SemiBold)
                Text(
                    "Escaneá el QR de la PC",
                    color = VexaColors.Text2,
                    fontSize = 13.sp,
                    modifier = Modifier.padding(top = 2.dp),
                )
                Box(
                    Modifier
                        .fillMaxWidth()
                        .weight(1f)
                        .padding(top = 14.dp)
                        .clip(RoundedCornerShape(24.dp))
                        .border(1.dp, VexaColors.Hairline, RoundedCornerShape(24.dp)),
                ) {
                    QrScanner { value -> onPairLink(value) }
                    Box(
                        Modifier
                            .align(Alignment.BottomCenter)
                            .fillMaxWidth()
                            .background(VexaColors.Bg.copy(alpha = 0.85f))
                            .padding(10.dp),
                    ) {
                        Text(
                            text = "Panel → Emparejar → Android (app)",
                            color = VexaColors.Text2,
                            fontSize = 11.sp,
                            fontFamily = GeistMono,
                        )
                    }
                }
                if (connecting != null) {
                    Text(
                        connecting,
                        color = accent,
                        fontSize = 12.sp,
                        modifier = Modifier.padding(top = 10.dp),
                    )
                }
                if (error != null) {
                    Text(
                        error,
                        color = VexaColors.Danger,
                        fontSize = 12.sp,
                        modifier = Modifier.padding(top = 10.dp),
                    )
                }
            }

            Column(Modifier.width(320.dp).fillMaxHeight()) {
                CardSurface(Modifier.fillMaxWidth()) {
                    Column(Modifier.padding(14.dp)) {
                        Text("Otra forma", color = VexaColors.Text, fontSize = 13.sp, fontWeight = FontWeight.Medium)
                        Text(
                            "Pegá el enlace que muestra la PC o conectate a una ya emparejada.",
                            color = VexaColors.Muted,
                            fontSize = 11.sp,
                            modifier = Modifier.padding(top = 2.dp, bottom = 8.dp),
                        )
                        if (manual) {
                            BasicTextField(
                                value = text,
                                onValueChange = { text = it },
                                singleLine = false,
                                maxLines = 3,
                                textStyle = TextStyle(color = VexaColors.Text, fontSize = 11.sp, fontFamily = GeistMono),
                                cursorBrush = SolidColor(accent),
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .height(56.dp)
                                    .clip(RoundedCornerShape(12.dp))
                                    .background(VexaColors.Surface2)
                                    .padding(8.dp),
                            )
                            Row(
                                Modifier.padding(top = 8.dp),
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                Pill("Emparejar", accent, filled = true) {
                                    if (text.isNotBlank()) onPairLink(text)
                                }
                                Pill("Cancelar", VexaColors.Text2) { manual = false }
                            }
                        } else {
                            Pill("Pegar enlace", accent) { manual = true }
                        }
                    }
                }

                Text(
                    "MIS PCs",
                    color = VexaColors.Muted,
                    fontSize = 9.sp,
                    letterSpacing = 1.sp,
                    modifier = Modifier.padding(top = 16.dp, bottom = 6.dp),
                )
                if (hosts.isEmpty()) {
                    Text("Todavía no emparejaste ninguna PC.", color = VexaColors.Muted, fontSize = 11.sp)
                }
                hosts.forEach { host ->
                    Row(
                        Modifier
                            .fillMaxWidth()
                            .padding(bottom = 6.dp)
                            .clip(RoundedCornerShape(14.dp))
                            .background(VexaColors.Surface1)
                            .border(1.dp, VexaColors.Hairline, RoundedCornerShape(14.dp))
                            .clickable { onConnect(host) }
                            .padding(horizontal = 12.dp, vertical = 10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Box(
                            Modifier
                                .size(8.dp)
                                .clip(CircleShape)
                                .background(app.vexadeck.android.ui.theme.parseColor(host.color))
                        )
                        Column(Modifier.weight(1f).padding(start = 10.dp)) {
                            Text(host.name, color = VexaColors.Text, fontSize = 13.sp, fontWeight = FontWeight.Medium)
                            Text(
                                host.addresses.firstOrNull() ?: "—",
                                color = VexaColors.Muted,
                                fontSize = 10.sp,
                                fontFamily = GeistMono,
                            )
                        }
                        Text(
                            "Olvidar",
                            color = VexaColors.Muted,
                            fontSize = 10.sp,
                            modifier = Modifier
                                .clip(RoundedCornerShape(999.dp))
                                .clickable { onForget(host) }
                                .padding(horizontal = 8.dp, vertical = 4.dp),
                        )
                    }
                }
                Spacer(Modifier.weight(1f))
                Text(
                    "Sin internet · sin telemetría · el enlace se usa una sola vez",
                    color = VexaColors.Muted,
                    fontSize = 10.sp,
                )
            }
        }
    }
}

@Composable
private fun Pill(label: String, color: androidx.compose.ui.graphics.Color, filled: Boolean = false, onClick: () -> Unit) {
    Box(
        Modifier
            .clip(RoundedCornerShape(999.dp))
            .background(if (filled) color else androidx.compose.ui.graphics.Color.Transparent)
            .border(1.dp, if (filled) color else VexaColors.Hairline, RoundedCornerShape(999.dp))
            .clickable { onClick() }
            .padding(horizontal = 14.dp, vertical = 6.dp),
    ) {
        Text(
            text = label,
            color = if (filled) VexaColors.OnAccent else VexaColors.Text2,
            fontSize = 12.sp,
            fontWeight = FontWeight.Medium,
        )
    }
}

/**
 * CameraX preview plus ZXing decoding in the background. Only the QR payload
 * is read: no frame ever leaves the device.
 */
@Composable
private fun QrScanner(onDecode: (String) -> Unit) {
    val context = LocalContext.current
    val lifecycleOwner = LocalLifecycleOwner.current
    val granted = remember {
        ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED
    }
    var hasPermission by remember { mutableStateOf(granted) }
    val request = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { hasPermission = it }
    LaunchedEffect(granted) { if (!granted) request.launch(Manifest.permission.CAMERA) }

    if (!hasPermission) {
        Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
            Text(
                "Necesitás la cámara para escanear el QR",
                color = VexaColors.Text2,
                fontSize = 12.sp,
            )
        }
        return
    }

    val previewView = remember {
        PreviewView(context).apply {
            scaleType = PreviewView.ScaleType.FILL_CENTER
            implementationMode = PreviewView.ImplementationMode.COMPATIBLE
        }
    }
    val delivered = remember { AtomicBoolean(false) }

    DisposableEffect(Unit) {
        val executor = Executors.newSingleThreadExecutor()
        val providerFuture = ProcessCameraProvider.getInstance(context)
        var provider: ProcessCameraProvider? = null
        providerFuture.addListener({
            val cameraProvider = providerFuture.get()
            provider = cameraProvider
            val preview = Preview.Builder().build().also { it.setSurfaceProvider(previewView.surfaceProvider) }
            val analysis = ImageAnalysis.Builder()
                .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                .build()
            analysis.setAnalyzer(executor) { image ->
                if (delivered.get()) {
                    image.close()
                    return@setAnalyzer
                }
                val text = decodeQr(image)
                image.close()
                if (text != null && delivered.compareAndSet(false, true)) {
                    previewView.post { onDecode(text) }
                }
            }
            runCatching {
                cameraProvider.unbindAll()
                cameraProvider.bindToLifecycle(
                    lifecycleOwner,
                    CameraSelector.DEFAULT_BACK_CAMERA,
                    preview,
                    analysis,
                )
            }
        }, ContextCompat.getMainExecutor(context))

        onDispose {
            runCatching { provider?.unbindAll() }
            executor.shutdown()
        }
    }

    AndroidView(factory = { previewView }, modifier = Modifier.fillMaxSize())
}

private fun decodeQr(image: ImageProxy): String? {
    return try {
        val plane = image.planes[0]
        val width = image.width
        val height = image.height
        val rowStride = plane.rowStride
        val pixelStride = plane.pixelStride
        val buffer = plane.buffer
        // Build a packed luminance array: YUV_420_888 may interleave pixels.
        val data = ByteArray(width * height)
        if (pixelStride == 1 && rowStride == width) {
            buffer.get(data)
        } else {
            val row = ByteArray(rowStride)
            for (y in 0 until height) {
                val remaining = buffer.limit() - y * rowStride
                if (remaining <= 0) break
                buffer.position(y * rowStride)
                buffer.get(row, 0, minOf(rowStride, remaining))
                for (x in 0 until width) {
                    val index = x * pixelStride
                    if (index < row.size) data[y * width + x] = row[index]
                }
            }
        }
        val source = PlanarYUVLuminanceSource(data, width, height, 0, 0, width, height, false)
        val bitmap = BinaryBitmap(HybridBinarizer(source))
        val reader = MultiFormatReader()
        val result = reader.decodeWithState(bitmap)
        result.text
    } catch (_: Exception) {
        null
    }
}
