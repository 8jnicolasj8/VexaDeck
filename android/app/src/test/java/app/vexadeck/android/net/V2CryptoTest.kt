package app.vexadeck.android

import app.vexadeck.android.net.V2
import java.util.Base64
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Test

/**
 * Runs the shared protocol vectors (the same file the Core verifies with
 * `VexaDeck.exe --verify-v2`). If either side drifts, this test fails.
 */
class V2CryptoTest {

    private fun vectors() = Json.parseToJsonElement(
        javaClass.classLoader!!.getResourceAsStream("protocol-v2-vectors.json")!!.bufferedReader().readText()
    ).jsonObject

    @Test
    fun pairingKeyAndProofsMatchPublishedVectors() {
        val root = vectors()
        val expected = root["expected"]!!.jsonObject
        val pairSecret = V2.fromB64(root["pairSecret"]!!.jsonPrimitive.content)
        val serverId = root["serverId"]!!.jsonPrimitive.content
        val deviceId = root["deviceId"]!!.jsonPrimitive.content
        val nonceC = root["nonceC"]!!.jsonPrimitive.content
        val nonceS = root["nonceS"]!!.jsonPrimitive.content

        val pairProof = V2.hmacB64(pairSecret, "pair|$serverId|$deviceId|$nonceC")
        assertEquals(expected["pairProof"]!!.jsonPrimitive.content, pairProof)

        val deviceKey = V2.hkdf(
            pairSecret,
            deviceId.toByteArray(Charsets.UTF_8),
            "vexadeck-device-key|$serverId|$nonceC|$nonceS",
            32,
        )
        assertEquals(expected["deviceKey"]!!.jsonPrimitive.content, V2.b64(deviceKey))

        val authProof = V2.hmacB64(deviceKey, "auth|$serverId|$nonceS|$nonceC")
        assertEquals(expected["authProof"]!!.jsonPrimitive.content, authProof)

        val sessionKey = V2.hmac(deviceKey, "sess|$serverId|$nonceS|$nonceC")
        assertEquals(expected["sessionKey"]!!.jsonPrimitive.content, V2.b64(sessionKey))
    }

    @Test
    fun signedEnvelopesMatchPublishedVectors() {
        val root = vectors()
        val sessionKey = V2.fromB64(root["expected"]!!.jsonObject["sessionKey"]!!.jsonPrimitive.content)
        val array = root["expected"]!!.jsonObject["envelopes"] as kotlinx.serialization.json.JsonArray
        for (element in array) {
            val envelope = element.jsonObject
            val direction = envelope["direction"]!!.jsonPrimitive.content
            val counter = envelope["counter"]!!.jsonPrimitive.int
            val payload = envelope["payload"]!!.jsonPrimitive.content
            val expectedMac = envelope["mac"]!!.jsonPrimitive.content
            val mac = V2.b64(V2.hmac(sessionKey, "$direction|$counter|$payload").copyOf(16))
            assertEquals("$direction#$counter", expectedMac, mac)
        }
    }

    @Test
    fun base64UrlIsUnpadded() {
        val encoded = V2.b64(byteArrayOf(1, 2, 3, 4, 5))
        assertEquals(false, encoded.contains('='))
        assertEquals(Base64.getUrlEncoder().withoutPadding().encodeToString(byteArrayOf(1, 2, 3, 4, 5)), encoded)
    }
}
