using FoodLoop.Modules.Moderation.Application;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class ReportingReliabilityMetricsTests
{
    [Fact]
    public void CancellationAndNoShowMetrics_DocumentDenominators_AndHandleZeroDenominator()
    {
        var dto = new CancellationAndNoShowMetricsDto(
            0, 0, 0, 0, 0, null, null,
            "TotalClaimsCreatedInWindow",
            "TotalClaimsCreatedInWindow");

        Assert.Null(dto.CancellationRate);
        Assert.Null(dto.NoShowRate);
        Assert.Equal("TotalClaimsCreatedInWindow", dto.CancellationDenominator);
        Assert.Equal("TotalClaimsCreatedInWindow", dto.NoShowDenominator);
        Assert.Equal("TotalIssuesReportedInWindow", ModerationMetricsReadSource.ResolutionDenominatorName);
    }
}
