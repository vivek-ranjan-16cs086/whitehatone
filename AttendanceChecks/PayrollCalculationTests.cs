using Xunit;

namespace AttendanceChecks;

public sealed class PayrollCalculationTests
{
    [Fact]
    public void Prorates_monthly_salary()
    {
        var result = Whitehatone.Endpoints.PayrollCalculator.Calculate(
            new(120000m, 15m, 30m, 0m, 0m, 0m));
        Assert.Equal(10000m, result.MonthlyGross);
        Assert.Equal(5000m, result.ProratedGross);
    }

    [Fact]
    public void Applies_unpaid_leave_deduction()
    {
        var result = Whitehatone.Endpoints.PayrollCalculator.Calculate(
            new(120000m, 20m, 30m, 5m, 0m, 0m));
        Assert.Equal(1666.67m, result.UnpaidLeaveDeduction);
        Assert.Equal(5000m, result.NetPay);
    }

    [Fact]
    public void Adds_overtime_and_rounds_away_from_zero()
    {
        var result = Whitehatone.Endpoints.PayrollCalculator.Calculate(
            new(120000m, 30m, 30m, 0m, 2.5m, 333.334m));
        Assert.Equal(833.34m, result.OvertimePay);
        Assert.Equal(10833.34m, result.NetPay);
    }
}
