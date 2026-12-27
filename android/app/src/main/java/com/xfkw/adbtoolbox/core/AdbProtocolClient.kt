package com.xfkw.adbtoolbox.core

import kotlinx.coroutines.*
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.io.*
import java.net.InetSocketAddress
import java.net.Socket
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicInteger

data class AdbPacket(
    val command: Int,
    val arg0: Int,
    val arg1: Int,
    val data: ByteArray
)

/**
 * Pure-Kotlin multiplexed ADB TCP protocol client.
 * Supports CNXN/AUTH (RSA-2048), concurrent shell streams, binary exec, sync push/pull, and streaming logcat.
 */
class AdbProtocolClient(private val keyManager: AdbKeyManager) {

    companion object {
        const val A_CNXN = 0x4e584e43
        const val A_AUTH = 0x48545541
        const val A_OPEN = 0x4e45504f
        const val A_OKAY = 0x59414b4f
        const val A_CLSE = 0x45534c43
        const val A_WRTE = 0x45545257

        const val AUTH_TYPE_TOKEN = 1
        const val AUTH_TYPE_SIGNATURE = 2
        const val AUTH_TYPE_RSAPUBLICKEY = 3

        const val PROTO_VERSION = 0x01000000
        const val MAX_PAYLOAD = 256 * 1024
        const val SYNC_MAX_DATA = 64 * 1024
    }

    private var socket: Socket? = null
    private var input: DataInputStream? = null
    private var output: OutputStream? = null
    private val writeMutex = Mutex()
    private val localIdGen = AtomicInteger(1)
    private val streams = ConcurrentHashMap<Int, Channel<AdbPacket>>()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private var readerJob: Job? = null

    @Volatile
    var isConnected: Boolean = false
        private set

    @Volatile
    var deviceBanner: String = ""
        private set

    @Volatile
    var maxData: Int = 4096
        private set

    suspend fun connect(
        host: String,
        port: Int = 5555,
        onStatus: ((String) -> Unit)? = null
    ) = withContext(Dispatchers.IO) {
        disconnect()
        onStatus?.invoke("正在连接 $host:$port ...")

        val sock = Socket()
        sock.tcpNoDelay = true
        sock.connect(InetSocketAddress(host, port), 5000)
        sock.soTimeout = 0

        socket = sock
        input = DataInputStream(BufferedInputStream(sock.getInputStream()))
        output = BufferedOutputStream(sock.getOutputStream())

        // Send CNXN
        sendRaw(A_CNXN, PROTO_VERSION, MAX_PAYLOAD, "host::\u0000".toByteArray(Charsets.US_ASCII))

        var sentSignature = false
        var sentPubKey = false
        val deadline = System.currentTimeMillis() + 30_000L

        sock.soTimeout = 30_000
        while (System.currentTimeMillis() < deadline) {
            val pkt = readRaw() ?: throw IOException("目标设备断开了连接")
            when (pkt.command) {
                A_AUTH -> {
                    if (pkt.arg0 != AUTH_TYPE_TOKEN) continue
                    if (!sentSignature) {
                        sentSignature = true
                        val sig = keyManager.signToken(pkt.data)
                        sendRaw(A_AUTH, AUTH_TYPE_SIGNATURE, 0, sig)
                    } else if (!sentPubKey) {
                        sentPubKey = true
                        onStatus?.invoke("请在目标设备屏幕上勾选并允许 USB 调试授权...")
                        sendRaw(A_AUTH, AUTH_TYPE_RSAPUBLICKEY, 0, keyManager.adbPublicKeyBytes)
                    } else {
                        throw IOException("设备拒绝授权，请在设备上重新允许调试")
                    }
                }
                A_CNXN -> {
                    maxData = pkt.arg1.coerceIn(4096, MAX_PAYLOAD)
                    deviceBanner = String(pkt.data, Charsets.UTF_8).trimEnd('\u0000')
                    isConnected = true
                    sock.soTimeout = 0
                    startReaderLoop()
                    return@withContext
                }
                else -> Unit
            }
        }
        disconnect()
        throw IOException("等待设备授权超时，请确认设备屏幕已点击允许")
    }

