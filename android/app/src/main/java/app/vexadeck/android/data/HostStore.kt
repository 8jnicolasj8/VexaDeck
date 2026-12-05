package app.vexadeck.android.data

import android.content.Context
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import java.nio.charset.StandardCharsets
import java.security.KeyStore
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import kotlinx.coroutines.flow.first
import kotlinx.serialization.Serializable

private val Context.dataStore by preferencesDataStore(name = "vexadeck")

/** One paired PC as the app remembers it. */
@Serializable
data class PairedHost(
    val deviceId: String,
    val serverId: String,
    val name: String,
    val color: String = "#FF7A3D",
    val addresses: List<String>,
    val port: Int = 47801,
    val mac: String? = null,
    /** deviceKey wrapped by the Android Keystore (base64 iv + ciphertext). */
    val protectedKey: String,
    val lastUsed: Long = 0,
)

/**
 * Device keys are wrapped with an AES-GCM key that lives in the Android
 * Keystore and never leaves it. A stolen DataStore file is useless without the
 * hardware-backed key.
 */
object KeyVault {
    private const val ALIAS = "vexadeck_device_key"
    private const val TRANSFORMATION = "AES/GCM/NoPadding"

    private fun key(): SecretKey {
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        val existing = store.getEntry(ALIAS, null) as? KeyStore.SecretKeyEntry
        if (existing != null) return existing.secretKey
        val generator = KeyGenerator.getInstance("AES", "AndroidKeyStore")
        generator.init(
            android.security.keystore.KeyGenParameterSpec.Builder(
                ALIAS,
                android.security.keystore.KeyProperties.PURPOSE_ENCRYPT or
                    android.security.keystore.KeyProperties.PURPOSE_DECRYPT
            )
                .setBlockModes(android.security.keystore.KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(android.security.keystore.KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256)
                .build()
        )
        return generator.generateKey()
    }

    fun wrap(plain: ByteArray): String {
        val cipher = Cipher.getInstance(TRANSFORMATION)
        cipher.init(Cipher.ENCRYPT_MODE, key())
        val iv = cipher.iv
        val encrypted = cipher.doFinal(plain)
        val buffer = ByteArray(iv.size + encrypted.size)
        System.arraycopy(iv, 0, buffer, 0, iv.size)
        System.arraycopy(encrypted, 0, buffer, iv.size, encrypted.size)
        return Base64.getEncoder().encodeToString(buffer)
    }

    fun unwrap(wrapped: String): ByteArray {
        val buffer = Base64.getDecoder().decode(wrapped)
        val iv = buffer.copyOfRange(0, 12)
        val ciphertext = buffer.copyOfRange(12, buffer.size)
        val cipher = Cipher.getInstance(TRANSFORMATION)
        cipher.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, iv))
        return cipher.doFinal(ciphertext)
    }

    fun wrapText(text: String): String = wrap(text.toByteArray(StandardCharsets.UTF_8))

    fun unwrapText(wrapped: String): String = String(unwrap(wrapped), StandardCharsets.UTF_8)
}

/**
 * Persists the paired PCs and the generated deviceId. Everything but the
 * wrapped device keys is plain JSON: there are no secrets in it.
 */
class HostStore(private val context: Context) {

    private val hostsKey = stringPreferencesKey("hosts")
    private val deviceIdKey = stringPreferencesKey("device_id")
    private val activeKey = stringPreferencesKey("active_host")

    suspend fun deviceId(): String {
        val prefs = context.dataStore.data.first()
        prefs[deviceIdKey]?.let { return it }
        val generated = "dev_" + java.util.UUID.randomUUID().toString().replace("-", "").take(12)
        context.dataStore.edit { it[deviceIdKey] = generated }
        return generated
    }

    suspend fun hosts(): List<PairedHost> {
        val raw = context.dataStore.data.first()[hostsKey] ?: return emptyList()
        return runCatching {
            ProtocolJson.decodeFromString<List<PairedHost>>(raw)
        }.getOrDefault(emptyList())
    }

    suspend fun save(host: PairedHost) {
        context.dataStore.edit { prefs ->
            val current = prefs[hostsKey]?.let {
                runCatching { ProtocolJson.decodeFromString<List<PairedHost>>(it) }.getOrDefault(emptyList())
            } ?: emptyList()
            val next = (current.filterNot { it.serverId == host.serverId } + host)
                .sortedByDescending { it.lastUsed }
            prefs[hostsKey] = ProtocolJson.encodeToString(next)
            prefs[activeKey] = host.serverId
        }
    }

    suspend fun remove(serverId: String) {
        context.dataStore.edit { prefs ->
            val current = prefs[hostsKey]?.let {
                runCatching { ProtocolJson.decodeFromString<List<PairedHost>>(it) }.getOrDefault(emptyList())
            } ?: emptyList()
            val next = current.filterNot { it.serverId == serverId }
            prefs[hostsKey] = ProtocolJson.encodeToString(next)
            if (prefs[activeKey] == serverId) prefs.remove(activeKey)
        }
    }

    suspend fun active(): PairedHost? {
        val prefs = context.dataStore.data.first()
        val id = prefs[activeKey] ?: return null
        val list = hosts()
        return list.firstOrNull { it.serverId == id } ?: list.firstOrNull()
    }

    suspend fun markActive(serverId: String) {
        context.dataStore.edit { it[activeKey] = serverId }
    }
}
