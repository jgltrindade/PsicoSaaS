using PsicoSaaS.Infrastructure.LocalData;

namespace PsicoSaaS.Api.Maintenance;

/// <summary>
/// <c>dotnet run --project src/PsicoSaaS.Api -- --verify-protected-data</c>: confere se todos os
/// registros clínicos, adendos, áudios, mapas mentais e suas imagens podem ser abertos com o key ring e as pastas configurados.
/// Imprime apenas contagens. Código de saída 0 = íntegro; 2 = há conteúdo ilegível ou ausente.
/// </summary>
internal static class ProtectedDataCommand
{
    public const string Switch = "--verify-protected-data";

    public static async Task<int> RunAsync(IServiceProvider services, TextWriter output)
    {
        await using var scope = services.CreateAsyncScope();
        var paths = scope.ServiceProvider.GetRequiredService<LocalDataPaths>();
        var report = await scope.ServiceProvider.GetRequiredService<ProtectedDataVerifier>().VerifyAsync(CancellationToken.None);

        await output.WriteLineAsync($"Pasta de dados: {paths.Root}");
        await output.WriteLineAsync($"Key ring:       {paths.Keys}");
        await output.WriteLineAsync($"Áudios:         {paths.Audio}");
        await output.WriteLineAsync($"Registros clínicos: {report.Records} (ilegíveis: {report.RecordsUnreadable})");
        await output.WriteLineAsync($"Adendos:            {report.Addenda} (ilegíveis: {report.AddendaUnreadable})");
        await output.WriteLineAsync($"Áudios:             {report.AudioFiles} (ausentes: {report.AudioMissing}, ilegíveis: {report.AudioUnreadable})");
        await output.WriteLineAsync($"Mapas mentais:      {report.MindMaps} (ilegíveis: {report.MindMapsUnreadable})");
        await output.WriteLineAsync($"Imagens dos mapas:  {report.MindMapImages} (ilegíveis: {report.MindMapImagesUnreadable})");
        await output.WriteLineAsync(report.IsHealthy
            ? "RESULTADO: OK — todo o conteúdo protegido pode ser aberto."
            : "RESULTADO: FALHA — há conteúdo que não pode ser aberto com este key ring/pasta (veja docs/seguranca-local.md).");

        return report.IsHealthy ? 0 : 2;
    }
}
