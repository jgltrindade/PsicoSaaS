using PsicoSaaS.Infrastructure.Seeding.Demo;

namespace PsicoSaaS.Api.Maintenance;

/// <summary>
/// Massa de demonstração (ADR-035), somente em Development:
/// <list type="bullet">
/// <item><c>dotnet run --project src/PsicoSaaS.Api -- --seed-demo-data</c>: cria as organizações do catálogo que
/// ainda não existem (idempotente; não apaga nem altera nada que já exista).</item>
/// <item><c>dotnet run --project src/PsicoSaaS.Api -- --reset-demo-data</c>: mostra o que será apagado e só remove
/// a massa de demonstração depois que a frase de confirmação é digitada.</item>
/// </list>
/// Imprime apenas contagens (nenhum conteúdo clínico). Códigos de saída: 0 = ok; 1 = recusado ou cancelado;
/// 3 = há migrations pendentes.
/// </summary>
internal static class DemoDataCommand
{
    public const string SeedSwitch = "--seed-demo-data";
    public const string ResetSwitch = "--reset-demo-data";
    public const string ConfirmationPhrase = "APAGAR DADOS DEMO";

    public static async Task<int> SeedAsync(IServiceProvider services, IHostEnvironment environment, TextWriter output)
    {
        if (!await EnsureDevelopmentAsync(environment, output))
        {
            return 1;
        }

        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync(CancellationToken.None);
        if (result.Blocked)
        {
            await output.WriteLineAsync("Há migrations pendentes: execute 'dotnet ef database update' antes de criar a massa de demonstração.");
            return 3;
        }

        await output.WriteLineAsync($"Organizações criadas agora: {result.Created.Count}; já existentes (mantidas como estão): {result.Skipped.Count}; usuários criados: {result.UsersCreated}.");
        await WriteTableAsync(result.Organizations, output);
        await output.WriteLineAsync($"Senha de todos os usuários da demonstração: a do README (DemoDataSeeder.Password).");
        return 0;
    }

    public static async Task<int> ResetAsync(IServiceProvider services, IHostEnvironment environment, TextReader input, TextWriter output)
    {
        if (!await EnsureDevelopmentAsync(environment, output))
        {
            return 1;
        }

        await using var scope = services.CreateAsyncScope();
        var seeder = scope.ServiceProvider.GetRequiredService<DemoDataSeeder>();
        var preview = await seeder.PreviewResetAsync(CancellationToken.None);
        if (preview.Count == 0)
        {
            await output.WriteLineAsync("Nenhuma organização da massa de demonstração encontrada. Nada foi apagado.");
            return 0;
        }

        await output.WriteLineAsync("Serão APAGADAS de forma definitiva as organizações abaixo e todos os seus dados (pacientes, consultas,");
        await output.WriteLineAsync("registros clínicos, cobranças, convites, auditoria e áudios), além dos usuários da demonstração que");
        await output.WriteLineAsync("não pertencem a nenhuma outra organização. Nada fora da massa de demonstração é tocado.");
        await WriteTableAsync(preview, output);
        await output.WriteAsync($"Para confirmar, digite exatamente \"{ConfirmationPhrase}\": ");

        var answer = await input.ReadLineAsync();
        if (!string.Equals(answer?.Trim(), ConfirmationPhrase, StringComparison.Ordinal))
        {
            await output.WriteLineAsync("Confirmação não recebida. Nada foi apagado.");
            return 1;
        }

        var result = await seeder.ResetAsync(CancellationToken.None);
        await output.WriteLineAsync($"Removidas {result.RemovedOrganizations.Count} organizações, {result.RemovedUsers} usuários e {result.RemovedAudioFiles} arquivos de áudio.");
        await output.WriteLineAsync($"Para recriar a massa: dotnet run --project src/PsicoSaaS.Api -- {SeedSwitch}");
        return 0;
    }

    private static async Task<bool> EnsureDevelopmentAsync(IHostEnvironment environment, TextWriter output)
    {
        if (environment.IsDevelopment())
        {
            return true;
        }

        await output.WriteLineAsync($"A massa de demonstração só pode ser usada no ambiente Development (atual: {environment.EnvironmentName}).");
        return false;
    }

    private static async Task WriteTableAsync(IReadOnlyList<DemoOrganizationCounts> organizations, TextWriter output)
    {
        await output.WriteLineAsync();
        await output.WriteLineAsync($"{"Organização",-38} {"Membros",7} {"Psi",4} {"Pacientes",9} {"Consultas",9} {"Registros",9} {"Cobranças",9} {"Pagamentos",10} {"Convites",8}");
        foreach (var o in organizations)
        {
            await output.WriteLineAsync($"{o.Name,-38} {o.Members,7} {o.Psychologists,4} {o.Patients,9} {o.Appointments,9} {o.ClinicalRecords,9} {o.Charges,9} {o.Payments,10} {o.Invitations,8}");
        }

        await output.WriteLineAsync($"{"Total",-38} {organizations.Sum(o => o.Members),7} {organizations.Sum(o => o.Psychologists),4} {organizations.Sum(o => o.Patients),9} {organizations.Sum(o => o.Appointments),9} {organizations.Sum(o => o.ClinicalRecords),9} {organizations.Sum(o => o.Charges),9} {organizations.Sum(o => o.Payments),10} {organizations.Sum(o => o.Invitations),8}");
        await output.WriteLineAsync();
    }
}
