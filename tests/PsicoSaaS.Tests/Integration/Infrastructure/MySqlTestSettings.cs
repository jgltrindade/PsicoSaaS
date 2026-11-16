using Microsoft.Extensions.Configuration;
using MySql.Data.MySqlClient;

namespace PsicoSaaS.Tests.Integration.Infrastructure;

/// <summary>
/// Conexão do banco de testes. Lida de <c>ConnectionStrings__TestConnection</c> (variável de
/// ambiente) ou de <c>ConnectionStrings:TestConnection</c> nos User Secrets do projeto da API.
/// Sem configuração, os testes de integração com banco são ignorados com motivo explícito.
/// </summary>
public static class MySqlTestSettings
{
    public const string SkipReason =
        "MySQL de testes não configurado: defina ConnectionStrings:TestConnection (User Secrets da API ou variável de ambiente).";

    private static readonly Lazy<string?> LazyConnectionString = new(() =>
        new ConfigurationBuilder()
            .AddUserSecrets(typeof(Program).Assembly, optional: true)
            .AddEnvironmentVariables()
            .Build()
            .GetConnectionString("TestConnection"));

    public static string? ConnectionString => LazyConnectionString.Value;

    public static bool IsConfigured => !string.IsNullOrWhiteSpace(ConnectionString);

    /// <summary>
    /// Proteção contra apagar o banco errado: a fixture recria o banco a cada execução e só
    /// aceita nomes terminados em "_test".
    /// </summary>
    public static string RequireSafeConnectionString()
    {
        var connectionString = ConnectionString
            ?? throw new InvalidOperationException(SkipReason);

        var database = new MySqlConnectionStringBuilder(connectionString).Database;
        if (string.IsNullOrWhiteSpace(database) || !database.EndsWith("_test", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"O banco de testes deve terminar com '_test' (atual: '{database}'). Ele é apagado e recriado a cada execução.");
        }

        return connectionString;
    }
}

/// <summary>Fato que depende do MySQL de testes; ignorado quando a conexão não está configurada.</summary>
public sealed class MySqlFactAttribute : FactAttribute
{
    public MySqlFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = MySqlTestSettings.SkipReason;
        SkipType = typeof(MySqlTestSettings);
        SkipUnless = nameof(MySqlTestSettings.IsConfigured);
    }
}
