using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PsicoSaaS.Application.Auth;
using PsicoSaaS.Infrastructure.Auth;

namespace PsicoSaaS.Tests.Unit;

public sealed class DevOutboxPasswordResetDeliveryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "psicosaas-outbox-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Writes_simulated_email_with_link_under_content_root()
    {
        var options = Options.Create(new PasswordResetOptions { OutboxPath = Path.Combine("App_Data", "DevOutbox") });
        var delivery = new DevOutboxPasswordResetDelivery(options, new FakeEnvironment(_root), NullLogger<DevOutboxPasswordResetDelivery>.Instance);
        var link = new Uri("http://localhost:4200/redefinir-senha?uid=1&token=abc");

        await delivery.DeliverAsync(
            new PasswordResetMessage("pessoa@demo.psicosaas.test", "Pessoa Fictícia", link, new DateTime(2030, 1, 1, 12, 0, 0, DateTimeKind.Utc)),
            TestContext.Current.CancellationToken);

        var file = Assert.Single(Directory.GetFiles(Path.Combine(_root, "App_Data", "DevOutbox"), "*.txt"));
        var content = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken);
        Assert.Contains("Para: pessoa@demo.psicosaas.test", content, StringComparison.Ordinal);
        Assert.Contains(link.ToString(), content, StringComparison.Ordinal);
        Assert.Contains("nada foi enviado", content, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class FakeEnvironment(string contentRoot) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;

        public string ApplicationName { get; set; } = "PsicoSaaS.Tests";

        public string ContentRootPath { get; set; } = contentRoot;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
