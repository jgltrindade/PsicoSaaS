using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PsicoSaaS.Infrastructure.Identity;

namespace PsicoSaaS.Infrastructure.Auth;

public sealed class LoginProtectionOptions
{
    public const string SectionName = "LoginProtection";

    /// <summary>Falhas de uma mesma origem (e-mail + IP) antes de bloquear só essa origem.</summary>
    public int MaxFailuresPerSource { get; set; } = 5;

    /// <summary>Falhas somadas de todas as origens antes de bloquear a conta (ataque distribuído).</summary>
    public int MaxFailuresPerAccount { get; set; } = 20;

    /// <summary>Janela de contagem e duração do bloqueio.</summary>
    public int WindowMinutes { get; set; } = 15;
}

public enum PasswordCheckResult
{
    Success,
    Invalid,
    Blocked,
}

/// <summary>
/// Verificação de senha resistente a enumeração e a bloqueios provocados por terceiros:
/// <list type="bullet">
/// <item>Mesmo custo para e-mail inexistente (verificação contra um hash fictício), senha errada e bloqueio.</item>
/// <item>Bloqueio em duas camadas, em janela fixa: por origem (e-mail + IP) com limite baixo — quem erra a
/// senha bloqueia só a si mesmo — e por conta com limite alto, só para ataques distribuídos.</item>
/// <item>O contador de falhas do Identity não é mais usado (ele bloqueava a conta para todos após 5 erros
/// de qualquer origem). Um bloqueio já gravado no Identity continua sendo respeitado.</item>
/// </list>
/// Os contadores ficam em memória (aplicação local de instância única) e zeram ao reiniciar a API.
/// </summary>
public sealed partial class PasswordAttemptGuard(
    UserManager<ApplicationUser> userManager,
    IPasswordHasher<ApplicationUser> passwordHasher,
    IMemoryCache cache,
    IOptions<LoginProtectionOptions> options,
    ILogger<PasswordAttemptGuard> logger)
{
    private static readonly ApplicationUser DummyUser = new() { Id = Guid.Empty, FullName = string.Empty };
    private static string? _dummyHash;

    public async Task<PasswordCheckResult> CheckAsync(ApplicationUser? user, string email, string password, string? clientAddress)
    {
        var settings = options.Value;
        var accountKey = AccountKey(email);
        var sourceKey = $"{accountKey}|{clientAddress ?? "desconhecido"}";

        if (IsOverLimit(sourceKey, settings.MaxFailuresPerSource) || IsOverLimit(accountKey, settings.MaxFailuresPerAccount))
        {
            VerifyDummy(password);
            return PasswordCheckResult.Blocked;
        }

        if (user is null)
        {
            VerifyDummy(password);
            RegisterFailure(sourceKey, accountKey, settings);
            return PasswordCheckResult.Invalid;
        }

        var lockedByIdentity = await userManager.IsLockedOutAsync(user);
        var valid = await userManager.CheckPasswordAsync(user, password);
        if (lockedByIdentity)
        {
            return PasswordCheckResult.Blocked;
        }

        if (!valid)
        {
            RegisterFailure(sourceKey, accountKey, settings);
            return PasswordCheckResult.Invalid;
        }

        cache.Remove(sourceKey);
        return PasswordCheckResult.Success;
    }

    /// <summary>Libera a conta (e todas as origens dela ficam zeradas ao expirar): usado ao redefinir a senha.</summary>
    public void ResetAccount(string email) => cache.Remove(AccountKey(email));

    private static string AccountKey(string email) => $"login-falhas:{email.Trim().ToUpperInvariant()}";

    private bool IsOverLimit(string key, int limit) => cache.TryGetValue<Counter>(key, out var counter) && counter!.Value >= limit;

    private void RegisterFailure(string sourceKey, string accountKey, LoginProtectionOptions settings)
    {
        var window = TimeSpan.FromMinutes(settings.WindowMinutes);
        var source = Increment(sourceKey, window);
        var account = Increment(accountKey, window);
        if (source == settings.MaxFailuresPerSource || account == settings.MaxFailuresPerAccount)
        {
            LogBlocked(logger, account >= settings.MaxFailuresPerAccount ? "conta" : "origem", settings.WindowMinutes);
        }
    }

    private int Increment(string key, TimeSpan window)
    {
        // Janela fixa a partir da primeira falha; Interlocked evita perder contagens em paralelo.
        var counter = cache.GetOrCreate(key, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = window;
            return new Counter();
        })!;
        return Interlocked.Increment(ref counter.Value);
    }

    private void VerifyDummy(string password)
    {
        _dummyHash ??= passwordHasher.HashPassword(DummyUser, Guid.NewGuid().ToString("N"));
        _ = passwordHasher.VerifyHashedPassword(DummyUser, _dummyHash, password);
    }

    [LoggerMessage(EventId = 2201, Level = LogLevel.Warning,
        Message = "Tentativas de senha bloqueadas por {Minutes} min (escopo: {Scope}).")]
    private static partial void LogBlocked(ILogger logger, string scope, int minutes);

    private sealed class Counter
    {
        public int Value;
    }
}
