package app.vexadeck.android.ui

import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.ExpandLess
import androidx.compose.material.icons.filled.ExpandMore
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Wifi
import androidx.compose.material3.Icon
import androidx.compose.material3.Snackbar
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import app.vexadeck.android.data.AlertEvent
import app.vexadeck.android.net.ContextDiagnostics
import app.vexadeck.android.net.LinkState
import app.vexadeck.android.ui.components.DotGrid
import app.vexadeck.android.ui.components.Label
import app.vexadeck.android.ui.components.PcChip
import app.vexadeck.android.ui.components.SegmentedModes
import app.vexadeck.android.ui.components.TelemetryStrip
import app.vexadeck.android.ui.theme.GeistMono
import app.vexadeck.android.ui.theme.VexaColors
import app.vexadeck.android.ui.theme.VexaTheme
import app.vexadeck.android.ui.theme.parseColor
import kotlinx.coroutines.launch

@Composable
fun VexaApp(vm: VexaViewModel) {
    val welcome by vm.welcome.collectAsStateWithLifecycle()
    val status by vm.status.collectAsStateWithLifecycle()
    val hosts by vm.hosts.collectAsStateWithLifecycle()
    val activeHost by vm.activeHost.collectAsStateWithLifecycle()
    val media by vm.media.collectAsStateWithLifecycle()
    val telemetry by vm.telemetry.collectAsStateWithLifecycle()
    val states by vm.states.collectAsStateWithLifecycle()
    val clipboard by vm.clipboard.collectAsStateWithLifecycle()
    val foreground by vm.foreground.collectAsStateWithLifecycle()
    val audioApps by vm.audioApps.collectAsStateWithLifecycle()
    val alerts by vm.alerts.collectAsStateWithLifecycle()
    val pairing by vm.pairing.collectAsStateWithLifecycle()
    val pairingError by vm.pairingError.collectAsStateWithLifecycle()

    val context = androidx.compose.ui.platform.LocalContext.current
    val activity = context as? android.app.Activity

    // A deep link (vexadeck://pair?...), e.g. from a QR read on another device.
    LaunchedEffect(Unit) {
        app.vexadeck.android.MainActivity.pendingLink?.let { raw ->
            app.vexadeck.android.MainActivity.pendingLink = null
            app.vexadeck.android.net.PairLink.parse(raw)?.let { vm.pair(it) }
        }
    }
    val mode = vm.activeMode
    val accent = parseColor(mode?.accent ?: welcome?.pcColor)
    val oled = mode?.screen?.oled == true

    VexaTheme(accent = accent, oled = oled) {
        if (activeHost == null) {
            PairScreen(
                hosts = hosts,
                connecting = pairing,
                error = pairingError,
                onPairLink = { raw ->
                    app.vexadeck.android.net.PairLink.parse(raw)?.let { vm.pair(it) }
                        ?: run { vm.pairFromText(raw) }
                },
                onConnect = { vm.connect(it) },
                onForget = { vm.forget(it) },
            )
            return@VexaTheme
        }

        var showUtilities by remember { mutableStateOf(false) }
        var showSettings by remember { mutableStateOf(false) }
        var showDiagnostics by remember { mutableStateOf(false) }
        // Ajustes → Diagnóstico, and the shortcut: five taps on the PC chip.
        var pcTaps by remember { mutableLongStateOf(0L) }
        var pcTapCount by remember { mutableIntStateOf(0) }
        val diagnostics by vm.diagnostics.collectAsStateWithLifecycle()
        val pager = rememberPagerState(pageCount = { 2 })
        val scope = rememberCoroutineScope()
        val snackbar = remember { SnackbarHostState() }
        var lastBack by remember { mutableLongStateOf(0L) }
        val alert = alerts.lastOrNull()

        LaunchedEffect(Unit) {
            vm.toast.collect { snackbar.showSnackbar(it) }
        }

        BackHandler {
            when {
                showSettings -> showSettings = false
                showUtilities -> showUtilities = false
                pager.currentPage == 1 -> scope.launch { pager.animateScrollToPage(0) }
                else -> {
                    val now = System.currentTimeMillis()
                    if (now - lastBack < 2000) {
                        activity?.finish()
                    } else {
                        lastBack = now
                        scope.launch { snackbar.showSnackbar("Tocá otra vez para salir") }
                    }
                }
            }
        }

        Box(Modifier.fillMaxSize().background(if (oled) Color.Black else VexaColors.Bg)) {
            if (!oled) DotGrid()

            Column(Modifier.fillMaxSize()) {
                TopBar(
                    pcName = welcome?.pcName ?: activeHost?.name ?: "PC",
                    pcColor = parseColor(welcome?.pcColor ?: activeHost?.color),
                    online = status.state == LinkState.Connected,
                    latency = status.latencyMs,
                    modes = vm.config.modes,
                    activeModeId = mode?.id,
                    page = pager.currentPage,
                    accent = accent,
                    utilitiesOpen = showUtilities,
                    onMode = { vm.setMode(it) },
                    onUtilities = { showUtilities = !showUtilities },
                    onSettings = { showSettings = true },
                    onPcTap = {
                        val now = System.currentTimeMillis()
                        pcTapCount = if (now - pcTaps < 2000) pcTapCount + 1 else 1
                        pcTaps = now
                        if (pcTapCount >= 5) {
                            pcTapCount = 0
                            showDiagnostics = true
                            showSettings = true
                        }
                    },
                )

                HorizontalPager(
                    state = pager,
                    modifier = Modifier.weight(1f).fillMaxWidth(),
                    beyondViewportPageCount = 1,
                ) { page ->
                    if (page == 0) {
                        HomeScreen(
                            mode = mode,
                            media = media,
                            telemetry = telemetry.metrics,
                            states = states,
                            artUrl = vm.client.artUrl(media.artHash),
                            activeBoardName = vm.board?.name,
                            foreground = foreground,
                            audioApps = audioApps,
                            online = status.state == LinkState.Connected,
                            onMedia = { cmd, value -> vm.mediaCommand(cmd, value) },
                            onAction = { id, value -> vm.sendAction(id, value) },
                            onVolume = { vm.setMasterVolume(it) },
                            onMute = { vm.toggleMute() },
                            onAppVolume = { process, value -> vm.setAppVolume(process, value) },
                            onAppMute = { process, muted -> vm.setAppMute(process, muted) },
                            onClipboard = { showUtilities = true },
                            onOpenUtilities = { showUtilities = true },
                        )
                    } else {
                        Column(Modifier.fillMaxSize()) {
                            DeckScreen(
                                board = vm.board,
                                states = states,
                                online = status.state == LinkState.Connected,
                                pinned = welcome?.pinned == true,
                                onAction = { id, value -> vm.sendAction(id, value) },
                                onFolder = { },
                                modifier = Modifier.weight(1f),
                            )
                            TelemetryStrip(
                                metrics = mode?.telemetryBar ?: emptyList(),
                                values = telemetry.metrics,
                                accent = accent,
                                alertedMetric = alert?.metric,
                            )
                        }
                    }
                }
            }

            if (status.state != LinkState.Connected && status.state != LinkState.Idle) {
                OfflineStrip(status.message, onRetry = { vm.reconnect() })
            }

            AnimatedVisibility(
                visible = showUtilities,
                enter = slideInVertically { -it } + fadeIn(),
                exit = slideOutVertically { -it } + fadeOut(),
                modifier = Modifier.align(Alignment.TopCenter),
            ) {
                UtilitiesPanel(
                    clipboard = clipboard,
                    alerts = alerts,
                    accent = accent,
                    onClose = { showUtilities = false },
                    onCopy = { vm.toast("Copiado en el celular") },
                    onSend = { text, paste -> vm.sendClipboard(text, paste) },
                    onDismissAlert = { vm.dismissAlert(it) },
                    onClearAlerts = { vm.clearAlerts() },
                    onMuteAlerts = { vm.muteAlerts() },
                )
            }

            AnimatedVisibility(
                visible = showSettings,
                enter = fadeIn(),
                exit = fadeOut(),
            ) {
                SettingsPanel(
                    hosts = hosts,
                    activeServerId = activeHost?.serverId,
                    version = welcome?.serverVersion ?: "",
                    online = status.state == LinkState.Connected,
                    latency = status.latencyMs,
                    diagnostics = diagnostics,
                    openDiagnostics = showDiagnostics,
                    onClose = { showSettings = false; showDiagnostics = false },
                    onResync = { vm.resync() },
                    onReconnect = { vm.reconnect() },
                    onPairAnother = { vm.disconnect() },
                    onForget = { vm.forget(it) },
                )
            }

            alert?.takeIf { it.severity == "critical" }?.let {
                AlertBanner(
                    alert = it,
                    modifier = Modifier.align(Alignment.TopCenter).padding(top = 48.dp),
                    onDismiss = { vm.dismissAlert(it) },
                )
            }

            SnackbarHost(
                hostState = snackbar,
                modifier = Modifier.align(Alignment.BottomCenter).padding(bottom = 40.dp),
            ) { data ->
                Snackbar(
                    containerColor = VexaColors.Surface3,
                    contentColor = VexaColors.Text,
                    shape = RoundedCornerShape(12.dp),
                ) { Text(data.visuals.message, fontSize = 12.sp) }
            }

            // After a while without the PC, the whole UI gives way to a single
            // power button (and comes back when the connection returns).
            WakeOverlay(
                online = status.state == LinkState.Connected,
                hostName = welcome?.pcName ?: activeHost?.name ?: "la PC",
                canWake = !(welcome?.mac ?: activeHost?.mac).isNullOrBlank(),
                onWake = { vm.wakeOnLan() },
            )
        }
    }
}