    private fun startReaderLoop() {
        readerJob = scope.launch {
            try {
                while (isActive && isConnected) {
                    val pkt = readRaw() ?: break
                    val localId = pkt.arg1
                    if (localId != 0) {
                        streams[localId]?.trySend(pkt)
                    }
                }
            } catch (_: Exception) {
                // Socket closed
            } finally {
                isConnected = false
                streams.values.forEach { it.close() }
                streams.clear()
            }
        }
    }

    fun disconnect() {
        isConnected = false
        readerJob?.cancel()
        readerJob = null
        streams.values.forEach { it.close() }
        streams.clear()
        try {
            socket?.close()
        } catch (_: Exception) {
        }
        socket = null
        input = null
        output = null
    }

    private suspend fun openStream(destination: String): Pair<Int, Int> {
        if (!isConnected) throw IOException("未连接到设备")
        val localId = localIdGen.getAndIncrement()
        val ch = Channel<AdbPacket>(Channel.UNLIMITED)
        streams[localId] = ch

        val destBytes = "$destination\u0000".toByteArray(Charsets.UTF_8)
        sendRaw(A_OPEN, localId, 0, destBytes)

        val resp = withTimeout(10_000) { ch.receive() }
        if (resp.command != A_OKAY) {
            streams.remove(localId)
            ch.close()
            throw IOException("无法打开 ADB 通道：$destination")
        }
        return localId to resp.arg0
    }

    private fun closeStreamLocal(localId: Int, remoteId: Int) {
        streams.remove(localId)?.close()
        scope.launch {
            try {
                if (isConnected) sendRaw(A_CLSE, localId, remoteId, ByteArray(0))
            } catch (_: Exception) {
            }
        }
    }

    suspend fun shell(command: String, timeoutMs: Long = 15_000L): String = withContext(Dispatchers.IO) {
        val (localId, remoteId) = openStream("shell:$command")
        val ch = streams[localId] ?: return@withContext ""
        val baos = ByteArrayOutputStream()
        try {
            withTimeout(timeoutMs) {
                for (pkt in ch) {
                    when (pkt.command) {
                        A_WRTE -> {
                            baos.write(pkt.data)
                            sendRaw(A_OKAY, localId, remoteId, ByteArray(0))
                        }
                        A_CLSE -> break
                    }
                }
            }
        } finally {
            closeStreamLocal(localId, remoteId)
        }
        baos.toString(Charsets.UTF_8.name())
    }

    suspend fun execBinary(command: String, timeoutMs: Long = 20_000L): ByteArray = withContext(Dispatchers.IO) {
        val (localId, remoteId) = openStream("exec:$command")
        val ch = streams[localId] ?: return@withContext ByteArray(0)
        val baos = ByteArrayOutputStream()
        try {
            withTimeout(timeoutMs) {
                for (pkt in ch) {
                    when (pkt.command) {
                        A_WRTE -> {
                            baos.write(pkt.data)
                            sendRaw(A_OKAY, localId, remoteId, ByteArray(0))
                        }
                        A_CLSE -> break
                    }
                }
            }
        } finally {
            closeStreamLocal(localId, remoteId)
        }
        baos.toByteArray()
    }

