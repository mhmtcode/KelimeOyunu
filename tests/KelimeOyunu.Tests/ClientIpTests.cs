using System.Net;
using KelimeOyunu.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace KelimeOyunu.Tests;

/// <summary>KEL-90: Cloudflare ve Nginx arkasında gerçek ziyaretçi adresi.</summary>
[Collection("app")]
public class ClientIpTests(TestApp app)
{
    [Theory]
    [InlineData("127.0.0.1", "91.10.20.30, 162.158.90.1", "91.10.20.30")]                  // normal yol
    [InlineData("127.0.0.1", "1.2.3.4, 91.10.20.30, 172.70.1.1", "91.10.20.30")]           // ziyaretçi başlığı kendisi doldurmuş
    [InlineData("127.0.0.1", "1.2.3.4, 91.10.20.30", "91.10.20.30")]                       // Cloudflare'i atlayan, sahte adres yazan
    [InlineData("127.0.0.1", "91.10.20.30, 91.10.20.30", "91.10.20.30")]                   // Nginx real_ip de açıksa
    [InlineData("127.0.0.1", "2003:de:1::5, 2606:4700::1", "2003:de:1::5")]
    [InlineData("91.10.20.30", "1.2.3.4", "91.10.20.30")]                                  // Nginx'ten gelmeyen isteğe güvenilmez
    public async Task Visitor_address_is_found_and_cannot_be_faked(string peer, string forwarded, string expected)
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        ctx.Request.Headers["X-Forwarded-For"] = forwarded;
        ctx.Request.Headers["X-Forwarded-Proto"] = "https";
        await new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance,
            app.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>()).Invoke(ctx);
        Assert.Equal(expected, ctx.Connection.RemoteIpAddress!.ToString());
        if (peer == "127.0.0.1") Assert.Equal("https", ctx.Request.Scheme);
    }

    [Theory]
    [InlineData("91.10.20.30", "91.10.20.30")]
    [InlineData("::ffff:91.10.20.30", "91.10.20.30")]
    [InlineData("2003:de:1:2:aaaa::5", "2003:de:1:2::/64")]
    public void Limit_key_groups_ipv6_by_block(string ip, string expected)
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        Assert.Equal(expected, ClientIp.LimitKey(ctx));
    }
}