@Composable
private fun TopBar(
    pcName: String,
    pcColor: Color,
    online: Boolean,
    latency: Int?,
    modes: List<app.vexadeck.android.data.Mode>,
    activeModeId: String?,
    page: Int,
    accent: Color,
    utilitiesOpen: Boolean,
    onMode: (String) -> Unit,
    onUtilities: () -> Unit,
    onSettings: () -> Unit,
    onPcTap: () -> Unit,
) {
    Row(
        Modifier
            .fillMaxWidth()
            .height(44.dp)
            .padding(horizontal = 16.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        PcChip(
            name = pcName,
            color = pcColor,
            online = online,
            modifier = Modifier.pointerInput(Unit) { detectTapGestures { onPcTap() } },
        )

        if (modes.isNotEmpty() && page == 0) {
            SegmentedModes(modes = modes, activeId = activeModeId, accent = accent, onSelect = onMode)
        } else if (modes.isNotEmpty()) {
            val current = modes.firstOrNull { it.id == activeModeId } ?: modes.first()
            Box(
                Modifier
                    .clip(RoundedCornerShape(999.dp))
                    .background(VexaColors.Surface1)
                    .border(1.dp, VexaColors.Hairline, RoundedCornerShape(999.dp))
                    .pointerInput(current.id) { detectTapGestures { onUtilities() } }
                    .padding(horizontal = 12.dp, vertical = 4.dp),
            ) {
                Text(current.name, color = accent, fontSize = 11.sp, fontWeight = FontWeight.Medium)
            }
        }

        Spacer(Modifier.weight(1f))

        Row(horizontalArrangement = Arrangement.spacedBy(4.dp)) {
            repeat(2) { index ->
                Box(
                    Modifier
                        .size(if (index == page) 6.dp else 4.dp)
                        .clip(CircleShape)
                        .background(if (index == page) accent else VexaColors.Surface3)
                )
            }
        }

        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(
                imageVector = Icons.Filled.Wifi,
                contentDescription = null,
                tint = if (online) VexaColors.Ok else VexaColors.Muted,
                modifier = Modifier.size(14.dp),
            )
            Text(
                text = latency?.let { "$it ms" } ?: "— ms",
                color = VexaColors.Text2,
                fontSize = 10.sp,
                fontFamily = GeistMono,
                modifier = Modifier.padding(start = 4.dp),
            )
        }

        Icon(
            imageVector = if (utilitiesOpen) Icons.Filled.ExpandLess else Icons.Filled.ExpandMore,
            contentDescription = "Utilidades",
            tint = VexaColors.Text2,
            modifier = Modifier
                .size(30.dp)
                .clip(CircleShape)
                .clickable { onUtilities() }
                .padding(6.dp),
        )
        Icon(
            imageVector = Icons.Filled.Settings,
            contentDescription = "Ajustes",
            tint = VexaColors.Text2,
            modifier = Modifier
                .size(30.dp)
                .clip(CircleShape)
                .clickable { onSettings() }
                .padding(6.dp),
        )
    }
}