    suspend fun streamShellLines(
        command: String,
        onLine: (String) -> Unit
    ) = withContext(Dispatchers.IO) {
        val (localId, remoteId) = openStream("shell:$command")
        val ch = streams[localId] ?: return@withContext
        val lineBuf = StringBuilder()
        try {
            for (pkt in ch) {
                if (!currentCoroutineContext().isActive) break
                when (pkt.command) {
                    A_WRTE -> {
                        sendRaw(A_OKAY, localId, remoteId, ByteArray(0))
                        val chunk = String(pkt.data, Charsets.UTF_8)
                        lineBuf.append(chunk)
                        while (true) {
                            val nl = lineBuf.indexOf('\n')
                            if (nl < 0) break
                            val line = lineBuf.substring(0, nl).trimEnd('\r')
                            lineBuf.delete(0, nl + 1)
                            if (line.isNotEmpty()) onLine(line)
                        }
                    }
                    A_CLSE -> break
                }
            }
        } finally {
            closeStreamLocal(localId, remoteId)
        }
    }

    suspend fun syncPush(
        inputStream: InputStream,
        remotePath: String,
        totalBytes: Long = -1L,
        mode: Int = 0b110_100_100, // 0644
        onProgress: ((Int) -> Unit)? = null
    ) = withContext(Dispatchers.IO) {
        val (localId, remoteId) = openStream("sync:")
        val ch = streams[localId] ?: throw IOException("sync 通道已关闭")
        val writer = SyncWriter(localId, remoteId, ch)
        try {
            val spec = "$remotePath,$mode".toByteArray(Charsets.UTF_8)
            writer.writeFrame("SEND", spec)

            val buf = ByteArray(SYNC_MAX_DATA)
            var sent = 0L
            while (true) {
                val n = inputStream.read(buf)
                if (n <= 0) break
                writer.writeFrame("DATA", if (n == buf.size) buf else buf.copyOf(n))
                sent += n
                if (totalBytes > 0) {
                    onProgress?.invoke(((sent * 100L) / totalBytes).toInt().coerceIn(0, 100))
                }
            }

            val mtime = (System.currentTimeMillis() / 1000L).toInt()
            val doneBuf = ByteBuffer.allocate(8).order(ByteOrder.LITTLE_ENDIAN)
            doneBuf.put("DONE".toByteArray(Charsets.US_ASCII))
            doneBuf.putInt(mtime)
            writer.sendChunked(doneBuf.array())

            val status = writer.readBytes(8)
            val id = String(status, 0, 4, Charsets.US_ASCII)
            if (id != "OKAY") {
                val msgLen = ByteBuffer.wrap(status, 4, 4).order(ByteOrder.LITTLE_ENDIAN).int
                val msg = if (msgLen in 1..4096) String(writer.readBytes(msgLen), Charsets.UTF_8) else id
                throw IOException("文件推送失败：$msg")
            }
            writer.sendChunked("QUIT\u0000\u0000\u0000\u0000".toByteArray(Charsets.US_ASCII))
        } finally {
            closeStreamLocal(localId, remoteId)
        }
    }

    suspend fun syncPull(
        remotePath: String,
        outputStream: OutputStream,
        onProgress: ((Long) -> Unit)? = null
    ) = withContext(Dispatchers.IO) {
        val (localId, remoteId) = openStream("sync:")
        val ch = streams[localId] ?: throw IOException("sync 通道已关闭")
        val writer = SyncWriter(localId, remoteId, ch)
        try {
            writer.writeFrame("RECV", remotePath.toByteArray(Charsets.UTF_8))
            var received = 0L
            while (true) {
                val hdr = writer.readBytes(8)
                val id = String(hdr, 0, 4, Charsets.US_ASCII)
                val len = ByteBuffer.wrap(hdr, 4, 4).order(ByteOrder.LITTLE_ENDIAN).int
                when (id) {
                    "DATA" -> {
                        val data = writer.readBytes(len)
                        outputStream.write(data)
                        received += len
                        onProgress?.invoke(received)
                    }
                    "DONE" -> break
                    "FAIL" -> {
                        val msg = if (len in 1..4096) String(writer.readBytes(len), Charsets.UTF_8) else "未知错误"
                        throw IOException("拉取失败：$msg")
                    }
                    else -> throw IOException("未知 sync 响应：$id")
                }
            }
            writer.sendChunked("QUIT\u0000\u0000\u0000\u0000".toByteArray(Charsets.US_ASCII))
        } finally {
            closeStreamLocal(localId, remoteId)
        }
    }

