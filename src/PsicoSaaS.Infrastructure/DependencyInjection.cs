using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Clinical;
using PsicoSaaS.Application.Dashboard;
using PsicoSaaS.Infrastructure.Dashboard;
using PsicoSaaS.Infrastructure.Appointments;
using PsicoSaaS.Application.Finance;
using PsicoSaaS.Infrastructure.Clinical;
using PsicoSaaS.Application.WhatsApp;
using PsicoSaaS.Infrastructure.Finance;
using PsicoSaaS.Infrastructure.WhatsApp;
using PsicoSaaS.Infrastructure.FileStorage;
using PsicoSaaS.Application.Auth;
using PsicoSaaS.Application.Patients;
using PsicoSaaS.Application.Organizations;
using PsicoSaaS.Application.Team;
using PsicoSaaS.Infrastructure.Auditing;
using PsicoSaaS.Infrastructure.Auth;
using PsicoSaaS.Infrastructure.Identity;
using PsicoSaaS.Infrastructure.Organizations;
using PsicoSaaS.Infrastructure.Patients;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Infrastructure.Security;
using PsicoSaaS.Infrastructure.Seeding;
using PsicoSaaS.Infrastructure.Team;
using PsicoSaaS.Infrastructure.Tenancy;

namespace PsicoSaaS.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "DefaultConnection";
    public const string DataProtectionApplicationName = "PsicoSaaS";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton(TimeProvider.System);

        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<TenantResolver>();

        services.AddDbContext<AppDbContext>(options =>
        {
            var connectionString = configuration.GetConnectionString(ConnectionStringName);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    $"ConnectionStrings:{ConnectionStringName} não configurada. "
                    + "Configure via 'dotnet user-secrets' no projeto PsicoSaaS.Api ou variável de ambiente (ver README).");
            }

            options.UseMySQL(connectionString);
        });

        services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 10;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);

                // MySQL não indexa colunas TEXT sem prefixo: limita as chaves do Identity.
                options.Stores.MaxLengthForKeys = 128;
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders()
            .AddErrorDescriber<PortugueseIdentityErrorDescriber>();

        AddPasswordReset(services, configuration);

        AddLocalDataProtection(services);
        services.AddSingleton<IClinicalDataProtector, ClinicalDataProtector>();

        services.AddScoped<IAuditLogger, AuditLogger>();

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(o => JwtOptions.TryDecodeSigningKey(o.SigningKey, out _),
                "Jwt:SigningKey ausente ou menor que 256 bits (Base64). Configure via 'dotnet user-secrets' (ver README).")
            .Validate(o => o.AccessTokenMinutes is > 0 and <= 60, "Jwt:AccessTokenMinutes deve estar entre 1 e 60.")
            .Validate(o => o.RefreshTokenDays is > 0 and <= 30, "Jwt:RefreshTokenDays deve estar entre 1 e 30.")
            .ValidateOnStart();
        services.AddSingleton<TokenService>();
        services.AddScoped<IAuthService, AuthService>();

        services.AddScoped<IPatientService, PatientService>();
        services.AddScoped<IAppointmentService, AppointmentService>();

        services.AddOptions<AudioStorageOptions>()
            .Bind(configuration.GetSection(AudioStorageOptions.SectionName))
            .Validate(o => !string.IsNullOrWhiteSpace(o.RootPath), "AudioStorage:RootPath é obrigatório.")
            .Validate(o => o.MaxSizeBytes is > 0 and <= AudioStorageOptions.DefaultMaxSizeBytes, "AudioStorage:MaxSizeBytes deve ficar entre 1 byte e 25 MB.")
            .ValidateOnStart();
        services.AddSingleton<IAudioStorage, LocalEncryptedAudioStorage>();
        services.AddSingleton<ITranscriptionService, DisabledTranscriptionService>();
        services.AddScoped<IClinicalRecordService, ClinicalRecordService>();
        services.AddScoped<IFinanceService, FinanceService>();
        AddWhatsApp(services, configuration);
        services.AddScoped<ITeamService, TeamService>();

        services.AddScoped<DevelopmentDataSeeder>();

        return services;
    }

    /// <summary>
    /// Demo por padrão. MetaCloud apenas com WhatsApp:Provider=MetaCloud e todas as credenciais
    /// (variáveis de ambiente/User Secrets); com configuração incompleta, permanece em Demo.
    /// </summary>
    private static void AddWhatsApp(IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(WhatsAppOptions.SectionName);
        services.AddOptions<WhatsAppOptions>().Bind(section);

        var options = section.Get<WhatsAppOptions>() ?? new WhatsAppOptions();
        if (options.UseMetaCloud)
        {
            services.AddHttpClient<IWhatsAppGateway, MetaWhatsAppCloudGateway>(client => client.Timeout = TimeSpan.FromSeconds(15));
        }
        else
        {
            services.AddSingleton<IWhatsAppGateway, DemoWhatsAppGateway>();
        }

        services.AddScoped<IWhatsAppService, WhatsAppService>();
        services.AddScoped<IOrganizationSettingsService, OrganizationSettingsService>();
        services.AddScoped<IOrganizationUnitService, OrganizationUnitService>();
        services.AddScoped<IDashboardService, DashboardService>();
    }

    /// <summary>
    /// Data Protection com o repositório padrão de chaves do perfil Windows
    /// (%LOCALAPPDATA%\ASP.NET\DataProtection-Keys) e chaves protegidas em repouso por DPAPI.
    /// Não se configura caminho customizado para não perder a proteção automática em repouso.
    /// </summary>
    /// <summary>
    /// Redefinição de senha simulada: a caixa de saída local só é usada em Development, mesmo que
    /// configurada em outro ambiente (falha segura: nada é entregue).
    /// </summary>
    private static void AddPasswordReset(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<PasswordResetOptions>()
            .Bind(configuration.GetSection(PasswordResetOptions.SectionName))
            .Validate(o => o.TokenLifespanMinutes is > 0 and <= 24 * 60, "PasswordReset:TokenLifespanMinutes deve estar entre 1 e 1440.")
            .ValidateOnStart();

        services.AddOptions<DataProtectionTokenProviderOptions>()
            .Configure<IOptions<PasswordResetOptions>>((tokenOptions, resetOptions) =>
                tokenOptions.TokenLifespan = TimeSpan.FromMinutes(resetOptions.Value.TokenLifespanMinutes));

        services.AddSingleton<DevOutboxPasswordResetDelivery>();
        services.AddSingleton<DisabledPasswordResetDelivery>();
        services.AddSingleton<IPasswordResetDelivery>(sp =>
        {
            var mode = sp.GetRequiredService<IOptions<PasswordResetOptions>>().Value.Delivery;
            return mode == PasswordResetDeliveryMode.DevOutbox && sp.GetRequiredService<IHostEnvironment>().IsDevelopment()
                ? sp.GetRequiredService<DevOutboxPasswordResetDelivery>()
                : sp.GetRequiredService<DisabledPasswordResetDelivery>();
        });
        services.AddScoped<IPasswordResetService, PasswordResetService>();
    }

    private static void AddLocalDataProtection(IServiceCollection services)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "O PsicoSaaS protege as chaves do Data Protection com Windows DPAPI e deve ser executado no Windows.");
        }

        services.AddDataProtection()
            .SetApplicationName(DataProtectionApplicationName)
            .ProtectKeysWithDpapi();
    }
}
