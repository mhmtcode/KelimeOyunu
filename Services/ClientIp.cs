using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.HttpOverrides;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-90: gerçek ziyaretçi adresi. İstek Cloudflare → Nginx → uygulama yolundan gelir; X-Forwarded-For'un sonunda
/// Cloudflare sunucusunun, ondan önce ziyaretçinin adresi durur. Sadece yerel Nginx'e ve Cloudflare aralıklarına
/// güvenilir: Cloudflare'i atlayıp gelen biri bu başlıkla başka bir adres gibi görünemez.
/// </summary>
public static class ClientIp
{
    /// <summary>
    /// https://www.cloudflare.com/ips (22.12.2026). Listeye yeni aralık eklenirse oradan gelenler yine tek kişi sayılır
    /// (denetim kaydında Cloudflare adresi görünür); o zaman burayı güncelle.
    /// </summary>
    private static readonly string[] CloudflareRanges =
    [
        "173.245.48.0/20", "103.21.244.0/22", "103.22.200.0/22", "103.31.4.0/22", "141.101.64.0/18", "108.162.192.0/18",
        "190.93.240.0/20", "188.114.96.0/20", "197.234.240.0/22", "198.41.128.0/17", "162.158.0.0/15", "104.16.0.0/13",
        "104.24.0.0/14", "172.64.0.0/13", "131.0.72.0/22",
        "2400:cb00::/32", "2606:4700::/32", "2803:f800::/32", "2405:b500::/32", "2405:8100::/32", "2a06:98c0::/29", "2c0f:f248::/32",
    ];

    public static void Configure(ForwardedHeadersOptions o)
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.ForwardLimit = 2;   // Nginx + Cloudflare; daha eskisi ziyaretçinin kendi yazdığı değerdir
        foreach (var range in CloudflareRanges) o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(range));
    }

    /// <summary>Sınırların anahtarı. IPv6'da bir ev ya da telefon bütün /64 bloğunu kullanabildiği için blok tek kişi sayılır.</summary>
    public static string LimitKey(HttpContext ctx)
    {
        var ip = ctx.Connection.RemoteIpAddress;
        if (ip is null) return "?";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != AddressFamily.InterNetworkV6) return ip.ToString();
        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }
}
