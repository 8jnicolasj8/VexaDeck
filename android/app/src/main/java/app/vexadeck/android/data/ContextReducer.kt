package app.vexadeck.android.data

import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.intOrNull
import kotlinx.serialization.json.jsonPrimitive

/**
 * Applies the PC's atomic `context.changed` to the local welcome. The result is
 * one new state (board + mode together) or a reason for discarding the frame,
 * so the phone can confirm what it drew (`context.ack`) instead of dropping
 * messages silently (J10–J14).
 */
sealed interface ContextResult {
    data class Applied(val seq: Int, val epoch: String, val welcome: Welcome) : ContextResult

    /** @param reason one of the reasons sent back in `context.ack`. */
    data class Discarded(val reason: String, val seq: Int, val epoch: String) : ContextResult
}

object ContextReducer {
    const val ReasonStale = "seq viejo"
    const val ReasonUnknown = "id desconocido"
    const val ReasonParse = "error de parseo"

    /**
     * @param lastEpoch the epoch adopted from the last welcome. When the PC
     * restarts, the epoch changes and its sequences restart at 1: without this
     * reset every new frame would look older than the last one seen.
     */
    fun apply(welcome: Welcome?, data: JsonObject, lastSeq: Int, lastEpoch: String): ContextResult {
        val seq = (data["seq"] as? JsonPrimitive)?.intOrNull
            ?: return ContextResult.Discarded(ReasonParse, -1, "")
        val epoch = (data["epoch"] as? JsonPrimitive)?.contentOrNull.orEmpty()
        val boardId = data["boardId"]?.jsonPrimitive?.contentOrNull
            ?: return ContextResult.Discarded(ReasonParse, seq, epoch)
        val modeId = data["modeId"]?.jsonPrimitive?.contentOrNull
            ?: return ContextResult.Discarded(ReasonParse, seq, epoch)
        if (boardId.isBlank() || modeId.isBlank()) {
            return ContextResult.Discarded(ReasonParse, seq, epoch)
        }

        val current = welcome ?: Welcome()
        val newEpoch = epoch.isNotBlank() && lastEpoch.isNotBlank() && epoch != lastEpoch
        if (!newEpoch && seq <= lastSeq) return ContextResult.Discarded(ReasonStale, seq, epoch)

        // A context that names a board or mode missing from this phone's config
        // was ignored; the PC is asked to resend the whole config (J14).
        val config = current.config
        val unknownBoard = config.boards.isNotEmpty() && config.boards.none { it.id == boardId }
        val unknownMode = config.modes.isNotEmpty() && config.modes.none { it.id == modeId }
        if (unknownBoard || unknownMode) return ContextResult.Discarded(ReasonUnknown, seq, epoch)

        val pinned = data["pinned"]?.jsonPrimitive?.content?.toBooleanStrictOrNull() ?: false
        return ContextResult.Applied(
            seq = seq,
            epoch = epoch,
            welcome = current.copy(activeBoardId = boardId, activeModeId = modeId, pinned = pinned),
        )
    }
}
