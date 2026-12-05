package app.vexadeck.android.ui

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.pager.VerticalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import kotlinx.coroutines.launch
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.vexadeck.android.data.Board
import app.vexadeck.android.data.DeckButton
import app.vexadeck.android.data.DeckPage
import app.vexadeck.android.data.ProtocolJson
import app.vexadeck.android.ui.components.Keycap
import app.vexadeck.android.ui.theme.GeistMono
import app.vexadeck.android.ui.theme.LocalAccent
import app.vexadeck.android.ui.theme.VexaColors
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.booleanOrNull
import kotlinx.serialization.json.contentOrNull

@Composable
fun DeckScreen(
    board: Board?,
    states: Map<String, JsonElement>,
    online: Boolean,
    pinned: Boolean,
    onAction: (buttonId: String, value: JsonElement?) -> Unit,
    onFolder: () -> Unit,
    modifier: Modifier = Modifier,
) {
    if (board == null || board.pages.isEmpty()) {
        EmptyDeck(modifier)
        return
    }

    val pagerState = rememberPagerState(
        initialPage = 0,
        pageCount = { board.pages.size },
    )
    val scope = rememberCoroutineScope()
    LaunchedEffect(board.id) {
        if (pagerState.currentPage != 0) {
            pagerState.scrollToPage(0)
        }
    }
    val accent = LocalAccent.current

    BackHandler(enabled = pagerState.currentPage > 0) {
        scope.launch { pagerState.animateScrollToPage(0) }
    }

    Box(modifier.fillMaxSize()) {
        Column(Modifier.fillMaxSize().padding(horizontal = 16.dp, vertical = 6.dp)) {
            Row(
                Modifier.fillMaxWidth(),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.SpaceBetween,
            ) {
                Text(
                    text = board.name.uppercase(),
                    color = VexaColors.Muted,
                    fontSize = 10.sp,
                    letterSpacing = 1.sp,
                    fontWeight = FontWeight.Medium,
                )
                Row(verticalAlignment = Alignment.CenterVertically) {
                    if (pagerState.currentPage > 0) {
                        Box(
                            Modifier
                                .clip(RoundedCornerShape(999.dp))
                                .border(1.dp, VexaColors.Hairline, RoundedCornerShape(999.dp))
                                .pointerInput(Unit) {
                                    detectTapGestures {
                                        scope.launch { pagerState.animateScrollToPage(0) }
                                    }
                                }
                                .padding(horizontal = 10.dp, vertical = 3.dp)
                        ) {
                            Text("Volver", color = VexaColors.Text2, fontSize = 11.sp)
                        }
                    }
                    Box(
                        Modifier
                            .padding(start = 8.dp)
                            .clip(RoundedCornerShape(999.dp))
                            .border(1.dp, if (pinned) accent.copy(alpha = 0.8f) else VexaColors.Hairline, RoundedCornerShape(999.dp))
                            .padding(horizontal = 8.dp, vertical = 3.dp)
                    ) {
                        Text(
                            text = if (pinned) "FIJADA" else "AUTO",
                            color = if (pinned) accent else VexaColors.Muted,
                            fontSize = 9.sp,
                            letterSpacing = 0.8.sp,
                            fontFamily = GeistMono,
                        )
                    }
                }
            }

            VerticalPager(
                state = pagerState,
                modifier = Modifier.fillMaxSize(),
                beyondViewportPageCount = 1,
            ) { pageIndex ->
                val page = board.pages[pageIndex]
                ButtonGrid(
                    page = page,
                    board = board,
                    states = states,
                    online = online,
                    onAction = onAction,
                    onOpenFolder = { folderId ->
                        val targetIdx = if (folderId != null) {
                            board.pages.indexOfFirst { it.id == folderId }
                        } else {
                            board.pages.indexOfFirst { it.id != page.id }
                        }
                        if (targetIdx >= 0) {
                            scope.launch { pagerState.animateScrollToPage(targetIdx) }
                            onFolder()
                        }
                    },
                    modifier = Modifier.fillMaxSize(),
                )
            }
        }

        if (board.pages.size > 1) {
            Column(
                Modifier
                    .align(Alignment.CenterEnd)
                    .padding(end = 6.dp),
                verticalArrangement = Arrangement.spacedBy(4.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
            ) {
                board.pages.forEachIndexed { index, _ ->
                    val isSelected = index == pagerState.currentPage
                    Box(
                        Modifier
                            .size(if (isSelected) 6.dp else 4.dp)
                            .clip(CircleShape)
                            .background(if (isSelected) accent else VexaColors.Surface3)
                            .pointerInput(index) {
                                detectTapGestures {
                                    scope.launch { pagerState.animateScrollToPage(index) }
                                }
                            }
                    )
                }
            }
        }
    }
}

@Composable
private fun ButtonGrid(
    page: DeckPage,
    board: Board,
    states: Map<String, JsonElement>,
    online: Boolean,
    onAction: (String, JsonElement?) -> Unit,
    onOpenFolder: (String?) -> Unit,
    modifier: Modifier = Modifier,
) {
    val cols = board.grid.cols.coerceIn(1, 12)
    val rows = board.grid.rows.coerceIn(1, 8)
    val gap = 8.dp

    BoxWithConstraints(modifier.padding(top = 6.dp, bottom = 4.dp)) {
        val cellWidth = (maxWidth - gap * (cols - 1)) / cols
        val cellHeight = (maxHeight - gap * (rows - 1)) / rows
        val compact = cellWidth < 74.dp

        page.buttons.forEach { button ->
            val col = button.pos.col.coerceIn(0, cols - 1)
            val row = button.pos.row.coerceIn(0, rows - 1)
            val spanCols = button.pos.colSpan.coerceIn(1, cols - col)
            val spanRows = button.pos.rowSpan.coerceIn(1, rows - row)
            val width = cellWidth * spanCols + gap * (spanCols - 1)
            val height = cellHeight * spanRows + gap * (spanRows - 1)
            val modifier = Modifier
                .offset(x = cellWidth * col + gap * col, y = cellHeight * row + gap * row)
                .size(width, height)

            when (button.type) {
                "slider" -> SliderKey(
                    button = button,
                    modifier = modifier,
                    value = states[button.stateBinding ?: ""]?.let {
                        (it as? JsonPrimitive)?.contentOrNull?.toFloatOrNull()
                    },
                    enabled = online,
                    onValue = { onAction(button.id, JsonPrimitive(it)) },
                )

                "folder" -> Keycap(
                    label = button.label,
                    icon = button.icon.value,
                    iconKind = button.icon.kind,
                    modifier = modifier,
                    active = false,
                    compact = compact,
                    onTap = { onOpenFolder(button.folderPageId) },
                )

                "toggle" -> {
                    val active = states[button.stateBinding ?: ""]?.let {
                        (it as? JsonPrimitive)?.booleanOrNull
                            ?: (it as? JsonPrimitive)?.contentOrNull?.equals("true", true)
                    } ?: false
                    Keycap(
                        label = button.label,
                        icon = button.icon.value,
                        iconKind = button.icon.kind,
                        modifier = modifier,
                        active = active,
                        compact = compact,
                        onTap = { if (online) onAction(button.id, JsonPrimitive(!active)) },
                    )
                }

                else -> Keycap(
                    label = button.label,
                    icon = button.icon.value,
                    iconKind = button.icon.kind,
                    modifier = modifier,
                    compact = compact,
                    onTap = { if (online) onAction(button.id, null) },
                )
            }
        }
    }
}

/**
 * Vertical fader only (blueprint 5.4): 1×2 or 1×3 cells, drag anywhere in the
 * key. The value is optimistic while dragging and the PC confirms it with a
 * `state.update`, so the thumb never jumps back mid-gesture.
 */
@Composable
private fun SliderKey(
    button: DeckButton,
    modifier: Modifier,
    value: Float?,
    enabled: Boolean,
    onValue: (Int) -> Unit,
) {
    var dragging by remember { mutableStateOf(false) }
    var local by remember(button.id) { mutableFloatStateOf(value ?: 50f) }
    LaunchedEffect(value) { if (!dragging && value != null) local = value }
    var lastSent by remember { mutableStateOf(0L) }
    val accent = LocalAccent.current

    Box(
        modifier = modifier
            .clip(RoundedCornerShape(20.dp))
            .background(VexaColors.Surface2)
            .border(1.dp, VexaColors.Hairline, RoundedCornerShape(20.dp))
            .pointerInput(button.id, enabled) {
                if (!enabled) return@pointerInput
                detectDragGestures(
                    onDragStart = { offset ->
                        dragging = true
                        local = (100f * (1f - offset.y / size.height)).coerceIn(0f, 100f)
                    },
                    onDragEnd = {
                        dragging = false
                        onValue(local.toInt())
                    },
                    onDragCancel = { dragging = false },
                    onDrag = { change, _ ->
                        change.consume()
                        local = (100f * (1f - change.position.y / size.height)).coerceIn(0f, 100f)
                        val now = System.currentTimeMillis()
                        if (now - lastSent > 120) {
                            lastSent = now
                            onValue(local.toInt())
                        }
                    },
                )
            }
            .pointerInput(button.id, enabled) {
                if (!enabled) return@pointerInput
                detectTapGestures { offset ->
                    val next = (100f * (1f - offset.y / size.height)).coerceIn(0f, 100f)
                    local = next
                    onValue(next.toInt())
                }
            },
        contentAlignment = Alignment.Center,
    ) {
        Box(
            Modifier
                .fillMaxHeight()
                .width(4.dp)
                .clip(RoundedCornerShape(2.dp))
                .background(VexaColors.Surface3)
        )
        Box(
            Modifier
                .align(Alignment.BottomCenter)
                .fillMaxHeight(local / 100f)
                .width(4.dp)
                .background(Brush.verticalGradient(listOf(accent, accent.copy(alpha = 0.7f))))
        )
        Column(
            Modifier
                .align(Alignment.TopCenter)
                .padding(top = 8.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Text(
                text = button.label.uppercase(),
                color = VexaColors.Muted,
                fontSize = 8.sp,
                maxLines = 1,
                letterSpacing = 0.6.sp,
            )
            Text(
                text = "${local.toInt()}",
                color = accent,
                fontSize = 12.sp,
                fontFamily = GeistMono,
                modifier = Modifier.padding(top = 2.dp),
            )
        }
    }
}

@Composable
private fun EmptyDeck(modifier: Modifier = Modifier) {
    Column(
        modifier.fillMaxSize(),
        verticalArrangement = Arrangement.Center,
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Text(
            text = "Sin botonera",
            color = VexaColors.Text2,
            fontSize = 16.sp,
            fontWeight = FontWeight.SemiBold,
        )
        Text(
            text = "Creá una botonera desde VexaDeck Studio.",
            color = VexaColors.Muted,
            fontSize = 12.sp,
            textAlign = TextAlign.Center,
            modifier = Modifier.padding(top = 6.dp),
        )
    }
}

@Suppress("unused")
private fun parseButtons(json: String): List<DeckButton> =
    runCatching { ProtocolJson.decodeFromString<List<DeckButton>>(json) }.getOrDefault(emptyList())
