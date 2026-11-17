using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Application.Auth;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Tests.Integration.Infrastructure;

/// <summary>
/// API em memória apontando para o MySQL de testes. O banco é apagado e recriado pelas
/// migrations uma vez por execução; cada teste cria seus próprios usuários e organizações.
/// Data Protection usa chaves efêmeras (o key ring DPAPI do usuário não é tocado) e o áudio
/// criptografado vai para uma pasta temporária removida ao final.
/// </summary>
public sealed class PsicoSaaSApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

    public CapturingPasswordResetDelivery PasswordResets { get; } = new();

    public string AudioRootPath { get; } = Path.Combine(Path.GetTempPath(), "psicosaas-tests", Guid.NewGuid().ToString("N"));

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
        builder.UseSetting("AudioStorage:RootPath", AudioRootPath);

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
            services.AddSingleton<IPasswordResetDelivery>(PasswordResets);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (Directory.Exists(AudioRootPath))
        {
            Directory.Delete(AudioRootPath, recursive: true);
        }

        GC.SuppressFinalize(this);
    }
}

[CollectionDefinition(Name)]
public sealed class MySqlTestGroup : ICollectionFixture<PsicoSaaSApiFactory>
{
    public const string Name = "MySQL";
}
