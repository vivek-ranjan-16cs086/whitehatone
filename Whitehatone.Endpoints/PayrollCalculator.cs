using System.Globalization;

namespace Whitehatone.Endpoints;

public sealed record PayrollCalculationInput(
    decimal AnnualCtc,
    decimal PresentPaidDays,
    decimal WorkingDays,
    decimal UnpaidLeaveDays,
    decimal OvertimeHours,
    decimal OvertimeHourlyRate);

public sealed record PayrollCalculationResult(
    decimal MonthlyGross,
    decimal ProratedGross,
    decimal UnpaidLeaveDeduction,
    decimal OvertimePay,
    decimal NetPay,
    string CalculationJson);

public static class PayrollCalculator
{
    public static PayrollCalculationResult Calculate(PayrollCalculationInput input)
    {
        if (input.AnnualCtc < 0 || input.WorkingDays < 0 || input.PresentPaidDays < 0 ||
            input.UnpaidLeaveDays < 0 || input.OvertimeHours < 0 || input.OvertimeHourlyRate < 0)
            throw new AttendanceError("Payroll inputs cannot be negative.");
        if (input.WorkingDays == 0) throw new AttendanceError("Working days must be greater than zero.");
        if (input.PresentPaidDays + input.UnpaidLeaveDays > input.WorkingDays)
            throw new AttendanceError("Paid days and unpaid leave cannot exceed working days.");

        var monthlyGross = decimal.Round(input.AnnualCtc / 12m, 2, MidpointRounding.AwayFromZero);
        var dailyRate = input.WorkingDays == 0 ? 0m : monthlyGross / input.WorkingDays;
        var proratedGross = decimal.Round(dailyRate * input.PresentPaidDays, 2, MidpointRounding.AwayFromZero);
        var unpaidLeaveDeduction = decimal.Round(dailyRate * input.UnpaidLeaveDays, 2, MidpointRounding.AwayFromZero);
        var overtimePay = decimal.Round(input.OvertimeHours * input.OvertimeHourlyRate, 2, MidpointRounding.AwayFromZero);
        var netPay = decimal.Round(proratedGross - unpaidLeaveDeduction + overtimePay, 2, MidpointRounding.AwayFromZero);
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            annualCtc = input.AnnualCtc,
            monthlyGross,
            workingDays = input.WorkingDays,
            presentPaidDays = input.PresentPaidDays,
            unpaidLeaveDays = input.UnpaidLeaveDays,
            dailyRate,
            unpaidLeaveDeduction,
            overtimeHours = input.OvertimeHours,
            overtimePay,
            rounding = "Decimal AwayFromZero",
            currency = "INR"
        });
        return new(monthlyGross, proratedGross, unpaidLeaveDeduction, overtimePay, netPay, json);
    }
}