@Composable
private fun OfflineStrip(message: String?, onRetry: () -> Unit) {
    Row(
        Modifier
            .padding(16.dp)
            .clip(RoundedCornerShape(999.dp))
            .background(VexaColors.Surface3)
            .padding(horizontal = 14.dp, vertical = 6.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Box(Modifier.size(6.dp).clip(CircleShape).background(VexaColors.Warn))
        Text(
            text = message?.takeIf { it.isNotBlank() }?.let { "Sin conexión — $it" } ?: "Sin conexión — reintentando…",
            color = VexaColors.Text2,
            fontSize = 11.sp,
        )
        Text(
            "Reintentar",
            color = VexaColors.Text,
            fontSize = 11.sp,
            modifier = Modifier.clip(RoundedCornerShape(999.dp)).clickable { onRetry() }.padding(horizontal = 6.dp, vertical = 2.dp),
        )
    }
}

@Composable
private fun UtilitiesPanel(
    clipboard: String?,
    alerts: List<AlertEvent>,
    accent: Color,
    onClose: () -> Unit,
    onCopy: () -> Unit,
    onSend: (String, Boolean) -> Unit,
    onDismissAlert: (AlertEvent) -> Unit,
    onClearAlerts: () -> Unit,
    onMuteAlerts: () -> Unit,
) {
    val clipboardManager = LocalClipboardManager.current
    var draft by remember { mutableStateOf("") }

    Column(
        Modifier
            .fillMaxWidth()
            .padding(horizontal = 16.dp, vertical = 8.dp)
            .clip(RoundedCornerShape(24.dp))
            .background(VexaColors.Surface1)
            .border(1.dp, VexaColors.Hairline, RoundedCornerShape(24.dp))
            .padding(16.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Label("Utilidades")
            Spacer(Modifier.weight(1f))
            Icon(
                Icons.Filled.Close,
                contentDescription = "Cerrar",
                tint = VexaColors.Muted,
                modifier = Modifier.size(20.dp).clickable { onClose() },
            )
        }
        Row(Modifier.padding(top = 12.dp), horizontalArrangement = Arrangement.spacedBy(20.dp)) {
            Column(Modifier.weight(1f)) {
                Label("Portapapeles")
                Text(
                    text = clipboard?.takeIf { it.isNotBlank() }?.take(300) ?: "Sin texto de la PC",
                    color = VexaColors.Text2,
                    fontSize = 12.sp,
                    maxLines = 3,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(top = 6.dp)
                        .clip(RoundedCornerShape(12.dp))
                        .background(VexaColors.Surface2)
                        .padding(10.dp),
                )
                BasicTextField(
                    value = draft,
                    onValueChange = { draft = it },
                    textStyle = TextStyle(color = VexaColors.Text, fontSize = 12.sp),
                    cursorBrush = SolidColor(accent),
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(top = 8.dp)
                        .height(40.dp)
                        .clip(RoundedCornerShape(12.dp))
                        .background(VexaColors.Surface2)
                        .padding(10.dp),
                )
                Row(Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    SmallAction("Enviar", accent, filled = true) {
                        if (draft.isNotBlank()) {
                            onSend(draft, false)
                            draft = ""
                        }
                    }
                    SmallAction("Enviar y pegar", VexaColors.Text2) {
                        if (draft.isNotBlank()) {
                            onSend(draft, true)
                            draft = ""
                        }
                    }
                    SmallAction("Copiar de PC", VexaColors.Text2) {
                        clipboard?.let {
                            clipboardManager.setText(AnnotatedString(it))
                            onCopy()
                        }
                    }
                }
            }
            Column(Modifier.weight(1f)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Label("Alertas")
                    Spacer(Modifier.weight(1f))
                    Text(
                        "Silenciar 30 min",
                        color = VexaColors.Muted,
                        fontSize = 10.sp,
                        modifier = Modifier.clickable { onMuteAlerts() },
                    )
                    Text(
                        "Limpiar",
                        color = VexaColors.Muted,
                        fontSize = 10.sp,
                        modifier = Modifier.padding(start = 10.dp).clickable { onClearAlerts() },
                    )
                }
                if (alerts.isEmpty()) {
                    Text("Sin alertas activas.", color = VexaColors.Muted, fontSize = 11.sp, modifier = Modifier.padding(top = 8.dp))
                }
                alerts.takeLast(4).reversed().forEach { alert ->
                    Row(
                        Modifier
                            .fillMaxWidth()
                            .padding(top = 6.dp)
                            .clip(RoundedCornerShape(10.dp))
                            .background(VexaColors.Surface2)
                            .clickable { onDismissAlert(alert) }
                            .padding(horizontal = 10.dp, vertical = 8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Box(
                            Modifier
                                .size(6.dp)
                                .clip(CircleShape)
                                .background(
                                    when (alert.severity) {
                                        "critical" -> VexaColors.Danger
                                        "warn" -> VexaColors.Warn
                                        else -> VexaColors.Info
                                    }
                                )
                        )
                        Text(
                            text = alert.text.ifBlank { alert.metric ?: "Alerta" },
                            color = VexaColors.Text2,
                            fontSize = 11.sp,
                            maxLines = 2,
                            modifier = Modifier.padding(start = 8.dp),
                        )
                    }
                }
            }
        }
    }
}

@Composable
private fun SettingsPanel(
    hosts: List<app.vexadeck.android.data.PairedHost>,
    activeServerId: String?,
    version: String,
    online: Boolean,
    latency: Int?,
    diagnostics: ContextDiagnostics,
    openDiagnostics: Boolean,
    onClose: () -> Unit,
    onResync: () -> Unit,
    onReconnect: () -> Unit,
    onPairAnother: () -> Unit,
    onForget: (app.vexadeck.android.data.PairedHost) -> Unit,
) {
    var showDiag by remember { mutableStateOf(openDiagnostics) }
    LaunchedEffect(openDiagnostics) { if (openDiagnostics) showDiag = true }
    Box(
        Modifier
            .fillMaxSize()
            .background(Color.Black.copy(alpha = 0.55f))
            .clickable { onClose() },
    ) {
        Column(
            Modifier
                .fillMaxHeight()
                .fillMaxWidth(0.45f)
                .align(Alignment.CenterEnd)
                .background(VexaColors.Surface1)
                .pointerInput(Unit) { detectTapGestures { } }
                .padding(20.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text("Ajustes", color = VexaColors.Text, fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
                Spacer(Modifier.weight(1f))
                Icon(
                    Icons.Filled.Close,
                    contentDescription = "Cerrar",
                    tint = VexaColors.Muted,
                    modifier = Modifier.size(20.dp).clickable { onClose() },
                )
            }
            Label("Estado")
            Text(
                text = if (online) "Conectada · ${latency ?: 0} ms" else "Sin conexión",
                color = if (online) VexaColors.Ok else VexaColors.Warn,
                fontSize = 12.sp,
            )
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                SmallAction("Reconectar", VexaColors.Text2) { onReconnect() }
                SmallAction("Re-sincronizar", VexaColors.Text2) { onResync() }
                SmallAction(if (showDiag) "Ocultar diagnóstico" else "Diagnóstico", VexaColors.Text2) {
                    showDiag = !showDiag
                }
            }

            if (showDiag) {
                DiagnosticsSection(diagnostics)
            }

            Label("PCs emparejadas")
            hosts.forEach { host ->
                Row(
                    Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(12.dp))
                        .background(VexaColors.Surface2)
                        .padding(horizontal = 10.dp, vertical = 8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Box(
                        Modifier
                            .size(7.dp)
                            .clip(CircleShape)
                            .background(if (host.serverId == activeServerId) VexaColors.Ok else VexaColors.Muted)
                    )
                    Column(Modifier.weight(1f).padding(start = 8.dp)) {
                        Text(host.name, color = VexaColors.Text, fontSize = 12.sp)
                        Text(
                            host.addresses.firstOrNull() ?: "",
                            color = VexaColors.Muted,
                            fontSize = 10.sp,
                            fontFamily = GeistMono,
                        )
                    }
                    Text(
                        "Olvidar",
                        color = VexaColors.Muted,
                        fontSize = 10.sp,
                        modifier = Modifier.clickable { onForget(host) },
                    )
                }
            }
            SmallAction("Emparejar otra PC", VexaColors.Text2, filled = true) { onPairAnother() }

            Spacer(Modifier.weight(1f))
            Label("Acerca de")
            Text(
                "VexaDeck ${if (version.isBlank()) "1.0.0" else version} · sin internet ni telemetría",
                color = VexaColors.Muted,
                fontSize = 10.sp,
            )
        }
    }
}

@Composable
private fun DiagnosticsSection(diagnostics: ContextDiagnostics) {
    Column(
        Modifier
            .fillMaxWidth()
            .heightIn(max = 240.dp)
            .clip(RoundedCornerShape(12.dp))
            .background(VexaColors.Surface2)
            .verticalScroll(rememberScrollState())
            .padding(10.dp),
        verticalArrangement = Arrangement.spacedBy(3.dp),
    ) {
        Label("Contexto en vivo")
        DiagRow("App", diagnostics.clientVersion.ifBlank { "—" })
        DiagRow("Core", diagnostics.serverVersion.ifBlank { "—" })
        DiagRow("Caps", if (diagnostics.caps.isEmpty()) "—" else diagnostics.caps.joinToString(","))
        DiagRow("Epoch", diagnostics.epoch.ifBlank { "—" })
        DiagRow("Último seq", diagnostics.lastSeq.toString())
        DiagRow("Dibujando", "${diagnostics.lastBoardId.ifBlank { "—" }} · ${diagnostics.lastModeId.ifBlank { "—" }}")
        DiagRow("Último context.changed", if (diagnostics.lastContextAt == 0L) "—" else clock(diagnostics.lastContextAt))
        DiagRow("Último ack", diagnostics.lastAck.ifBlank { "—" })
        Label("Últimos mensajes")
        diagnostics.messages.reversed().forEach { message ->
            DiagRow(clock(message.at), "${message.type} · ${message.result}")
        }
        if (diagnostics.messages.isEmpty()) {
            Text("Sin mensajes todavía", color = VexaColors.Muted, fontSize = 9.sp)
        }
    }
}

@Composable
private fun DiagRow(label: String, value: String) {
    Row(Modifier.fillMaxWidth()) {
        Text(label, color = VexaColors.Muted, fontSize = 9.sp, modifier = Modifier.width(120.dp))
        Text(value, color = VexaColors.Text2, fontSize = 9.sp, fontFamily = GeistMono, maxLines = 2)
    }
}

private fun clock(at: Long): String =
    java.text.SimpleDateFormat("HH:mm:ss.SSS", java.util.Locale.getDefault()).format(java.util.Date(at))

@Composable
private fun SmallAction(label: String, color: Color, filled: Boolean = false, onClick: () -> Unit) {
    Box(
        Modifier
            .clip(RoundedCornerShape(999.dp))
            .background(if (filled) Color.Transparent else VexaColors.Surface2)
            .border(1.dp, color.copy(alpha = 0.5f), RoundedCornerShape(999.dp))
            .clickable { onClick() }
            .padding(horizontal = 12.dp, vertical = 6.dp),
    ) {
        Text(label, color = color, fontSize = 11.sp)
    }
}

@Composable
private fun AlertBanner(alert: AlertEvent, modifier: Modifier = Modifier, onDismiss: () -> Unit) {
    Row(
        modifier
            .clip(RoundedCornerShape(16.dp))
            .background(VexaColors.Surface3)
            .border(1.dp, VexaColors.Danger.copy(alpha = 0.6f), RoundedCornerShape(16.dp))
            .padding(horizontal = 14.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Box(Modifier.size(7.dp).clip(CircleShape).background(VexaColors.Danger))
        Text(
            text = alert.text.ifBlank { "Alerta crítica" },
            color = VexaColors.Text,
            fontSize = 12.sp,
            maxLines = 2,
        )
        Text(
            "Entendido",
            color = VexaColors.Danger,
            fontSize = 11.sp,
            fontWeight = FontWeight.Medium,
            modifier = Modifier.clickable { onDismiss() },
        )
    }
}
