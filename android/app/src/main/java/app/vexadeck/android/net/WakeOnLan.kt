package app.vexadeck.android.net

import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress

/**
 * Magic packet sender: 6 bytes of 0xFF followed by the MAC repeated 16 times,
 * broadcast on UDP 9. It only works on the same LAN as the PC (the phone must
 * be on the same WiFi), which is exactly the case the wake screen covers.
 */
object WakeOnLan {

    fun send(mac: String?, hostAddresses: List<String>): Boolean {
        val macBytes = parseMac(mac) ?: return false
        val packet = ByteArray(6 + 16 * 6)
        for (index in 0 until 6) packet[index] = 0xFF.toByte()
        for (index in 6 until packet.size) packet[index] = macBytes[(index - 6) % 6]

        val targets = buildList {
            hostAddresses.forEach { address -> broadcastFor(address)?.let { add(it) } }
            add("255.255.255.255")
        }.distinct()

        var sent = false
        targets.forEach { target ->
            runCatching {
                DatagramSocket().use { socket ->
                    socket.broadcast = true
                    socket.send(
                        DatagramPacket(packet, packet.size, InetAddress.getByName(target), 9)
                    )
                }
                sent = true
            }
        }
        return sent
    }

    fun parseMac(mac: String?): ByteArray? {
        if (mac.isNullOrBlank()) return null
        val clean = mac.replace("-", "").replace(":", "").replace(".", "").trim()
        if (clean.length != 12) return null
        return runCatching {
            ByteArray(6) { index ->
                clean.substring(index * 2, index * 2 + 2).toInt(16).toByte()
            }
        }.getOrNull()
    }

    /** 192.168.1.23 -> 192.168.1.255, without assuming a fixed netmask. */
    private fun broadcastFor(address: String): String? {
        val host = address.substringBeforeLast(':')
        val parts = host.split('.')
        if (parts.size != 4) return null
        val octets = parts.map { it.toIntOrNull() ?: return null }
        if (octets[0] == 127) return null
        return "${octets[0]}.${octets[1]}.${octets[2]}.255"
    }
}
