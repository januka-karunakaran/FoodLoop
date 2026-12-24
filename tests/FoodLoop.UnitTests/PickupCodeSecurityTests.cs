using FoodLoop.Modules.Pickup.Application;
using FoodLoop.Modules.Pickup.Domain;
using FoodLoop.Modules.Pickup.Persistence;
using FoodLoop.SharedKernel;
using FoodLoop.SharedKernel.Contracts;

namespace FoodLoop.UnitTests;

public sealed class PickupCodeSecurityTests
{
    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset CurrentUtcNow { get; set; } = utcNow;
        public override DateTimeOffset GetUtcNow() => CurrentUtcNow;
    }

    private sealed class FakeClaimReader(AcceptedClaimForPickup claim) : IAcceptedClaimPickupReader
    {
        public Task<AcceptedClaimForPickup?> GetClaimForPickupAsync(Guid claimId, CancellationToken cancellationToken)
            => Task.FromResult<AcceptedClaimForPickup?>(claim);
    }

    private sealed class InMemoryPickupRepo(PickupCollection pickup) : IPickupRepository
    {
        public List<PickupAuditRecord> Audits { get; } = [];

        public Task<PickupCollection?> FindByIdAsync(Guid pickupId, CancellationToken cancellationToken)
            => Task.FromResult<PickupCollection?>(pickup.Id == pickupId ? pickup : null);

        public Task<PickupCollection?> FindByClaimIdAsync(Guid claimId, CancellationToken cancellationToken)
            => Task.FromResult<PickupCollection?>(pickup.ClaimId == claimId ? pickup : null);

        public Task<Result> CreateAsync(PickupCollection p, PickupAuditRecord auditRecord, CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());

        public async Task<Result<T>> ExecuteWithRowLockAsync<T>(
            Guid pickupId,
            Func<PickupCollection, CancellationToken, Task<Result<(T Value, PickupAuditRecord Audit)>>> action,
            CancellationToken cancellationToken)
        {
            var outcome = await action(pickup, cancellationToken);
            if (outcome.IsFailure)
            {
                return Result.Failure<T>(outcome.Error);
            }

            Audits.Add(outcome.Value.Audit);
            return Result.Success(outcome.Value.Value);
        }

        public async Task<Result<T>> ExecuteWithRowLockCommitAuditAsync<T>(
            Guid pickupId,
            Func<PickupCollection, CancellationToken, Task<(Result<T> Outcome, PickupAuditRecord? Audit)>> action,
            CancellationToken cancellationToken)
        {
            var (outcome, audit) = await action(pickup, cancellationToken);
            if (audit is not null)
            {
                Audits.Add(audit);
            }

            return outcome;
        }
    }

    [Fact]
    public void PickupCodeGenerator_ProducesSixDigitCodes_AndSaltedSha256Hashes()
    {
        var pickupA = Guid.NewGuid();
        var pickupB = Guid.NewGuid();

        var codes = Enumerable.Range(0, 10).Select(_ => PickupCodeGenerator.GenerateCode()).ToList();
        Assert.All(codes, c =>
        {
            Assert.Equal(PickupCodeGenerator.CodeLength, c.Length);
            Assert.All(c, ch => Assert.True(char.IsAsciiLetterUpper(ch) || char.IsAsciiDigit(ch)));
        });
        Assert.True(codes.Distinct().Count() > 1);

        var hashA = PickupCodeGenerator.HashCode(pickupA, codes[0]);
        var hashB = PickupCodeGenerator.HashCode(pickupB, codes[0]);
        Assert.NotEqual(codes[0], hashA);
        Assert.Equal(64, hashA.Length);
        Assert.NotEqual(hashA, hashB);
        Assert.True(PickupCodeGenerator.FixedTimeEquals(hashA, PickupCodeGenerator.HashCode(pickupA, codes[0])));
        Assert.False(PickupCodeGenerator.FixedTimeEquals(hashA, hashB));
    }

    [Fact]
    public async Task IssueAndVerifyPickupCode_EnforcesHashedStorage_OneTimeUse_Expiry_AndLockout()
    {
        var now = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var clock = new FixedTimeProvider(now);
        var claim = new AcceptedClaimForPickup(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 4m, "Loaf", now.AddHours(3), true, "Accepted");
        var pickup = PickupCollection.CreateScheduled(claim.ClaimId, claim.OfferId, claim.DonorOrganizationId, claim.RecipientOrganizationId, 4m, "Loaf", now, now.AddHours(3), now);
        var repo = new InMemoryPickupRepo(pickup);
        var service = new PickupService(new FakeClaimReader(claim), repo, clock);

        // 1. Issue code -> stores hash only, audit summary has no plaintext
        var issued = await service.IssuePickupCodeAsync(Guid.NewGuid(), pickup.Id, CancellationToken.None);
        Assert.True(issued.IsSuccess);
        Assert.NotNull(pickup.PickupCodeHash);
        Assert.NotEqual(issued.Value.Code, pickup.PickupCodeHash);
        Assert.DoesNotContain(issued.Value.Code, repo.Audits.Last().Summary);

        // 2. Five wrong attempts trigger lockout
        var wrongCode = issued.Value.Code == "000000" ? "999999" : "000000";
        for (var i = 1; i <= 4; i++)
        {
            var fail = await service.VerifyPickupCodeAsync(Guid.NewGuid(), pickup.Id, new VerifyPickupCodeRequest(wrongCode), CancellationToken.None);
            Assert.True(fail.IsFailure);
            Assert.Equal("pickup.invalid_code", fail.Error.Code);
            Assert.Equal(i, pickup.CodeFailedAttempts);
        }

        var locked = await service.VerifyPickupCodeAsync(Guid.NewGuid(), pickup.Id, new VerifyPickupCodeRequest(wrongCode), CancellationToken.None);
        Assert.True(locked.IsFailure);
        Assert.Equal("pickup.code_locked", locked.Error.Code);
        Assert.NotNull(pickup.CodeLockedUntilUtc);

        // Even valid code fails while locked
        var whileLocked = await service.VerifyPickupCodeAsync(Guid.NewGuid(), pickup.Id, new VerifyPickupCodeRequest(issued.Value.Code), CancellationToken.None);
        Assert.True(whileLocked.IsFailure);
        Assert.Equal("pickup.code_locked", whileLocked.Error.Code);

        // 3. Re-issue resets lockout, advance clock past expiry -> pickup.code_expired
        clock.CurrentUtcNow = now.AddMinutes(20);
        var reissued = await service.IssuePickupCodeAsync(Guid.NewGuid(), pickup.Id, CancellationToken.None);
        Assert.True(reissued.IsSuccess);

        clock.CurrentUtcNow = reissued.Value.ExpiresAtUtc.AddSeconds(1);
        var expired = await service.VerifyPickupCodeAsync(Guid.NewGuid(), pickup.Id, new VerifyPickupCodeRequest(reissued.Value.Code), CancellationToken.None);
        Assert.True(expired.IsFailure);
        Assert.Equal("pickup.code_expired", expired.Error.Code);

        // 4. Re-issue and verify valid code -> succeeds and consumes one-time code
        var finalIssue = await service.IssuePickupCodeAsync(Guid.NewGuid(), pickup.Id, CancellationToken.None);
        Assert.True(finalIssue.IsSuccess);

        var ok = await service.VerifyPickupCodeAsync(Guid.NewGuid(), pickup.Id, new VerifyPickupCodeRequest(finalIssue.Value.Code), CancellationToken.None);
        Assert.True(ok.IsSuccess);
        Assert.Null(pickup.PickupCodeHash);

        var replay = await service.VerifyPickupCodeAsync(Guid.NewGuid(), pickup.Id, new VerifyPickupCodeRequest(finalIssue.Value.Code), CancellationToken.None);
        Assert.True(replay.IsFailure);
        Assert.Equal("pickup.code_not_issued", replay.Error.Code);
    }
}
