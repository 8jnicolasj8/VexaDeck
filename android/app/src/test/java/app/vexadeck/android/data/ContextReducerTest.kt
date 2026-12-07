package app.vexadeck.android.data

import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.put
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ContextReducerTest {

    private fun frame(seq: Int, board: String, mode: String, pinned: Boolean = false) = buildJsonObject {
        put("seq", seq)
        put("boardId", board)
        put("modeId", mode)
        put("pinned", pinned)
    }

    @Test
    fun boardAndModeChangeInOneState() {
        val before = Welcome(activeBoardId = "board_normal", activeModeId = "mode_normal")

        val result = ContextReducer.apply(before, frame(1, "board_code", "mode_creation"), lastSeq = 0)

        val (seq, updated) = result!!
        assertEquals(1, seq)
        assertEquals("board_code", updated!!.activeBoardId)
        assertEquals("mode_creation", updated.activeModeId)
    }

    @Test
    fun staleSequenceIsDropped() {
        val result = ContextReducer.apply(Welcome(), frame(3, "board_game", "mode_gaming"), lastSeq = 3)
        assertNull(result)
    }

    @Test
    fun olderSequenceIsDropped() {
        val result = ContextReducer.apply(Welcome(), frame(2, "board_game", "mode_gaming"), lastSeq = 5)
        assertNull(result)
    }

    @Test
    fun pinStateTravelsWithTheContext() {
        val result = ContextReducer.apply(Welcome(), frame(4, "board_game", "mode_gaming", pinned = true), lastSeq = 0)
        assertTrue(result!!.second!!.pinned)
    }
}
