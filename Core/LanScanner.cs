using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace AdbToolbox.Core;

public static class LanScanner
{
    private static readonly string[] ExcludedAdapterKeywords =
    {
        "tunnel", "wintun", "tap", "tun", "meta", "clash", "mihomo",
        "sing-box", "wireguard", "tailscale", "zerotier", "vpn",
        "virtual", "vmware", "vbox", "hyper-v", "wsl", "docker",
        "bluetooth", "npcap", "loopback"
    };

    private static string? ProbeOutboundRouteIp()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("223.5.5.5", 53);
            if (socket.LocalEndPoint is IPEndPoint ep && IsPrivateLanIp(ep.Address))
                return ep.Address.ToString();
        }
        catch
        {
            // Offline or routing probe unavailable
        }
        return null;
    }

    private static List<(string Ip, string Prefix, int Score)> GetPhysicalLanCandidates()
    {
        var candidates = new List<(string Ip, string Prefix, int Score)>();
        var routeIp = ProbeOutboundRouteIp();

        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

            var nameDesc = $"{ni.Name} {ni.Description}";
            if (ExcludedAdapterKeywords.Any(k => nameDesc.Contains(k, StringComparison.OrdinalIgnoreCase)))
                continue;

            var props = ni.GetIPProperties();
            var hasPrivateGateway = props.GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivateLanIp(g.Address));

            foreach (var addr in props.UnicastAddresses)
            {
                if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                if (!IsPrivateLanIp(addr.Address)) continue;

                var ipStr = addr.Address.ToString();
                var bytes = addr.Address.GetAddressBytes();
                int score = 0;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)
                    score += 100;
                if (routeIp != null && string.Equals(ipStr, routeIp, StringComparison.Ordinal))
                    score += 80;
                if (hasPrivateGateway)
                    score += 50;
                if (bytes[0] == 192 && bytes[1] == 168)
                    score += 30;
                else if (bytes[0] == 10)
                    score += 20;
                else if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                    score += 10;

                candidates.Add((ipStr, $"{bytes[0]}.{bytes[1]}.{bytes[2]}", score));
            }
        }

        return candidates.OrderByDescending(c => c.Score).ToList();
    }

    private static bool IsPrivateLanIp(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        // RFC 1918 private ranges only (excludes 198.18.0.0/15 Fake-IP, 100.64.0.0/10, 169.254.0.0/16, 127.0.0.0/8)
        if (bytes[0] == 192 && bytes[1] == 168) return true;
        if (bytes[0] == 10) return true;
        if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return true;
        return false;
    }

    public static string GetBestLocalLanIp()
    {
        var best = GetPhysicalLanCandidates().FirstOrDefault();
        return string.IsNullOrEmpty(best.Ip) ? "127.0.0.1" : best.Ip;
    }

    public static List<string> GetLocalSubnets()
    {
        return GetPhysicalLanCandidates()
            .Select(c => c.Prefix)
            .Distinct()
            .ToList();
    }

    private static readonly byte[] AdbCnxnPacket = BuildAdbCnxnPacket();

    private static byte[] BuildAdbCnxnPacket()
    {
        // ADB protocol CNXN packet: header (24 bytes, little-endian) + payload "host::\0" (7 bytes)
        var payload = System.Text.Encoding.ASCII.GetBytes("host::\0");
        uint command = 0x4E584E43; // "CNXN"
        uint arg0 = 0x01000000;    // protocol version
        uint arg1 = 4096;          // max data
        uint dataLen = (uint)payload.Length;
        uint crc = 0;
        foreach (var b in payload) crc += b;
        uint magic = command ^ 0xFFFFFFFF;

        var packet = new byte[24 + payload.Length];
        BitConverter.GetBytes(command).CopyTo(packet, 0);
        BitConverter.GetBytes(arg0).CopyTo(packet, 4);
        BitConverter.GetBytes(arg1).CopyTo(packet, 8);
        BitConverter.GetBytes(dataLen).CopyTo(packet, 12);
        BitConverter.GetBytes(crc).CopyTo(packet, 16);
        BitConverter.GetBytes(magic).CopyTo(packet, 20);
        payload.CopyTo(packet, 24);
        return packet;
    }

    private static async Task<bool> VerifyAdbDaemonAsync(NetworkStream stream, CancellationToken ct)
    {
        try
        {
            using var ioCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            ioCts.CancelAfter(650);

            await stream.WriteAsync(AdbCnxnPacket, ioCts.Token);
            await stream.FlushAsync(ioCts.Token);

            var buf = new byte[24];
            var read = await stream.ReadAsync(buf, ioCts.Token);
            if (read < 4) return false;

            // Real Android adbd replies with either "AUTH" (awaiting key) or "CNXN" (connected)
            bool isAuth = buf[0] == (byte)'A' && buf[1] == (byte)'U' && buf[2] == (byte)'T' && buf[3] == (byte)'H';
            bool isCnxn = buf[0] == (byte)'C' && buf[1] == (byte)'N' && buf[2] == (byte)'X' && buf[3] == (byte)'N';
            return isAuth || isCnxn;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<List<string>> ScanPortAsync(
        int port = 5555,
        int timeoutMs = 400,
        IProgress<(int Done, int Total, string? Found)>? progress = null,
        CancellationToken ct = default)
    {
        var subnets = GetLocalSubnets();
        var targets = new List<string>();
        foreach (var prefix in subnets)
        {
            for (int i = 1; i <= 254; i++)
                targets.Add($"{prefix}.{i}");
        }

        var found = new List<string>();
        var foundLock = new object();
        int done = 0;
        int total = targets.Count;

        using var sem = new SemaphoreSlim(64);
        var tasks = targets.Select(async ip =>
        {
            await sem.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                using var client = new TcpClient();
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(timeoutMs);
                try
                {
                    await client.ConnectAsync(IPAddress.Parse(ip), port, cts.Token);
                    using var stream = client.GetStream();
                    var isRealAdb = await VerifyAdbDaemonAsync(stream, ct);
                    if (isRealAdb)
                    {
                        var endpoint = $"{ip}:{port}";
                        lock (foundLock)
                        {
                            found.Add(endpoint);
                        }
                        var current = Interlocked.Increment(ref done);
                        progress?.Report((current, total, endpoint));
                        return;
                    }
                }
                catch
                {
                    // Host unreachable, port closed, or not a real ADB daemon
                }
            }
            catch (OperationCanceledException)
            {
                // Cancelled by caller
            }
            finally
            {
                sem.Release();
            }

            var d = Interlocked.Increment(ref done);
            if (d % 16 == 0 || d == total)
                progress?.Report((d, total, null));
        });

        await Task.WhenAll(tasks);
        return found.OrderBy(x => x, StringComparer.Ordinal).ToList();
    }
}
