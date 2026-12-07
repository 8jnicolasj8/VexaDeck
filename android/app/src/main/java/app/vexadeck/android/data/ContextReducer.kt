package app.vexadeck.android.data

import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonPrimitive

/**
 * Applies the PC's atomic `context.changed` to the local welcome. The result is
 * one new state (board + mode together) or null when the frame is stale, so the
 * UI never sees two separate transitions.
 */
object ContextReducer {

    /** @return new last seq and the single updated welcome, or null to ignore the frame. */
    fun apply(welcome: Welcome?, data: JsonObject, lastSeq: Int): Pair<Int, Welcome?>? {
        val seq = (data["seq"] as? JsonPrimitive)?.intOrNull ?: return null
        if (seq <= lastSeq) return null
        val boardId = data["boardId"]?.jsonPrimitive?.contentOrNull ?: return null
        val modeId = data["modeId"]?.jsonPrimitive?.contentOrNull ?: return null
        if (boardId.isBlank() || modeId.isBlank()) return null
        val pinned = data["pinned"]?.jsonPrimitive?.content?.toBooleanStrictOrNull() ?: false
        val current = welcome ?: Welcome()
        return seq to current.copy(activeBoardId = boardId, activeModeId = modeId, pinned = pinned)
    }
}
