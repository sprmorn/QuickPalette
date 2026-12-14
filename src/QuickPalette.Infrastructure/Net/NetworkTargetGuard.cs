namespace QuickPalette.Infrastructure.Net;

using System.Net;
using System.Net.Http;
using System.Net.Sockets;

/// <summary>
/// 智能链接嗅探的网络安全边界：
///  1) 只允许 http/https、显式默认端口（80/443）、无凭据的绝对 URI；
///  2) DNS 解析出的全部地址必须是公网单播——任一私网/回环/链路本地/组播/保留地址即拒绝；
///  3) 实际连接使用同一个校验结果，DNS 结果中途变化（rebinding）也不能把连接带进内网。
/// 链接助手只做邀请页嗅探，限制到 80/443 不影响已知会议/远控/网盘场景。
/// </summary>
public static class NetworkTargetGuard
{
    public static bool TryValidateHttpUri(Uri? uri, out string reason)
    {
        reason = string.Empty;
        if (uri is null || !uri.IsAbsoluteUri)
        {
            reason = "URI 不是绝对地址";
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            reason = "仅允许 http/https";
            return false;
        }

        if (string.IsNullOrWhiteSpace(uri.Host))
        {
            reason = "缺少主机名";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            reason = "不允许在 URL 中携带凭据";
            return false;
        }

        var expectedPort = uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? 443 : 80;
        if (uri.Port != expectedPort)
        {
            reason = "仅允许默认端口 80/443";
            return false;
        }

        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var literal) && !IsPublicAddress(literal))
        {
            reason = "目标是本机/内网/保留地址";
            return false;
        }

        return true;
    }

    /// <summary>该 IP 是否为可公开路由的单播地址；任何特殊用途网段都按拒绝处理。</summary>
    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            return IsPublicAddress(address.MapToIPv4());
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = address.GetAddressBytes();
            // 仅接受 2000::/3 全球单播；::/128、::1、fc00::/7、fe80::/10、ff00::/8 等自然排除
            if ((b[0] & 0xE0) != 0x20) return false;
            // 2001:db8::/32 文档地址
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8) return false;
            // 2001:2::/48 benchmark；2001:0000::/32 Teredo；2002::/16 6to4（可嵌入内网 IPv4）
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x02 && b[4] == 0x00 && b[5] == 0x00) return false;
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x00) return false;
            if (b[0] == 0x20 && b[1] == 0x02) return false;
            // 3fff::/20 文档地址
            if (b[0] == 0x3F && b[1] == 0xFF && (b[2] & 0xF0) == 0x00) return false;
            return true;
        }

        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var v4 = address.GetAddressBytes();
        if (v4[0] == 0) return false;                                      // 0.0.0.0/8
        if (v4[0] == 10) return false;                                     // 10/8
        if (v4[0] == 100 && v4[1] is >= 64 and <= 127) return false;       // 100.64/10 CGNAT
        if (v4[0] == 127) return false;                                    // 回环
        if (v4[0] == 169 && v4[1] == 254) return false;                    // 链路本地
        if (v4[0] == 172 && v4[1] is >= 16 and <= 31) return false;        // 172.16/12
        if (v4[0] == 192 && v4[1] == 0 && v4[2] is 0 or 2) return false;   // 192.0.0/24 协议保留、192.0.2/24 文档
        if (v4[0] == 192 && v4[1] == 88 && v4[2] == 99) return false;      // 192.88.99/24 保留（6to4 中继）
        if (v4[0] == 192 && v4[1] == 168) return false;                    // 192.168/16
        if (v4[0] == 198 && v4[1] is 18 or 19) return false;               // 198.18/15 benchmark
        if (v4[0] == 198 && v4[1] == 51 && v4[2] == 100) return false;     // 198.51.100/24 文档
        if (v4[0] == 203 && v4[1] == 0 && v4[2] == 113) return false;      // 203.0.113/24 文档
        if (v4[0] >= 224) return false;                                    // 组播 224/4 + 保留 240/4 + 广播
        return true;
    }

    /// <summary>
    /// SocketsHttpHandler.ConnectCallback：解析并验证全部 A/AAAA，然后只连接已验证的公网 IP。
    /// 校验与连接使用同一批地址，避免"先校验公网 DNS、连接时换成内网地址"的 rebinding。
    /// </summary>
    public static async ValueTask<Stream> ConnectPublicAsync(
        SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;
        var port = context.DnsEndPoint.Port;
        if (port is not (80 or 443))
        {
            throw new HttpRequestException("智能链接只允许连接 80/443");
        }

        IPAddress[] addresses;
        if (IPAddress.TryParse(host.Trim('[', ']'), out var literal))
        {
            addresses = new[] { literal };
        }
        else
        {
            addresses = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
        }

        if (addresses.Length == 0)
        {
            throw new HttpRequestException("目标主机没有可用地址");
        }

        if (Array.Exists(addresses, static a => !IsPublicAddress(a)))
        {
            throw new HttpRequestException("目标解析到本机/内网/保留地址，已拒绝访问");
        }

        Exception? last = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true
            };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
            {
                socket.Dispose();
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                last = ex;
            }
        }

        throw new HttpRequestException("无法连接目标主机的任何公网地址", last);
    }
}
