package app.vexadeck.android.data

import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class ContextReducerTest {

    private fun frame(seq: Int, board: String, mode: String, pinned: Boolean = false, epoch: String = "e1") =
        buildJsonObject {
            put("seq", seq)
            put("boardId", board)
            put("modeId", mode)
            put("pinned", pinned)
            put("epoch", epoch)
        }

    private fun config() = AppConfig(
        defaultBoardId = "board_normal",
        defaultModeId = "mode_normal",
        boards = listOf(Board("board_normal"), Board("board_code")),
        modes = listOf(Mode("mode_normal", "Normal"), Mode("mode_creation", "Creación")),
    )

    private fun welcome() = Welcome(
        config = config(),
        activeBoardId = "board_normal",
        activeModeId = "mode_normal",
    )

    @Test
    fun boardAndModeChangeInOneState() {
        val result = ContextReducer.apply(welcome(), frame(1, "board_code", "mode_creation"), lastSeq = 0, lastEpoch = "e1")

        assertTrue(result is ContextResult.Applied)
        val applied = result as ContextResult.Applied
        assertEquals(1, applied.seq)
        assertEquals("board_code", applied.welcome.activeBoardId)
        assertEquals("mode_creation", applied.welcome.activeModeId)
    }

    @Test
    fun staleSequenceIsDroppedWithAReason() {
        val result = ContextReducer.apply(welcome(), frame(3, "board_code", "mode_creation"), lastSeq = 3, lastEpoch = "e1")

        assertEquals(ContextResult.Discarded(ContextReducer.ReasonStale, 3, "e1"), result)
    }

    @Test
    fun olderSequenceIsDropped() {
        val result = ContextReducer.apply(welcome(), frame(2, "board_code", "mode_creation"), lastSeq = 5, lastEpoch = "e1")

        assertTrue(result is ContextResult.Discarded)
        assertEquals(ContextReducer.ReasonStale, (result as ContextResult.Discarded).reason)
    }

    @Test
    fun newEpochAcceptsALowerSequence() {
        // J10: the Core restarted, so seq 1 is newer than the old session's seq 9.
        val result = ContextReducer.apply(welcome(), frame(1, "board_code", "mode_creation", epoch = "e2"), lastSeq = 9, lastEpoch = "e1")

        assertTrue(result is ContextResult.Applied)
        assertEquals("e2", (result as ContextResult.Applied).epoch)
    }

    @Test
    fun unknownBoardIsDiscardedAndAsksForResync() {
        val result = ContextReducer.apply(welcome(), frame(2, "board_missing", "mode_normal"), lastSeq = 1, lastEpoch = "e1")

        assertEquals(ContextResult.Discarded(ContextReducer.ReasonUnknown, 2, "e1"), result)
    }

    @Test
    fun unknownModeIsDiscarded() {
        val result = ContextReducer.apply(welcome(), frame(2, "board_code", "mode_missing"), lastSeq = 1, lastEpoch = "e1")

        assertTrue(result is ContextResult.Discarded)
        assertEquals(ContextReducer.ReasonUnknown, (result as ContextResult.Discarded).reason)
    }

    @Test
    fun frameWithoutIdsIsAParseError() {
        val data = buildJsonObject { put("seq", 4) }
        val result = ContextReducer.apply(welcome(), data, lastSeq = 0, lastEpoch = "e1")

        assertTrue(result is ContextResult.Discarded)
        assertEquals(ContextReducer.ReasonParse, (result as ContextResult.Discarded).reason)
    }

    @Test
    fun pinStateTravelsWithTheContext() {
        val result = ContextReducer.apply(welcome(), frame(4, "board_code", "mode_creation", pinned = true), lastSeq = 0, lastEpoch = "e1")

        assertTrue(result is ContextResult.Applied)
        assertTrue((result as ContextResult.Applied).welcome.pinned)
    }
}
