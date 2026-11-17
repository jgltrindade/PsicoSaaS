using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Tests.Integration.Infrastructure;

/// <summary>
/// API em memória apontando para o MySQL de testes. O banco é apagado e recriado pelas
/// migrations uma vez por execução; cada teste cria seus próprios usuários e organizações.
/// Data Protection usa chaves efêmeras (o key ring DPAPI do usuário não é tocado) e o áudio
/// criptografado e a caixa de saída vão para uma pasta temporária removida ao final; e-mails são
/// capturados em memória (<see cref="CapturingEmailDelivery"/>).
/// </summary>
public sealed class PsicoSaaSApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

    public CapturingEmailDelivery Emails { get; } = CapturingEmailDelivery.Shared;

    /// <summary>Raiz temporária dos dados locais (key ring não é usado: Data Protection efêmero).</summary>
    public string LocalDataRoot { get; } = Path.Combine(Path.GetTempPath(), "psicosaas-tests", Guid.NewGuid().ToString("N"));

    public string AudioRootPath => Path.Combine(LocalDataRoot, "EncryptedAudio");

    public async ValueTask InitializeAsync()
    {
        if (!MySqlTestSettings.IsConfigured)
        {
            return;
        }

        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public HttpClient CreateApiClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
        AllowAutoRedirect = false,
    });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Testing": sem seed e sem Swagger. UseSetting aplica antes do registro de serviços.
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", MySqlTestSettings.IsConfigured ? MySqlTestSettings.RequireSafeConnectionString() : string.Empty);
        builder.UseSetting("Jwt:SigningKey", _signingKey);
        builder.UseSetting("Seed:Enabled", "false");
        builder.UseSetting("RateLimiting:AuthPermitLimit", "100000");
        builder.UseSetting("RateLimiting:RegistrationPermitLimit", "100000");
        builder.UseSetting("LocalData:RootPath", LocalDataRoot);
        builder.UseSetting("LocalData:MigrateLegacyData", "false");

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
            services.AddSingleton<IEmailDelivery>(CapturingEmailDelivery.Shared);
            services.AddTransient<IStartupFilter, TestClientAddressStartupFilter>();
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (Directory.Exists(LocalDataRoot))
        {
            Directory.Delete(LocalDataRoot, recursive: true);
        }

        GC.SuppressFinalize(this);
    }
}

[CollectionDefinition(Name)]
public sealed class MySqlTestGroup : ICollectionFixture<PsicoSaaSApiFactory>
{
    public const string Name = "MySQL";
}

/// <summary>
/// No TestServer não há IP de origem. Este filtro (só nos testes) usa o cabeçalho
/// <see cref="Header"/> como IP do cliente, para simular tentativas vindas de origens diferentes.
/// </summary>
public sealed class TestClientAddressStartupFilter : IStartupFilter
{
    public const string Header = "X-Test-Client-IP";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, nextMiddleware) =>
        {
            if (context.Request.Headers.TryGetValue(Header, out var value) && System.Net.IPAddress.TryParse(value, out var address))
            {
                context.Connection.RemoteIpAddress = address;
            }

            await nextMiddleware();
        });
        next(app);
    };
}
