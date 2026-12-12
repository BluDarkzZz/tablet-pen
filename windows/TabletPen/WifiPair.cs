using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TabletPen;

internal sealed record WifiPair(string Serial, string Address, string TabletPin, string ProtectedKey)
{
    public static async Task Enroll(UsbSettings settings, CancellationToken ct)
    {
        var adb = new UsbAdb(UsbAdb.Find(settings.Adb));
        string serial = settings.Serial;
        if (serial.Length == 0 || await adb.UsbSerial(ct) != serial)
            throw new IOException("Connect the enrolled tablet by USB and approve this PC on the tablet.");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Tablet Pen PC", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.2") }, false));
        using var pc = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        byte[] pfx = pc.Export(X509ContentType.Pfx);
        byte[] encrypted;
        try { encrypted = ProtectedData.Protect(pfx, null, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(pfx); }
        var devices = UsbAdb.Devices(await adb.List(ct));
        var usb = devices.SingleOrDefault(d => d.Serial == serial && d.State == "device" && d.Transport.Length > 0)
            ?? throw new IOException("The enrolled USB transport disappeared.");
        string response = await adb.PairWifi(usb.Transport, Convert.ToBase64String(pc.RawData), ct);
        var (address, certBytes) = ReadPeer(response);
        using var tablet = X509CertificateLoader.LoadCertificate(certBytes);
        if (settings.Serial != serial || await adb.UsbSerial(ct) != serial)
            throw new IOException("The USB device changed during pairing. Pair again.");
        settings.Wifi = JsonSerializer.Serialize(new WifiPair(serial, address.ToString(),
            tablet.GetCertHashString(HashAlgorithmName.SHA256), Convert.ToBase64String(encrypted)));
    }

    private static (IPAddress, byte[]) ReadPeer(string response) {
        var match = Regex.Match(response, @"\bpeer=([0-9.]{7,15}),([A-Za-z0-9+/=]{64,8192})\}");
        if (!match.Success || !IPAddress.TryParse(match.Groups[1].Value, out var address) ||
            address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address))
            throw new IOException("Pairing failed. Connect the tablet to Wi-Fi and check that the current APK is running.");
        return (address, Convert.FromBase64String(match.Groups[2].Value));
    }

    internal WifiPair WithUsbAddress(string response) {
        var (address, bytes) = ReadPeer(response);
        using var cert = X509CertificateLoader.LoadCertificate(bytes);
        return TrustsTablet(cert, DateTime.Now) ? this with { Address = address.ToString() } : this;
    }

    internal static async Task RefreshAddress(UsbSettings settings, UsbAdb adb, AdbDevice usb, CancellationToken ct) {
        string saved = settings.Wifi;
        var pair = Load(settings);
        var update = pair.WithUsbAddress(await adb.WifiAddress(usb.Transport,ct));
        ct.ThrowIfCancellationRequested();
        if (pair != update && settings.Wifi == saved && settings.Serial == usb.Serial)
            settings.Wifi = JsonSerializer.Serialize(update);
    }

    public static WifiPair Load(UsbSettings settings)
    {
        var pair = JsonSerializer.Deserialize<WifiPair>(settings.Wifi);
        if (pair == null || pair.Serial != settings.Serial) throw new IOException("Pair this USB tablet for Wi-Fi first.");
        return pair;
    }

    public X509Certificate2 OpenKey()
    {
        var pfx = ProtectedData.Unprotect(Convert.FromBase64String(ProtectedKey), null, DataProtectionScope.CurrentUser);
        try { return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet); }
        finally { CryptographicOperations.ZeroMemory(pfx); }
    }

    internal bool TrustsTablet(X509Certificate? cert, DateTime now) =>
        cert is X509Certificate2 leaf && now >= leaf.NotBefore && now <= leaf.NotAfter &&
        CryptographicOperations.FixedTimeEquals(leaf.GetCertHash(HashAlgorithmName.SHA256), Convert.FromHexString(TabletPin));
}

// The Windows side dials out on Wi-Fi. USB accepts only ADB's loopback connections.
internal sealed class DrawingChannel(WifiPair? pair, X509Certificate2? pc)
{
    public async Task Run(int usbPort, Func<TcpClient, Stream, Task> serve, CancellationToken stop)
    {
        using var listener = pair == null ? new TcpListener(IPAddress.Loopback, usbPort) : null;
        if (listener != null)
        {
            listener.Server.ExclusiveAddressUse = true;
            listener.Start(1);
            Console.WriteLine($"Listening on 127.0.0.1:{usbPort}.");
        }
        string previousError = "";
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var client = listener != null ? await listener.AcceptTcpClientAsync(stop) : new TcpClient(AddressFamily.InterNetwork);
                using var abort = stop.Register(client.Dispose);
                client.NoDelay = true;
                if (pair == null) { await serve(client, client.GetStream()); continue; }

                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(4000);
                await client.ConnectAsync(IPAddress.Parse(pair.Address), usbPort + 100, limit.Token);
                using var tls = new SslStream(client.GetStream(), false);
                var options = new SslClientAuthenticationOptions {
                    TargetHost = "TabletPen", EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    AllowTlsResume = false, AllowRenegotiation = false,
                    ClientCertificates = new X509CertificateCollection { pc! },
                    LocalCertificateSelectionCallback = (_, _, _, _, _) => pc!,
                    RemoteCertificateValidationCallback = (_, cert, _, _) => pair.TrustsTablet(cert, DateTime.Now)
                };
                await tls.AuthenticateAsClientAsync(options, limit.Token);
                if (!tls.IsMutuallyAuthenticated) throw new AuthenticationException("The tablet did not authenticate the PC.");
                byte[] hello = [84, 87, 70, 73, 0, 1, 0, (byte)(usbPort == Sample.Port ? 1 : 2)];
                await tls.WriteAsync(hello, limit.Token);
                var echo = new byte[hello.Length];
                await tls.ReadExactlyAsync(echo, limit.Token);
                if (!echo.AsSpan().SequenceEqual(hello)) throw new InvalidDataException("Wrong Wi-Fi channel.");
                Console.WriteLine($"Wi-Fi {(usbPort == Sample.Port ? "pen" : "video")} authenticated ({tls.SslProtocol}).");
                previousError = "";
                try { await serve(client, tls); }
                finally { if (usbPort == Sample.Port) Console.WriteLine("Wi-Fi pen disconnected."); }
            }
            catch (Exception) when (stop.IsCancellationRequested) { break; }
            catch (Exception e)
            {
                string error = e.GetBaseException().Message;
                if (error != previousError) Console.WriteLine($"Drawing channel {usbPort}: {error}");
                previousError = error;
            }
            if (pair != null && !stop.IsCancellationRequested) await Task.Delay(450, stop);
        }
    }
}
