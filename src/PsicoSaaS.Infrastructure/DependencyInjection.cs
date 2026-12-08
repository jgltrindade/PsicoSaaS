using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Auditing;
using PsicoSaaS.Application.Clinical;
using PsicoSaaS.Application.Dashboard;
using PsicoSaaS.Application.MindMaps;
using PsicoSaaS.Infrastructure.Dashboard;
using PsicoSaaS.Infrastructure.MindMaps;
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
using PsicoSaaS.Infrastructure.Email;
using PsicoSaaS.Infrastructure.Identity;
using PsicoSaaS.Infrastructure.LocalData;
using PsicoSaaS.Infrastructure.Organizations;
using PsicoSaaS.Infrastructure.Patients;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Infrastructure.Security;
using PsicoSaaS.Infrastructure.Seeding;
using PsicoSaaS.Infrastructure.Seeding.Demo;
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

        var localData = LocalDataPaths.FromConfiguration(configuration);
        services.AddSingleton(localData);
        services.AddSingleton<LegacyLocalDataMigrator>();
        services.AddScoped<ProtectedDataVerifier>();

        AddEmail(services, configuration);
        AddPasswordReset(services, configuration);

        AddLocalDataProtection(services, localData);
        services.AddSingleton<IClinicalDataProtector, ClinicalDataProtector>();

        services.AddScoped<IAuditLogger, AuditLogger>();
        services.TryAddScoped<IClientContext, NullClientContext>();
        services.AddScoped<ISecurityEventRecorder, SecurityEventRecorder>();
        services.AddScoped<IAuditQueryService, AuditQueryService>();

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(o => JwtOptions.TryDecodeSigningKey(o.SigningKey, out _),
                "Jwt:SigningKey ausente ou menor que 256 bits (Base64). Configure via 'dotnet user-secrets' (ver README).")
            .Validate(o => o.AccessTokenMinutes is > 0 and <= 60, "Jwt:AccessTokenMinutes deve estar entre 1 e 60.")
            .Validate(o => o.RefreshTokenDays is > 0 and <= 30, "Jwt:RefreshTokenDays deve estar entre 1 e 30.")
            .Validate(o => o.SessionAbsoluteDays >= o.RefreshTokenDays && o.SessionAbsoluteDays <= 90, "Jwt:SessionAbsoluteDays deve ficar entre Jwt:RefreshTokenDays e 90.")
            .ValidateOnStart();
        services.AddSingleton<TokenService>();
        services.AddMemoryCache();
        services.AddOptions<LoginProtectionOptions>()
            .Bind(configuration.GetSection(LoginProtectionOptions.SectionName))
            .Validate(o => o.MaxFailuresPerSource is > 0 and <= 100 && o.MaxFailuresPerAccount >= o.MaxFailuresPerSource && o.WindowMinutes is > 0 and <= 1440,
                "LoginProtection: limites inválidos.")
            .ValidateOnStart();
        services.AddScoped<PasswordAttemptGuard>();
        services.AddScoped<AuthService>();
        services.AddScoped<IAuthService>(sp => sp.GetRequiredService<AuthService>());

        services.AddScoped<IPatientService, PatientService>();
        services.AddOptions<SchedulingOptions>().Bind(configuration.GetSection(SchedulingOptions.SectionName));
        services.AddSingleton<ISchedulingPolicy, OptionsSchedulingPolicy>();
        services.AddScoped<IAppointmentService, AppointmentService>();

        services.AddOptions<AudioStorageOptions>()
            .Bind(configuration.GetSection(AudioStorageOptions.SectionName))
            .Validate(o => o.MaxSizeBytes is > 0 and <= AudioStorageOptions.DefaultMaxSizeBytes, "AudioStorage:MaxSizeBytes deve ficar entre 1 byte e 25 MB.")
            .ValidateOnStart();
        services.AddSingleton<IAudioStorage, LocalEncryptedAudioStorage>();
        services.AddSingleton<ITranscriptionService, DisabledTranscriptionService>();
        services.AddScoped<IClinicalRecordService, ClinicalRecordService>();
        // Mapa mental (ADR-029): casos de uso em Application; aqui as implementações EF das portas.
        services.AddScoped<EfMindMapStore>();
        services.AddScoped<IMindMapRepository>(sp => sp.GetRequiredService<EfMindMapStore>());
        services.AddScoped<IMindMapQueries>(sp => sp.GetRequiredService<EfMindMapStore>());
        services.AddScoped<IPatientClinicalAccess>(sp => sp.GetRequiredService<EfMindMapStore>());
        services.AddScoped<IMindMapService, MindMapUseCases>();
        // Fase 2 da ADR-027: casos de uso em Application; aqui as implementações EF das portas.
        services.AddScoped<EfFinanceStore>();
        services.AddScoped<IChargeRepository>(sp => sp.GetRequiredService<EfFinanceStore>());
        services.AddScoped<IFinanceQueries>(sp => sp.GetRequiredService<EfFinanceStore>());
        services.AddScoped<IFinanceService, FinanceUseCases>();
        AddWhatsApp(services, configuration);
        services.AddScoped<ITeamService, TeamService>();
        services.AddOptions<InvitationOptions>()
            .Bind(configuration.GetSection(InvitationOptions.SectionName))
            .Validate(o => o.LifespanDays is > 0 and <= 30, "Invitations:LifespanDays deve estar entre 1 e 30.")
            .ValidateOnStart();
        services.AddScoped<IInvitationAcceptanceService, InvitationAcceptanceService>();

        services.AddScoped<DevelopmentDataSeeder>();
        services.AddScoped<DemoDataSeeder>();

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

        services.AddScoped<EfWhatsAppStore>();
        services.AddScoped<IWhatsAppMessageRepository>(sp => sp.GetRequiredService<EfWhatsAppStore>());
        services.AddScoped<IWhatsAppQueries>(sp => sp.GetRequiredService<EfWhatsAppStore>());
        services.AddScoped<IOrganizationSettingsStore>(sp => sp.GetRequiredService<EfWhatsAppStore>());
        services.AddScoped<IWhatsAppService, WhatsAppUseCases>();
        services.AddScoped<IOrganizationSettingsService, OrganizationSettingsUseCases>();
        // Piloto da ADR-027: caso de uso em Application; aqui só as implementações EF das portas.
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped<EfOrganizationUnitStore>();
        services.AddScoped<IOrganizationUnitRepository>(sp => sp.GetRequiredService<EfOrganizationUnitStore>());
        services.AddScoped<IOrganizationUnitQueries>(sp => sp.GetRequiredService<EfOrganizationUnitStore>());
        services.AddScoped<IOrganizationUnitService, OrganizationUnitUseCases>();
        services.AddScoped<IDashboardService, DashboardService>();
    }

    /// <summary>
    /// E-mails transacionais (convites, redefinição de senha). A caixa de saída local só é usada em
    /// Development, mesmo que configurada em outro ambiente (falha segura: nada é entregue).
    /// </summary>
    private static void AddEmail(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.SectionName));
        services.AddSingleton<DevOutboxEmailDelivery>();
        services.AddSingleton<DisabledEmailDelivery>();
        services.AddSingleton<IEmailDelivery>(sp =>
        {
            var mode = sp.GetRequiredService<IOptions<EmailOptions>>().Value.Delivery;
            return mode == EmailDeliveryMode.DevOutbox && sp.GetRequiredService<IHostEnvironment>().IsDevelopment()
                ? sp.GetRequiredService<DevOutboxEmailDelivery>()
                : sp.GetRequiredService<DisabledEmailDelivery>();
        });
    }

    private static void AddPasswordReset(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<PasswordResetOptions>()
            .Bind(configuration.GetSection(PasswordResetOptions.SectionName))
            .Validate(o => o.TokenLifespanMinutes is > 0 and <= 24 * 60, "PasswordReset:TokenLifespanMinutes deve estar entre 1 e 1440.")
            .ValidateOnStart();

        services.AddOptions<DataProtectionTokenProviderOptions>()
            .Configure<IOptions<PasswordResetOptions>>((tokenOptions, resetOptions) =>
                tokenOptions.TokenLifespan = TimeSpan.FromMinutes(resetOptions.Value.TokenLifespanMinutes));

        services.AddScoped<IPasswordResetService, PasswordResetService>();
    }

    /// <summary>
    /// Key ring na pasta de dados locais (<see cref="LocalDataPaths.Keys"/>, fora do repositório e
    /// separada da pasta padrão do ASP.NET, que é compartilhada com outros aplicativos), com as
    /// chaves cifradas em repouso por DPAPI do usuário Windows.
    /// </summary>
    private static void AddLocalDataProtection(IServiceCollection services, LocalDataPaths paths)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "O PsicoSaaS protege as chaves do Data Protection com Windows DPAPI e deve ser executado no Windows.");
        }

        services.AddDataProtection()
            .SetApplicationName(DataProtectionApplicationName)
            .PersistKeysToFileSystem(new DirectoryInfo(paths.Keys))
            .ProtectKeysWithDpapi();
    }
}
