using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Infrastructure.Email;
using PsicoSaaS.Infrastructure.LocalData;

namespace PsicoSaaS.Tests.Unit;

/// <summary>Correção do achado A2: dados locais fora do repositório e migração segura dos locais antigos.</summary>
public sealed class LocalDataTests : IDisposable
{
    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "psicosaas-localdata-tests", Guid.NewGuid().ToString("N"));

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value)).Build();

    [Fact]
    public void Default_root_is_in_the_user_profile_not_in_the_source_tree()
    {
        var paths = LocalDataPaths.FromConfiguration(Config());

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.Equal(Path.Combine(localAppData, "PsicoSaaS"), paths.Root);
        Assert.Equal(Path.Combine(paths.Root, "DataProtection-Keys"), paths.Keys);
        Assert.Equal(Path.Combine(paths.Root, "EncryptedAudio"), paths.Audio);
        Assert.Equal(Path.Combine(paths.Root, "DevOutbox"), paths.Outbox);
        Assert.DoesNotContain("App_Data", paths.Audio, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Absolute_overrides_are_accepted_and_relative_paths_are_rejected()
    {
        var paths = LocalDataPaths.FromConfiguration(Config(("LocalData:RootPath", @"D:\Dados\Psico"), ("AudioStorage:RootPath", @"E:\Audio")));
        Assert.Equal(@"D:\Dados\Psico\DataProtection-Keys", paths.Keys);
        Assert.Equal(@"E:\Audio", paths.Audio);

        var error = Assert.Throws<InvalidOperationException>(() => LocalDataPaths.FromConfiguration(Config(("AudioStorage:RootPath", "App_Data/EncryptedAudio"))));
        Assert.Contains("absoluto", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Migration_copies_keys_moves_audio_and_is_idempotent()
    {
        var legacy = new LegacyLocalDataLocations(
            Path.Combine(_sandbox, "repo", "App_Data", "EncryptedAudio"),
            Path.Combine(_sandbox, "repo", "App_Data", "DevOutbox"),
            Path.Combine(_sandbox, "aspnet-keys"));
        Directory.CreateDirectory(legacy.AudioDirectory);
        Directory.CreateDirectory(legacy.KeysDirectory);
        File.WriteAllText(Path.Combine(legacy.KeysDirectory, "key-1.xml"), "<key/>");
        File.WriteAllText(Path.Combine(legacy.KeysDirectory, "outro-arquivo.txt"), "ignorar");
        File.WriteAllBytes(Path.Combine(legacy.AudioDirectory, "a.bin"), [1, 2, 3]);

        var paths = LocalDataPaths.FromConfiguration(Config(("LocalData:RootPath", Path.Combine(_sandbox, "data"))));
        var migrator = new LegacyLocalDataMigrator(paths, NullLogger<LegacyLocalDataMigrator>.Instance);

        var first = migrator.Migrate(legacy);
        Assert.Equal(new LegacyMigrationResult(1, 1, 0), first);
        Assert.True(File.Exists(Path.Combine(paths.Keys, "key-1.xml")));
        Assert.True(File.Exists(Path.Combine(legacy.KeysDirectory, "key-1.xml")), "Chaves são copiadas (a pasta do ASP.NET é compartilhada).");
        Assert.False(File.Exists(Path.Combine(paths.Keys, "outro-arquivo.txt")));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(paths.Audio, "a.bin")));
        Assert.False(Directory.Exists(Path.Combine(_sandbox, "repo", "App_Data")), "App_Data vazio dentro do código é removido.");

        Assert.False(migrator.Migrate(legacy).HasChanges);
    }

    [Fact]
    public void Migration_never_overwrites_an_existing_key_ring_or_audio_file()
    {
        var legacy = new LegacyLocalDataLocations(
            Path.Combine(_sandbox, "old-audio"), Path.Combine(_sandbox, "old-outbox"), Path.Combine(_sandbox, "old-keys"));
        var paths = LocalDataPaths.FromConfiguration(Config(("LocalData:RootPath", Path.Combine(_sandbox, "data"))));
        Directory.CreateDirectory(legacy.KeysDirectory);
        Directory.CreateDirectory(legacy.AudioDirectory);
        Directory.CreateDirectory(paths.Keys);
        Directory.CreateDirectory(paths.Audio);
        File.WriteAllText(Path.Combine(legacy.KeysDirectory, "key-old.xml"), "<antiga/>");
        File.WriteAllText(Path.Combine(paths.Keys, "key-new.xml"), "<atual/>");
        File.WriteAllBytes(Path.Combine(legacy.AudioDirectory, "a.bin"), [9]);
        File.WriteAllBytes(Path.Combine(paths.Audio, "a.bin"), [1]);

        var result = new LegacyLocalDataMigrator(paths, NullLogger<LegacyLocalDataMigrator>.Instance).Migrate(legacy);

        Assert.Equal(0, result.KeysCopied);
        Assert.False(File.Exists(Path.Combine(paths.Keys, "key-old.xml")));
        Assert.Equal([1], File.ReadAllBytes(Path.Combine(paths.Audio, "a.bin")));
        Assert.True(File.Exists(Path.Combine(legacy.AudioDirectory, "a.bin")), "Arquivo em conflito fica no lugar antigo.");
    }

    [Theory]
    [InlineData("http://localhost:4200", "http://localhost:4200/convite?token=abc")]
    [InlineData("http://localhost:4200/", "http://localhost:4200/convite?token=abc")]
    [InlineData("https://exemplo.test/app", "https://exemplo.test/app/convite?token=abc")]
    public void Frontend_links_keep_the_base_path(string baseUrl, string expected)
    {
        var options = new EmailOptions { FrontendBaseUrl = new Uri(baseUrl) };
        Assert.Equal(expected, options.FrontendLink("convite", "token=abc").ToString());
    }

    [Fact]
    public async Task Dev_outbox_writes_the_message_into_the_local_data_folder()
    {
        var paths = LocalDataPaths.FromConfiguration(Config(("LocalData:RootPath", Path.Combine(_sandbox, "data"))));
        var delivery = new DevOutboxEmailDelivery(paths, new FixedTime(new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero)), NullLogger<DevOutboxEmailDelivery>.Instance);

        await delivery.SendAsync(new EmailMessage("pessoa@demo.psicosaas.test", "Assunto de teste", "Corpo com http://localhost:4200/convite?token=x"), TestContext.Current.CancellationToken);

        var file = Assert.Single(Directory.GetFiles(paths.Outbox, "*.txt"));
        Assert.StartsWith("20300101-120000-", Path.GetFileName(file), StringComparison.Ordinal);
        var content = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken);
        Assert.Contains("Para: pessoa@demo.psicosaas.test", content, StringComparison.Ordinal);
        Assert.Contains("Assunto: Assunto de teste", content, StringComparison.Ordinal);
        Assert.Contains("nada foi enviado", content, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(_sandbox))
        {
            Directory.Delete(_sandbox, recursive: true);
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
