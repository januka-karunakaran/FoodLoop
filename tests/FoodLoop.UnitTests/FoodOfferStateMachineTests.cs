using FoodLoop.Modules.Offers.Domain;

namespace FoodLoop.UnitTests;

public sealed class FoodOfferStateMachineTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AllEightSrsStatuses_ShouldBeDefinedAndTerminalStatesShouldHaveNoOutgoingTransitions()
    {
        var statuses = Enum.GetValues<FoodOfferStatus>();
        Assert.Equal(8, statuses.Length);

        var terminals = new[]
        {
            FoodOfferStatus.Completed,
            FoodOfferStatus.Expired,
            FoodOfferStatus.Cancelled,
            FoodOfferStatus.RemovedByModeration
        };

        foreach (var terminal in terminals)
        {
            Assert.True(FoodOfferLifecycleStateMachine.IsTerminal(terminal));
            Assert.Empty(FoodOfferLifecycleStateMachine.GetAllowedTransitions(terminal));

            foreach (var target in statuses)
            {
                Assert.False(FoodOfferLifecycleStateMachine.CanTransition(terminal, target));
                Assert.Throws<InvalidOperationException>(() =>
                    FoodOfferLifecycleStateMachine.EnsureCanTransition(terminal, target));
            }
        }
    }

    [Theory]
    [InlineData(FoodOfferStatus.Draft, FoodOfferStatus.Published, true)]
    [InlineData(FoodOfferStatus.Draft, FoodOfferStatus.Cancelled, true)]
    [InlineData(FoodOfferStatus.Draft, FoodOfferStatus.RemovedByModeration, true)]
    [InlineData(FoodOfferStatus.Draft, FoodOfferStatus.Completed, false)]
    [InlineData(FoodOfferStatus.Draft, FoodOfferStatus.Expired, false)]
    [InlineData(FoodOfferStatus.Published, FoodOfferStatus.PartiallyReserved, true)]
    [InlineData(FoodOfferStatus.Published, FoodOfferStatus.FullyReserved, true)]
    [InlineData(FoodOfferStatus.Published, FoodOfferStatus.Draft, false)]
    [InlineData(FoodOfferStatus.Published, FoodOfferStatus.Completed, false)]
    [InlineData(FoodOfferStatus.PartiallyReserved, FoodOfferStatus.Published, true)]
    [InlineData(FoodOfferStatus.PartiallyReserved, FoodOfferStatus.FullyReserved, true)]
    [InlineData(FoodOfferStatus.PartiallyReserved, FoodOfferStatus.Completed, true)]
    [InlineData(FoodOfferStatus.FullyReserved, FoodOfferStatus.PartiallyReserved, true)]
    [InlineData(FoodOfferStatus.FullyReserved, FoodOfferStatus.Published, true)]
    [InlineData(FoodOfferStatus.FullyReserved, FoodOfferStatus.Completed, true)]
    [InlineData(FoodOfferStatus.FullyReserved, FoodOfferStatus.Draft, false)]
    public void CanTransition_ShouldEnforceStateMachineRules(
        FoodOfferStatus from,
        FoodOfferStatus to,
        bool expected)
    {
        Assert.Equal(expected, FoodOfferLifecycleStateMachine.CanTransition(from, to));
    }

    [Fact]
    public void DynamicQuantityMutations_ShouldUpdateOfferLifecycleStatus()
    {
        var offer = FoodOffer.CreateDraft(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Lunch Boxes",
            "Prepared meals",
            FoodCategory.PreparedMeals,
            MeasurementUnit.Portion,
            10m,
            FixedNow);

        Assert.Equal(FoodOfferStatus.Draft, offer.Status);

        offer.Publish(FixedNow.AddMinutes(1));
        Assert.Equal(FoodOfferStatus.Published, offer.Status);

        offer.AllocateReservation(4m, FixedNow.AddMinutes(2));
        Assert.Equal(FoodOfferStatus.PartiallyReserved, offer.Status);

        offer.AllocateReservation(6m, FixedNow.AddMinutes(3));
        Assert.Equal(FoodOfferStatus.FullyReserved, offer.Status);

        offer.ReleaseReservation(6m, FixedNow.AddMinutes(4));
        Assert.Equal(FoodOfferStatus.PartiallyReserved, offer.Status);

        offer.ReleaseReservation(4m, FixedNow.AddMinutes(5));
        Assert.Equal(FoodOfferStatus.Published, offer.Status);

        offer.AllocateReservation(10m, FixedNow.AddMinutes(6));
        offer.MarkCollected(10m, FixedNow.AddMinutes(7));
        Assert.Equal(FoodOfferStatus.Completed, offer.Status);

        Assert.Throws<InvalidOperationException>(() => offer.Cancel(FixedNow.AddMinutes(8)));
    }
}
