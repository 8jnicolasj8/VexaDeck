package app.vexadeck.android.net

import java.security.MessageDigest
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonPrimitive

/**
 * Protocol v2 primitives, byte-for-byte compatible with the Core
 * (`VexaDeck.Server/Services/ProtocolV2.cs`) and the shared vectors in
 * docs/protocol-v2-vectors.json.
 */
object V2 {

    private val BASE64URL = java.util.Base64.getUrlEncoder().withoutPadding()
    private val BASE64URL_DECODER = java.util.Base64.getUrlDecoder()

    fun b64(bytes: ByteArray): String = BASE64URL.encodeToString(bytes)

    fun fromB64(text: String): ByteArray = BASE64URL_DECODER.decode(text)

    fun randomB64(bytes: Int): String {
        val buffer = ByteArray(bytes)
        java.security.SecureRandom().nextBytes(buffer)
        return b64(buffer)
    }

    fun hmac(key: ByteArray, text: String): ByteArray {
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(key, "HmacSHA256"))
        return mac.doFinal(text.toByteArray(Charsets.UTF_8))
    }

    fun hmacB64(key: ByteArray, text: String): String = b64(hmac(key, text))

    /**
     * RFC 5869 HKDF-SHA256. .NET's HKDF.DeriveKey (used by the Core) applies
     * extract+expand with the given salt and info, which is exactly this.
     */
    fun hkdf(ikm: ByteArray, salt: ByteArray, info: String, length: Int): ByteArray {
        // Extract: PRK = HMAC-SHA256(salt, IKM).
        val prk = hmacBytes(if (salt.isEmpty()) ByteArray(32) else salt, ikm)
        val infoBytes = info.toByteArray(Charsets.UTF_8)
        val output = ByteArray(length)
        var previous = ByteArray(0)
        var offset = 0
        var counter = 1
        while (offset < length) {
            val mac = Mac.getInstance("HmacSHA256")
            mac.init(SecretKeySpec(prk, "HmacSHA256"))
            mac.update(previous)
            mac.update(infoBytes)
            mac.update(counter.toByte())
            previous = mac.doFinal()
            val take = minOf(previous.size, length - offset)
            System.arraycopy(previous, 0, output, offset, take)
            offset += take
            counter++
        }
        return output
    }

    /** HMAC over raw bytes: HKDF's extract works on the IKM as bytes, not text. */
    private fun hmacBytes(key: ByteArray, data: ByteArray): ByteArray {
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(key, "HmacSHA256"))
        return mac.doFinal(data)
    }

    fun fixedEquals(left: String, right: String): Boolean = try {
        MessageDigest.isEqual(fromB64(left), fromB64(right))
    } catch (_: IllegalArgumentException) {
        false
    }

    fun sha256(bytes: ByteArray): ByteArray = MessageDigest.getInstance("SHA-256").digest(bytes)
}

/**
 * Signed envelope for one direction of a v2 connection: a monotonic counter
 * plus a truncated HMAC. A replayed, skipped or tampered message is rejected.
 */
class SignedChannel(sessionKey: ByteArray, private val direction: String) {
    private val key = sessionKey
    private var sendCounter = 0
    private var receiveCounter = 0

    @Synchronized
    fun wrap(payload: String): String {
        val counter = ++sendCounter
        val mac = V2.b64(V2.hmac(key, "$direction|$counter|$payload").copyOf(16))
        return """{"n":$counter,"p":${JsonPrimitive(payload)},"m":"$mac"}"""
    }

    @Synchronized
    fun unwrap(envelope: JsonElement): String? {
        val obj = envelope as? JsonObject ?: return null
        val counter = (obj["n"] as? JsonPrimitive)?.int ?: return null
        val payload = (obj["p"] as? JsonPrimitive)?.content ?: return null
        val mac = (obj["m"] as? JsonPrimitive)?.content ?: return null
        if (counter != receiveCounter + 1) return null
        val expected = V2.b64(V2.hmac(key, "$direction|$counter|$payload").copyOf(16))
        if (!V2.fixedEquals(expected, mac)) return null
        receiveCounter = counter
        return payload
    }

    companion object {
        private val json = Json { ignoreUnknownKeys = true }
    }
}
