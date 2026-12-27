package com.xfkw.adbtoolbox.core

import android.content.Context
import android.util.Base64
import java.io.File
import java.math.BigInteger
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.security.KeyFactory
import java.security.KeyPair
import java.security.KeyPairGenerator
import java.security.interfaces.RSAPublicKey
import java.security.spec.PKCS8EncodedKeySpec
import java.security.spec.X509EncodedKeySpec
import javax.crypto.Cipher

/**
 * Generates, persists, and formats an RSA-2048 keypair compatible with Android's adbd AUTH protocol.
 */
class AdbKeyManager(context: Context) {

    private val privFile = File(context.filesDir, "adbkey.pk8")
    private val pubFile = File(context.filesDir, "adbkey.x509")
    private val keyPair: KeyPair by lazy { loadOrGenerateKeyPair() }

    val adbPublicKeyBytes: ByteArray by lazy { encodeAdbPublicKey(keyPair.public as RSAPublicKey) }

    // PKCS#1 v1.5 DigestInfo prefix for SHA-1 (RFC 3447)
    private val sha1DigestInfoPrefix = byteArrayOf(
        0x30, 0x21, 0x30, 0x09, 0x06, 0x05, 0x2b, 0x0e,
        0x03, 0x02, 0x1a, 0x05, 0x00, 0x04, 0x14
    )

    // Pre-formatted 256-byte padded input block + raw RSA signing
    fun signToken(token: ByteArray): ByteArray {
        val digestInfo = ByteArray(sha1DigestInfoPrefix.size + token.size)
        System.arraycopy(sha1DigestInfoPrefix, 0, digestInfo, 0, sha1DigestInfoPrefix.size)
        System.arraycopy(token, 0, digestInfo, sha1DigestInfoPrefix.size, token.size)

        val block = ByteArray(256)
        block[0] = 0x00
        block[1] = 0x01
        val padEnd = block.size - digestInfo.size - 1
        for (i in 2 until padEnd) block[i] = 0xFF.toByte()
        block[padEnd] = 0x00
        System.arraycopy(digestInfo, 0, block, padEnd + 1, digestInfo.size)

        val cipher = Cipher.getInstance("RSA/ECB/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, keyPair.private)
        return cipher.doFinal(block)
    }

    private fun loadOrGenerateKeyPair(): KeyPair {
        if (privFile.exists() && pubFile.exists()) {
            try {
                val kf = KeyFactory.getInstance("RSA")
                val priv = kf.generatePrivate(PKCS8EncodedKeySpec(privFile.readBytes()))
                val pub = kf.generatePublic(X509EncodedKeySpec(pubFile.readBytes()))
                return KeyPair(pub, priv)
            } catch (_: Exception) {
                // Regenerate on corruption
            }
        }
        val kpg = KeyPairGenerator.getInstance("RSA")
        kpg.initialize(2048)
        val kp = kpg.generateKeyPair()
        privFile.writeBytes(kp.private.encoded)
        pubFile.writeBytes(kp.public.encoded)
        return kp
    }

    /**
     * Encodes RSA-2048 public key into Android's 524-byte RSAPublicKey struct,
     * Base64-encoded and suffixed with " adbtoolbox@android\0".
     */
    private fun encodeAdbPublicKey(pubKey: RSAPublicKey): ByteArray {
        val n = pubKey.modulus
        val r32 = BigInteger.ONE.shiftLeft(32)
        val n0inv = n.mod(r32).modInverse(r32).negate().and(BigInteger.valueOf(0xFFFFFFFFL))
        val rr = BigInteger.ONE.shiftLeft(2048 * 2).mod(n)

        val buf = ByteBuffer.allocate(524).order(ByteOrder.LITTLE_ENDIAN)
        buf.putInt(64) // len in uint32 words (2048 / 32)
        buf.putInt(n0inv.toInt())

        val nBytes = toLittleEndianWords(n, 64)
        buf.put(nBytes)

        val rrBytes = toLittleEndianWords(rr, 64)
        buf.put(rrBytes)

        buf.putInt(pubKey.publicExponent.toInt())

        val base64 = Base64.encodeToString(buf.array(), Base64.NO_WRAP)
        return "$base64 adbtoolbox@android\u0000".toByteArray(Charsets.US_ASCII)
    }

    private fun toLittleEndianWords(value: BigInteger, words: Int): ByteArray {
        val out = ByteArray(words * 4)
        val bigEndian = value.toByteArray()
        // Copy from LSB to MSB directly into little-endian buffer
        var srcIdx = bigEndian.size - 1
        var dstIdx = 0
        while (srcIdx >= 0 && dstIdx < out.size) {
            out[dstIdx++] = bigEndian[srcIdx--]
        }
        return out
    }
}
