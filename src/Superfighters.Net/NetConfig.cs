using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Superfighters.Net;

public static class NetConfig
{
    public const int DefaultGamePort = 7777;
    public const int DefaultDiscoveryPort = 7778;
    public const string ConnectionKey = "SF_REMAKE_V01";
    public const int MaxPlayers = 8;

    public sealed record NetworkEndpointHint(string AdapterName, string IpAddress, bool IsRadminVpn);

    /// <summary>
    /// Lists all active IPv4 addresses on this machine, highlighting Radmin VPN (26.x.x.x / Radmin adapter)
    /// and LAN addresses so the Host Lobby can show the exact IP to share with friends.
    /// </summary>
    public static List<NetworkEndpointHint> GetLocalIpv4Addresses()
    {
        var results = new List<NetworkEndpointHint>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                var props = ni.GetIPProperties();
                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    string ip = ua.Address.ToString();
                    if (ip.StartsWith("169.254.", StringComparison.Ordinal)) continue;

                    bool isRadmin = ni.Name.Contains("Radmin", StringComparison.OrdinalIgnoreCase) ||
                                    ni.Description.Contains("Radmin", StringComparison.OrdinalIgnoreCase) ||
                                    ip.StartsWith("26.", StringComparison.Ordinal);
                    results.Add(new NetworkEndpointHint(ni.Name, ip, isRadmin));
                }
            }
        }
        catch
        {
        }

        // Put Radmin VPN first if present, then private LAN
        return results
            .OrderByDescending(r => r.IsRadminVpn)
            .ThenBy(r => r.IpAddress, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Computes directed broadcast IPv4 addresses for every active interface (including Radmin VPN's 26.255.255.255)
    /// plus 255.255.255.255 so UDP discovery reaches friends across both LAN and Radmin VPN.
    /// </summary>
    public static List<IPAddress> GetBroadcastAddresses()
    {
        var list = new List<IPAddress> { IPAddress.Broadcast };
        var seen = new HashSet<string> { IPAddress.Broadcast.ToString() };

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    byte[] ipBytes = ua.Address.GetAddressBytes();
                    byte[]? maskBytes = ua.IPv4Mask?.GetAddressBytes();
                    if (maskBytes == null || maskBytes.Length != 4) continue;

                    byte[] bcast = new byte[4];
                    for (int i = 0; i < 4; i++)
                        bcast[i] = (byte)(ipBytes[i] | ~maskBytes[i]);

                    var addr = new IPAddress(bcast);
                    if (seen.Add(addr.ToString()))
                        list.Add(addr);
                }
            }
        }
        catch
        {
        }

        return list;
    }
}
