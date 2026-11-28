using BeverageService.Api.Domain;

namespace BeverageService.Api.Tests;

public class TableSessionStateRulesTests
{
    [Fact]
    public void ActiveSessionCanBeClosedWithoutPendingIntervention()
    {
        Assert.True(TableSessionStateRules.CanClose(
            TableSessionStatus.Active,
            hasPendingManagerIntervention: false));
    }

    [Fact]
    public void ActiveSessionCannotBeClosedWithPendingIntervention()
    {
        Assert.False(TableSessionStateRules.CanClose(
            TableSessionStatus.Active,
            hasPendingManagerIntervention: true));
    }

    [Fact]
    public void ClosedSessionCannotBeClosedAgain()
    {
        Assert.False(TableSessionStateRules.CanClose(
            TableSessionStatus.Closed,
            hasPendingManagerIntervention: false));
    }
}
