using PsicoSaaS.Application.Patients;

namespace PsicoSaaS.Tests.Unit;

public sealed class PatientRhythmEstimatorTests
{
    private static readonly DateTime Start = new(2026, 9, 1, 13, 0, 0, DateTimeKind.Utc);

    private static List<DateTime> Every(params int[] dayOffsets) => dayOffsets.Select(d => Start.AddDays(d)).ToList();

    [Fact]
    public void Fewer_than_three_sessions_give_no_estimate()
    {
        Assert.Null(PatientRhythmEstimator.Estimate([]));
        Assert.Null(PatientRhythmEstimator.Estimate(Every(0, 7)));
    }

    [Theory]
    [InlineData(new[] { 0, 7, 14, 21 }, PatientRhythm.Weekly)]
    [InlineData(new[] { 0, 14, 28, 42 }, PatientRhythm.Biweekly)]
    [InlineData(new[] { 0, 30, 61 }, PatientRhythm.Monthly)]
    public void Median_interval_defines_the_rhythm(int[] offsets, PatientRhythm expected) =>
        Assert.Equal(expected, PatientRhythmEstimator.Estimate(Every(offsets)));

    [Fact]
    public void A_single_skipped_week_does_not_change_a_weekly_rhythm()
    {
        // Intervalos 7, 14 (uma semana sem sessão), 7, 7: a mediana continua semanal.
        Assert.Equal(PatientRhythm.Weekly, PatientRhythmEstimator.Estimate(Every(0, 7, 21, 28, 35)));
    }

    [Fact]
    public void Only_the_most_recent_sessions_count_and_order_does_not_matter()
    {
        // Antigas, mensais; as 6 mais recentes, semanais (entregues fora de ordem).
        var dates = Every(-120, -90, -60, 0, 21, 7, 35, 14, 28);
        Assert.Equal(PatientRhythm.Weekly, PatientRhythmEstimator.Estimate(dates));
    }

    [Fact]
    public void Long_gaps_give_no_estimate() =>
        Assert.Null(PatientRhythmEstimator.Estimate(Every(0, 60, 120)));
}
