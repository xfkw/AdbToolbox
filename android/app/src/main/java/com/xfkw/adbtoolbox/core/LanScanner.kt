package com.xfkw.adbtoolbox.core

import kotlinx.coroutines.*
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import java.net.Inet4Address
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.Socket
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.Collections

/**
 * Finds real local RFC 1918 Wi-Fi IPv4 address and scans /24 subnets with real ADB CNXN handshake verification.
 */
object LanScanner {

    private val excludedKeywords = listOf(
        "tun", "tap", "ppp", "vpn", "clash", "meta", "mihomo",
        "wireguard", "tailscale", "zerotier", "rmnet", "ccmni", "dummy", "p2p"
    )

    private val cnxnPacket: ByteArray by lazy {
        val payload = "host::\u0000".toByteArray(Charsets.US_ASCII)
        val cmd = 0x4e584e43 // "CNXN"
        val crc = payload.sumOf { it.toInt() and 0xFF }
        ByteBuffer.allocate(24 + payload.size).order(ByteOrder.LITTLE_ENDIAN).apply {
            putInt(cmd)
            putInt(0x01000000)
            putInt(4096)
            putInt(payload.size)
            putInt(crc)
            putInt(cmd xor -1)
            put(payload)
        }.array()
    }

    fun getBestLocalLanIp(): String {
        val candidates = mutableListOf<Pair<String, Int>>()
        try {
            val ifaces = Collections.list(NetworkInterface.getNetworkInterfaces())
            for (ni in ifaces) {
                if (!ni.isUp || ni.isLoopback) continue
                val name = ni.name.lowercase()
                if (excludedKeywords.any { name.contains(it) }) continue
                for (addr in Collections.list(ni.inetAddresses)) {
                    if (addr !is Inet4Address || addr.isLoopbackAddress) continue
                    val ip = addr.hostAddress ?: continue
                    val b = addr.address
                    val b0 = b[0].toInt() and 0xFF
                    val b1 = b[1].toInt() and 0xFF
                    val isPrivate = (b0 == 192 && b1 == 168) || b0 == 10 || (b0 == 172 && b1 in 16..31)
                    if (!isPrivate) continue
                    var score = 0
                    if (name.startsWith("wlan") || name.startsWith("eth")) score += 100
                    if (b0 == 192 && b1 == 168) score += 30
                    candidates += ip to score
                }
            }
        } catch (_: Exception) {
        }
        return candidates.maxByOrNull { it.second }?.first ?: "127.0.0.1"
    }

    suspend fun scanAdbDevices(
        port: Int = 5555,
        onProgress: (done: Int, total: Int, found: String?) -> Unit
    ): List<String> = withContext(Dispatchers.IO) {
        val myIp = getBestLocalLanIp()
        if (myIp == "127.0.0.1") return@withContext emptyList()
        val prefix = myIp.substringBeforeLast('.')
        val targets = (1..254).map { "$prefix.$it" }

        val found = Collections.synchronizedList(mutableListOf<String>())
        val sem = Semaphore(48)
        var done = 0

        targets.map { ip ->
            async {
                sem.withPermit {
                    var hit: String? = null
                    try {
                        Socket().use { sock ->
                            sock.connect(InetSocketAddress(ip, port), 350)
                            sock.soTimeout = 650
                            val out = sock.getOutputStream()
                            out.write(cnxnPacket)
                            out.flush()
                            val buf = ByteArray(24)
                            val read = sock.getInputStream().read(buf)
                            if (read >= 4) {
                                val tag = String(buf, 0, 4, Charsets.US_ASCII)
                                if (tag == "AUTH" || tag == "CNXN") {
                                    hit = "$ip:$port"
                                    found += hit!!
                                }
                            }
                        }
                    } catch (_: Exception) {
                    }
                    val cur = synchronized(found) { ++done }
                    if (hit != null || cur % 16 == 0 || cur == targets.size) {
                        onProgress(cur, targets.size, hit)
                    }
                }
            }
        }.awaitAll()

        found.sorted()
    }
}
