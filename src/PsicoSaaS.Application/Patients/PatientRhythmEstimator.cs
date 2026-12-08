namespace PsicoSaaS.Application.Patients;

/// <summary>
/// Estima o ritmo de acompanhamento pelo intervalo mediano entre as consultas realizadas mais recentes.
/// A mediana ignora uma falta ou um feriado isolado; com menos de 3 consultas não há estimativa.
/// </summary>
public static class PatientRhythmEstimator
{
    /// <summary>Quantas consultas realizadas, das mais recentes, entram na estimativa.</summary>
    public const int SampleSize = 6;

    public static PatientRhythm? Estimate(IReadOnlyList<DateTime> completedStarts)
    {
        ArgumentNullException.ThrowIfNull(completedStarts);
        var recent = completedStarts.OrderDescending().Take(SampleSize).ToList();
        if (recent.Count < 3)
        {
            return null;
        }

        var gaps = recent.Zip(recent.Skip(1), (later, earlier) => (later - earlier).TotalDays).Order().ToList();
        var middle = gaps.Count / 2;
        var median = gaps.Count % 2 == 1 ? gaps[middle] : (gaps[middle - 1] + gaps[middle]) / 2;

        return median switch
        {
            <= 10 => PatientRhythm.Weekly,
            <= 20 => PatientRhythm.Biweekly,
            <= 40 => PatientRhythm.Monthly,
            _ => null,
        };
    }
}
