package dev.tabletusb.pen

import android.content.ContentProvider
import android.content.ContentValues
import android.content.Context
import android.database.Cursor
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.Uri
import android.os.Binder
import android.os.Bundle
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import java.io.IOException
import java.math.BigInteger
import java.net.Inet4Address
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.MessageDigest
import java.security.cert.CertificateException
import java.security.cert.CertificateFactory
import java.security.cert.X509Certificate
import java.security.spec.ECGenParameterSpec
import java.util.Date
import javax.net.ssl.KeyManagerFactory
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.net.ssl.X509TrustManager
import javax.security.auth.x500.X500Principal

private const val ALIAS = "tablet-display-tls-ec"
private fun Context.pairPrefs() = getSharedPreferences("wifi-pair-v1", Context.MODE_PRIVATE)

@Suppress("DEPRECATION")
private fun Context.wifiAddress(): Inet4Address {
    val cm = getSystemService(ConnectivityManager::class.java)
    for (network in cm.allNetworks) {
        if (cm.getNetworkCapabilities(network)?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) != true) continue
        val address = cm.getLinkProperties(network)?.linkAddresses?.map { it.address }
            ?.filterIsInstance<Inet4Address>()?.firstOrNull { !it.isLoopbackAddress && !it.isLinkLocalAddress }
        if (address != null) return address
    }
    throw IOException("Connect the tablet to a Wi-Fi network with IPv4.")
}

private fun store() = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }

// ADB's content command runs as shell. Application intents and LAN traffic cannot enroll a PC.
class WifiPairingProvider : ContentProvider() {
    override fun onCreate() = true
    @Synchronized override fun call(method: String, arg: String?, extras: Bundle?): Bundle {
        val uid = Binder.getCallingUid()
        if (uid != 2000 && uid != 0) throw SecurityException("Pairing requires an authorized ADB host.")
        val identity = Binder.clearCallingIdentity()
        try {
            val app = requireNotNull(context)
            if (method == "address") {
                require(app.pairPrefs().contains("pc")) { "Tablet is not paired." }
                val certificate = store().getCertificate(ALIAS) ?: throw IOException("Tablet identity missing.")
                return Bundle().apply { putString("peer", requireNotNull(app.wifiAddress().hostAddress) + "," +
                    Base64.encodeToString(certificate.encoded, Base64.NO_WRAP)) }
            }
            require(method == "pair" && arg != null && arg.length in 64..8192)
            val pc = CertificateFactory.getInstance("X.509")
                .generateCertificate(Base64.decode(arg, Base64.DEFAULT).inputStream()) as X509Certificate
            pc.checkValidity()
            val ip = app.wifiAddress().hostAddress
            val ks = store()
            if (!ks.containsAlias(ALIAS)) {
                val now = System.currentTimeMillis()
                val spec = KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_SIGN or KeyProperties.PURPOSE_VERIFY)
                    .setAlgorithmParameterSpec(ECGenParameterSpec("secp256r1"))
                    // Conscrypt passes a prehashed TLS transcript to NONEwithECDSA in Android Keystore.
                    .setDigests(KeyProperties.DIGEST_NONE, KeyProperties.DIGEST_SHA256,
                        KeyProperties.DIGEST_SHA384, KeyProperties.DIGEST_SHA512)
                    .setCertificateSubject(X500Principal("CN=Tablet Pen Display"))
                    .setCertificateSerialNumber(BigInteger(127, java.security.SecureRandom()))
                    .setCertificateNotBefore(Date(now - 86400000L))
                    .setCertificateNotAfter(Date(now + 10L * 365 * 86400000L)).build()
                KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore").apply {
                    initialize(spec); generateKeyPair()
                }
            }
            val tablet = Base64.encodeToString(store().getCertificate(ALIAS).encoded, Base64.NO_WRAP)
            val encoded = Base64.encodeToString(pc.encoded, Base64.NO_WRAP)
            check(app.pairPrefs().edit().putString("pc", encoded).commit()) { "Could not save pairing." }
            return Bundle().apply { putString("peer", "$ip,$tablet") }
        } finally { Binder.restoreCallingIdentity(identity) }
    }
    override fun query(uri: Uri, projection: Array<String>?, selection: String?, args: Array<String>?, order: String?): Cursor? = null
    override fun getType(uri: Uri): String? = null
    override fun insert(uri: Uri, values: ContentValues?): Uri? = null
    override fun delete(uri: Uri, selection: String?, args: Array<String>?) = 0
    override fun update(uri: Uri, values: ContentValues?, selection: String?, args: Array<String>?) = 0
}

internal class DrawingTransport(private val app: Context) {
    val paired get() = app.pairPrefs().contains("pc")
    fun forget() { app.pairPrefs().edit().remove("pc").apply() }
    private var cachedPeer = ""
    private var cachedTls: SSLContext? = null

    @Synchronized private fun contextFor(peer: String): SSLContext {
        cachedTls?.let { if (peer == cachedPeer) return it }
        val pinned = Base64.decode(peer, Base64.NO_WRAP)
        val cert = CertificateFactory.getInstance("X.509").generateCertificate(pinned.inputStream()) as X509Certificate
        val trust = object : X509TrustManager {
            override fun getAcceptedIssuers() = arrayOf(cert)
            override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) =
                throw CertificateException("This endpoint accepts only a paired client.")
            override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) {
                val leaf = chain.firstOrNull() ?: throw CertificateException("Client certificate missing.")
                leaf.checkValidity()
                if (!MessageDigest.isEqual(leaf.encoded, pinned)) throw CertificateException("Unpaired PC.")
            }
        }
        val keys = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm()).apply { init(store(), null) }
        return SSLContext.getInstance("TLS").apply {
            init(keys.keyManagers, arrayOf(trust), null)
            cachedPeer = peer
            cachedTls = this
        }
    }

    fun open(usbPort: Int, wifi: Boolean, register: (java.io.Closeable) -> Unit): Socket {
        val peer = if (wifi) app.pairPrefs().getString("pc", null) else null
        val raw = if (peer == null) Socket() else ServerSocket().use { listener ->
            register(listener)
            listener.reuseAddress = true
            listener.bind(InetSocketAddress(app.wifiAddress(), usbPort + 100), 2)
            listener.soTimeout = 1800
            listener.accept()
        }
        try {
            register(raw)
            raw.tcpNoDelay = true
            raw.soTimeout = 3000
            if (peer == null) {
                raw.connect(InetSocketAddress("127.0.0.1", usbPort), 1200)
                return raw
            }
            val tls = contextFor(peer).socketFactory.createSocket(raw, raw.inetAddress.hostAddress, raw.port, true) as SSLSocket
            tls.useClientMode = false
            tls.enabledProtocols = tls.supportedProtocols.filter { it == "TLSv1.3" || it == "TLSv1.2" }.toTypedArray()
            tls.needClientAuth = true
            tls.startHandshake()
            val channel = if (usbPort == 39871) 1 else 2
            val hello = byteArrayOf(84, 87, 70, 73, 0, 1, 0, channel.toByte())
            val remote = ByteArray(hello.size)
            java.io.DataInputStream(tls.inputStream).readFully(remote)
            if (!remote.contentEquals(hello) || app.pairPrefs().getString("pc", null) != peer)
                throw IOException("Wireless pairing or channel changed.")
            tls.outputStream.write(hello)
            return tls
        } catch (e: Exception) {
            raw.close()
            throw IOException(e.message ?: "Unable to open drawing connection.", e)
        }
    }
}
