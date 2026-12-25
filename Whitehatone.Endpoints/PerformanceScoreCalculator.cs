namespace Whitehatone.Endpoints;

public sealed record PerformanceScoreInput(decimal Target, decimal Actual, decimal Weightage,
    string CalculationMethod);

public static class PerformanceScoreCalculator
{
    public static decimal Calculate(PerformanceScoreInput input)
    {
        if (input.Target < 0 || input.Actual < 0 || input.Weightage < 0)
            throw new AttendanceError("Performance values cannot be negative.");
        if (input.Target == 0 && input.CalculationMethod != "Qualitative")
            throw new AttendanceError("Target must be greater than zero for quantitative KPIs.");

        var achievement = input.CalculationMethod switch
        {
            "AchievementPercent" when input.Target > 0 => input.Actual / input.Target * 100m,
            "HigherIsBetter" when input.Target > 0 => input.Actual / input.Target * 100m,
            "LowerIsBetter" when input.Target > 0 => input.Actual == 0 ? 100m :
                Math.Min(100m, input.Target / input.Actual * 100m),
            "Qualitative" => input.Actual,
            _ => throw new AttendanceError("Unsupported KPI calculation method.")
        };
        return decimal.Round(Math.Max(0m, achievement) * input.Weightage / 100m, 4,
            MidpointRounding.AwayFromZero);
    }

    public static void ValidateWeights(IEnumerable<PerformanceAssignment> assignments)
    {
        var total = assignments.Sum(x => x.Weightage);
        if (total != 100m)
            throw new AttendanceError("Assigned KPI weightage must total 100.");
    }
}
