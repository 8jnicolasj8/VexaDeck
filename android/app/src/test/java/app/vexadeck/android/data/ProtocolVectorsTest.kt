package app.vexadeck.android.data

import java.io.File
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * J11: the app must parse the exact JSON the server writes. These files are
 * also asserted by the C# tests, so a rename on one side fails both.
 */
class ProtocolVectorsTest {

    private fun vector(name: String): JsonObject {
        val candidates = listOf(
            File("../../protocol/vectors/$name"),
            File("../protocol/vectors/$name"),
            File("protocol/vectors/$name"),
        )
        val file = candidates.firstOrNull { it.exists() }
        assertNotNull("no encontré $name en ${candidates.joinToString()}", file)
        return ProtocolJson.parseToJsonElement(file!!.readText()).jsonObject
    }

    @Test
    fun contextChangedVectorParsesWithTheRealDeserializer() {
        val data = vector("context.changed.json")["d"]!!.jsonObject
        val state = ProtocolJson.decodeFromJsonElement(ContextState.serializer(), data)

        assertEquals(42, state.seq)
        assertEquals("vscode", state.boardId)
        assertEquals("mode_creation", state.modeId)
        assertEquals("code.exe", state.process)
        assertEquals("app", state.reason)
        assertFalse(state.pinned)
        assertEquals("e1a2b3c4", state.epoch)
    }

    @Test
    fun welcomeVectorCarriesTheEpochAndTheContext() {
        val data = vector("welcome.json")["d"]!!.jsonObject
        val welcome = ProtocolJson.decodeFromJsonElement(Welcome.serializer(), data)

        assertEquals("2.0.0", welcome.serverVersion)
        assertEquals("e1a2b3c4", welcome.epoch)
        val context = welcome.context
        assertNotNull(context)
        assertEquals(41, context!!.seq)
        assertEquals("vscode", context.boardId)
        assertEquals("e1a2b3c4", context.epoch)
    }

    @Test
    fun contextAckVectorDeserializes() {
        val data = vector("context.ack.json")["d"]!!.jsonObject
        val ack = ProtocolJson.decodeFromJsonElement(ContextAck.serializer(), data)

        assertEquals(42, ack.seq)
        assertEquals("e1a2b3c4", ack.epoch)
        assertTrue(ack.applied)
        assertEquals("vscode", ack.boardId)
    }

    @Test
    fun reducerAcceptsTheVectorFrameOnAFreshSession() {
        val data = vector("context.changed.json")["d"]!!.jsonObject
        val config = AppConfig(
            defaultBoardId = "vscode",
            boards = listOf(Board("vscode")),
            modes = listOf(Mode("mode_creation", "Creación")),
        )

        val result = ContextReducer.apply(Welcome(config = config), data, lastSeq = -1, lastEpoch = "")

        assertTrue(result is ContextResult.Applied)
        assertEquals("vscode", (result as ContextResult.Applied).welcome.activeBoardId)
    }
}