    private inner class SyncWriter(
        private val localId: Int,
        private val remoteId: Int,
        private val ch: Channel<AdbPacket>
    ) {
        private val readBuf = ByteArrayOutputStream()
        private var readPos = 0
        private var currentData = ByteArray(0)

        suspend fun writeFrame(tag: String, payload: ByteArray) {
            val frame = ByteBuffer.allocate(8 + payload.size).order(ByteOrder.LITTLE_ENDIAN)
            frame.put(tag.toByteArray(Charsets.US_ASCII))
            frame.putInt(payload.size)
            frame.put(payload)
            sendChunked(frame.array())
        }

        suspend fun sendChunked(bytes: ByteArray) {
            var offset = 0
            while (offset < bytes.size) {
                val chunk = minOf(maxData, bytes.size - offset)
                val slice = bytes.copyOfRange(offset, offset + chunk)
                sendRaw(A_WRTE, localId, remoteId, slice)
                // Wait for OKAY flow control
                withTimeout(15_000) {
                    while (true) {
                        val pkt = ch.receive()
                        if (pkt.command == A_OKAY) break
                        if (pkt.command == A_CLSE) throw IOException("通道被设备关闭")
                        if (pkt.command == A_WRTE) {
                            readBuf.write(pkt.data)
                            sendRaw(A_OKAY, localId, remoteId, ByteArray(0))
                        }
                    }
                }
                offset += chunk
            }
        }

        suspend fun readBytes(count: Int): ByteArray {
            val out = ByteArray(count)
            var filled = 0
            while (filled < count) {
                if (readPos >= currentData.size) {
                    if (readBuf.size() > 0) {
                        currentData = readBuf.toByteArray()
                        readBuf.reset()
                        readPos = 0
                    } else {
                        val pkt = withTimeout(20_000) { ch.receive() }
                        when (pkt.command) {
                            A_WRTE -> {
                                sendRaw(A_OKAY, localId, remoteId, ByteArray(0))
                                currentData = pkt.data
                                readPos = 0
                            }
                            A_CLSE -> throw IOException("传输中断")
                        }
                    }
                }
                val copy = minOf(count - filled, currentData.size - readPos)
                System.arraycopy(currentData, readPos, out, filled, copy)
                readPos += copy
                filled += copy
            }
            return out
        }
    }

    private suspend fun sendRaw(command: Int, arg0: Int, arg1: Int, data: ByteArray) {
        writeMutex.withLock {
            val out = output ?: throw IOException("连接已断开")
            var sum = 0
            for (b in data) sum += (b.toInt() and 0xFF)
            val header = ByteBuffer.allocate(24).order(ByteOrder.LITTLE_ENDIAN)
            header.putInt(command)
            header.putInt(arg0)
            header.putInt(arg1)
            header.putInt(data.size)
            header.putInt(sum)
            header.putInt(command xor -1)
            out.write(header.array())
            if (data.isNotEmpty()) out.write(data)
            out.flush()
        }
    }

    private fun readRaw(): AdbPacket? {
        val inp = input ?: return null
        val hdr = ByteArray(24)
        return try {
            inp.readFully(hdr)
            val bb = ByteBuffer.wrap(hdr).order(ByteOrder.LITTLE_ENDIAN)
            val cmd = bb.int
            val arg0 = bb.int
            val arg1 = bb.int
            val dataLen = bb.int
            bb.int // crc
            bb.int // magic
            val data = if (dataLen > 0) {
                ByteArray(dataLen).also { inp.readFully(it) }
            } else {
                ByteArray(0)
            }
            AdbPacket(cmd, arg0, arg1, data)
        } catch (_: EOFException) {
            null
        }
    }
}
