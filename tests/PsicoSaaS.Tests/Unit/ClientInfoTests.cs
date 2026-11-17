using PsicoSaaS.Infrastructure.Auth;

namespace PsicoSaaS.Tests.Unit;

public sealed class ClientInfoTests
{
    [Theory]
    [InlineData("203.0.113.25", "203.0.113.x")]
    [InlineData("::ffff:192.168.1.40", "192.168.1.x")]
    [InlineData("2001:db8:abcd:12::1", "2001:db8:abcd:…")]
    [InlineData("127.0.0.1", "127.0.0.1")]
    [InlineData("::1", "::1")]
    [InlineData("não-é-ip", null)]
    [InlineData(null, null)]
    public void Ip_addresses_are_masked_before_storage(string? input, string? expected) =>
        Assert.Equal(expected, ClientInfo.MaskIp(input));

    [Theory]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36", "Chrome no Windows")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36 Edg/140.0", "Edge no Windows")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1", "Safari no iOS")]
    [InlineData("Mozilla/5.0 (Android 14; Mobile; rv:140.0) Gecko/140.0 Firefox/140.0", "Firefox no Android")]
    [InlineData("curl/8.0", "Outro navegador")]
    [InlineData(null, "Navegador desconhecido")]
    public void User_agent_is_summarized_without_versions(string? userAgent, string expected) =>
        Assert.Equal(expected, ClientInfo.DescribeUserAgent(userAgent));
}
