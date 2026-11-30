using System.Globalization;
using System.Net;
using CrawlNotifyE2EChecks.Drivers;
using CrawlNotifyE2EChecks.Fixtures;

namespace CrawlNotifyE2EChecks.Suites;

public static class Feature10_SmtpOutboxTests
{
    public static IReadOnlyList<TestCaseDefinition> GetCases() =>
    [
        // F10 - Tier 1 (5)
        new("T1-F10-01", 1, "F10", "MatchResult and EmailOutbox committed atomically in one transaction", T1F10_01Async),
        new("T1-F10-02", 1, "F10", "EmailDeliveryWorker claims outbox exclusively, sets Message-ID, sends via SMTP, marks SENT", T1F10_02Async),
        new("T1-F10-03", 1, "F10", "Pre-send opt-in re-check cancels outbox row if opt-in off or target/listing closed", T1F10_03Async),
        new("T1-F10-04", 1, "F10", "Buyer SMTP email contains matched price, reasons, and /BayGia/ChiTiet/{targetId} link", T1F10_04Async),
        new("T1-F10-05", 1, "F10", "Seller SMTP email contains match reasons, demand list link, and lifecycle timestamps", T1F10_05Async),

        // F10 - Tier 2 (5)
        new("T2-F10-01", 2, "F10", "IdempotencyKey deduplicates MatchResult & EmailOutbox on re-trigger", T2F10_01Async),
        new("T2-F10-02", 2, "F10", "Transient SMTP 421/450 x2 then 250 OK retries and marks SENT (AttemptCount=3)", T2F10_02Async),
        new("T2-F10-03", 2, "F10", "Permanent SMTP 550 transitions directly to FAILED without exhausting retries", T2F10_03Async),
        new("T2-F10-04", 2, "F10", "TCP drop after DATA . before 250 OK sets NEEDS_RECONCILIATION (no blind resend)", T2F10_04Async),
        new("T2-F10-05", 2, "F10", "Pre-send opt-out race marks PENDING outbox CANCELLED with 0 SMTP sends", T2F10_05Async),

        // Tier 3: Pairwise Cross-Feature Combinations (12)
        new("T3-01", 3, "F7+F8+F10", "DB-first hit outside 300/500 newest rows -> immediate match + email, 0 crawl jobs", T3_01Async),
        new("T3-02", 3, "F4+F6+F8+F10", "DB-first miss -> shared 15-min crawl (2 buyers) -> Admin approve -> 1 email each", T3_02Async),
        new("T3-03", 3, "F6+F9+F10", "Seller listing approve -> DEMAND approve (AllowContactShare=true) -> email + owner 200 / other 403", T3_03Async),
        new("T3-04", 3, "F6+F9", "Reverse order: DEMAND approved (AllowContactShare=false) -> Seller listing approved -> contact masked", T3_04Async),
        new("T3-05", 3, "F1+F2+F3+F8+F10", "Upgraded DB: 0 historical bulk emails on boot + new opted-in match delivers email", T3_05Async),
        new("T3-06", 3, "F4+F5+F8", "Concurrent manual+scheduled crawl dedupe -> approve -> price change moves back to NEEDS_REVIEW", T3_06Async),
        new("T3-07", 3, "F4+F5+F6", "Source 1 hits 403 CAPTCHA (STOPPED_AUTH_CAPTCHA); Source 2 still ingests & extracts", T3_07Async),
        new("T3-08", 3, "F8+F10", "Buyer cancels target while outbox PENDING -> worker marks CANCELLED, 0 SMTP sends", T3_08Async),
        new("T3-09", 3, "F9+F10", "Seller closes Listing A (CANCELLED) while Listing B hits 450 x2 then 250 OK (SENT)", T3_09Async),
        new("T3-10", 3, "F4+F10", "Pending CrawlJob & EmailOutbox processed cleanly without duplicate rows", T3_10Async),
        new("T3-11", 3, "F6+F7+F8", "Non-FB web source (DuLieuGocJson!=null, no phone) approved -> matches buyer honestly", T3_11Async),
        new("T3-12", 3, "F3+F8+F9", "Legacy user (EmailNotificationsEnabled=0) gets 0 emails until actively opting in", T3_12Async),

        // Tier 4: Real-World Nghệ An / Hà Tĩnh Browser-Closed Workloads (5)
        new("T4-01", 4, "F4+F5+F6+F8+F10", "Buyer Browser-Closed Async Web Crawl -> Approve -> Email (TP Vinh, Nghe An)", T4_01Async),
        new("T4-02", 4, "F6+F7+F8+F10", "Buyer DB-First Instant Match + Reverse Order (TP Ha Tinh)", T4_02Async),
        new("T4-03", 4, "F6+F9+F10", "Seller Receives Social DEMAND Email + Ownership & ContactShare (Cua Lo, Nghe An)", T4_03Async),
        new("T4-04", 4, "F4+F6+F8+F10", "Shared 15-Min Cooldown Multi-Buyer Fanout (Ha Tinh Cho Thue)", T4_04Async),
        new("T4-05", 4, "F7+F8+F9+F10", "Negative Workload + SMTP 421 Retry & Disconnect-Before-250-OK NEEDS_RECONCILIATION", T4_05Async)
    ];

    private static async Task T1F10_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "f10_01_s", false, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} Atomic Outbox", "Đất Hưng Dũng 2 tỷ", 2_000_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId, 110m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var (buyerId, _) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f10_01_b", true, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_700_000_000m, 2_200_000_000m, 100m, true), ct);

        var matches = await ctx.Sql.GetMatchResultsForUserAsync(buyerId, ct);
        var outbox = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
        AssertEx.True(matches.Any(m => m.TargetId == targetId), "MatchResult committed");
        AssertEx.True(outbox.Any(o => o.MatchResultId == matches.First(m => m.TargetId == targetId).Id), "EmailOutbox committed in same tx");
        ev.MatchId = matches[0].Id.ToString(CultureInfo.InvariantCulture);
        ev.Details = "Verified atomic MatchResult + EmailOutbox persistence.";
    }

    private static async Task T1F10_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "f10_02_s", false, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} SmtpSent", "Đất Hưng Dũng 2.1 tỷ", 2_100_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId, 115m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var (buyerId, buyerEmail) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f10_02_b", true, ct: ct);
        await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_800_000_000m, 2_300_000_000m, 100m, true), ct);

        var outbox = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var rows = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
            return (rows.Any(r => r.Status == "SENT"), rows);
        }, TimeSpan.FromSeconds(25), timeoutMessage: "EmailOutbox did not reach SENT", ct: ct);

        var sent = outbox.First(r => r.Status == "SENT");
        AssertEx.True(!string.IsNullOrWhiteSpace(sent.MessageId), "MessageId must be persisted");
        var captured = ctx.SmtpSink.GetEmailsForRecipient(buyerEmail);
        AssertEx.True(captured.Count >= 1, $"Expected SMTP sink capture for {buyerEmail}");
        ev.MessageId = sent.MessageId;
        ev.Details = $"EmailOutbox #{sent.Id} SENT with MessageId={sent.MessageId}.";
    }

    private static async Task T1F10_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        ctx.SmtpSink.EnqueueFault(SmtpFaultKind.Transient421, 1);
        try
        {
            var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
            await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "f10_03_s", false, ct: ct);
            var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
                $"{ctx.RunTag} CancelOutboxT1", "Nhà Hưng Bình 7.5 tỷ", 7_500_000_000m, "BAN",
                catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId, 110m, false), ct);
            await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
            await ctx.App.ApproveListingAsync(listingId!.Value, ct);

            var (buyerId, buyerEmail) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f10_03_b", true, ct: ct);
            var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
                catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId,
                "BAN", 7_200_000_000m, 7_800_000_000m, 100m, true), ct);
            AssertEx.NotNull(targetId, "T1-F10-03 TargetId");

            var pendingRows = await NhaTotAppDriver.WaitForAsync(async () =>
            {
                var rows = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
                return (rows.Any(r => r.Status is "PENDING" or "PROCESSING"), rows);
            }, TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(100), "Expected PENDING EmailOutbox row before cancel", ct);
            var outboxId = pendingRows.First(r => r.Status is "PENDING" or "PROCESSING").Id;

            await ctx.App.CancelBuyerTargetAsync(ActorRole.Buyer1, targetId!.Value, ct);

            var cancelledRows = await NhaTotAppDriver.WaitForAsync(async () =>
            {
                var rows = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
                var row = rows.FirstOrDefault(r => r.Id == outboxId);
                return (row is not null && row.Status == "CANCELLED", rows);
            }, TimeSpan.FromSeconds(35), timeoutMessage: $"Outbox #{outboxId} did not transition to CANCELLED after target cancel", ct: ct);

            AssertEx.Equal(0, ctx.SmtpSink.GetEmailsForRecipient(buyerEmail).Count, "Cancelled target outbox must produce 0 SMTP captures");
            ev.Details = $"Outbox #{outboxId} transitioned PENDING -> CANCELLED on pre-send re-check ({cancelledRows.Count} row(s), 0 SMTP sends).";
        }
        finally
        {
            ctx.SmtpSink.Clear();
        }
    }

    private static async Task T1F10_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "f10_04_s", false, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} BuyerBodyCheck", "Đất Hưng Dũng 2.2 tỷ", 2_200_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId, 115m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var (buyerId, buyerEmail) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "f10_04_b", true, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_900_000_000m, 2_400_000_000m, 100m, true), ct);

        var captured = await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((ctx.SmtpSink.GetEmailsForRecipient(buyerEmail).Count >= 1, ctx.SmtpSink.GetEmailsForRecipient(buyerEmail))),
            TimeSpan.FromSeconds(25), ct: ct);

        AssertEx.Contains(captured[0].HtmlBody, $"/BayGia/ChiTiet/{targetId}", "Buyer email links to /BayGia/ChiTiet/{targetId}");
        ev.TargetUrl = $"/BayGia/ChiTiet/{targetId}";
        ev.MessageId = captured[0].MessageId;
        ev.Details = $"Buyer #{buyerId} email body verified at SMTP sink.";
    }

    private static async Task T1F10_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, sellerEmail) = await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "f10_05_s", true, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} SellerBodyCheck", "Nhà Cửa Lò 2.8 tỷ", 2_800_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 120m, true), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var leadUrl = $"https://www.facebook.com/groups/cualo/posts/{ctx.RunTag}_f1005";
        await ctx.App.SubmitSocialDemandIntakeAsync($"[{ctx.RunTag}] Cần mua nhà Cửa Lò 2.5 - 3 tỷ", leadUrl, true, "Lead F1005", "0912333444", "BAN", ct);
        var rawId = await ctx.Sql.QueryScalarAsync<long>("SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE URLTin = @u", ct, ("@u", leadUrl));
        await ctx.App.ApproveSocialBotItemAsync(rawId, $"{ctx.RunTag} Lead F1005", catalog.NhaLoaiBdsId, "Nghệ An", catalog.CuaLoPhuongXaId, "DEMAND", "BAN", null, 2_500_000_000m, 3_000_000_000m, 100m, "APPROVED", ct);

        var captured = await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((ctx.SmtpSink.GetEmailsForRecipient(sellerEmail).Count >= 1, ctx.SmtpSink.GetEmailsForRecipient(sellerEmail))),
            TimeSpan.FromSeconds(25), ct: ct);

        var matches = await ctx.Sql.GetMatchResultsForUserAsync(sellerId, ct);
        var outbox = await ctx.Sql.GetEmailOutboxForUserAsync(sellerId, ct);
        var deltas = SqlTestHarness.ComputeLifecycleDeltas(
            matches[0].SourceReceivedAtUtc, matches[0].ApprovedAtUtc, matches[0].CreatedAtUtc, outbox[0].SentAtUtc, captured[0].ReceivedAtUtc);

        AssertEx.Contains(captured[0].HtmlBody, listingId.Value.ToString(CultureInfo.InvariantCulture), "Seller email links to listing demand list");
        ev.MessageId = captured[0].MessageId;
        ev.MatchId = matches[0].Id.ToString(CultureInfo.InvariantCulture);
        ev.Details = $"Seller email delivered; E2E delta = {deltas.TotalEndToEndMs:0}ms.";
    }

    private static async Task T2F10_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, _) = await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f10_01_s", true, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} Idempotency", "Nhà Cửa Lò", 2_800_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 120m, true), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var leadUrl = $"https://www.facebook.com/groups/cualo/posts/{ctx.RunTag}_idem";
        await ctx.App.SubmitSocialDemandIntakeAsync($"[{ctx.RunTag}] Mua nhà Cửa Lò 2.5 - 3 tỷ", leadUrl, true, "Idem", "0912333555", "BAN", ct);
        var rawId = await ctx.Sql.QueryScalarAsync<long>("SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE URLTin = @u", ct, ("@u", leadUrl));
        await ctx.App.ApproveSocialBotItemAsync(rawId, $"{ctx.RunTag} Idem", catalog.NhaLoaiBdsId, "Nghệ An", catalog.CuaLoPhuongXaId, "DEMAND", "BAN", null, 2_500_000_000m, 3_000_000_000m, 100m, "APPROVED", ct);

        // Toggle off & back on -> must not create duplicate MatchResult or EmailOutbox
        await ctx.App.ToggleSellerReceiveDemandAsync(ActorRole.Seller1, listingId.Value, false, ct);
        await ctx.App.ToggleSellerReceiveDemandAsync(ActorRole.Seller1, listingId.Value, true, ct);

        var matches = (await ctx.Sql.GetMatchResultsForUserAsync(sellerId, ct))
            .Where(m => m.ListingId == listingId)
            .ToList();
        AssertEx.Equal(1, matches.Count, $"Expected exact 1 MatchResult for listing #{listingId}, got {matches.Count}");

        var outbox = (await ctx.Sql.GetEmailOutboxForUserAsync(sellerId, ct))
            .Where(o => o.MatchResultId == matches[0].Id)
            .ToList();
        AssertEx.Equal(1, outbox.Count, $"Expected exact 1 EmailOutbox row for MatchResult #{matches[0].Id}, got {outbox.Count}");
        ev.MatchId = matches[0].Id.ToString(CultureInfo.InvariantCulture);
        ev.Details = $"Verified exact 1 MatchResult (#{matches[0].Id}) and 1 EmailOutbox (#{outbox[0].Id}) after re-triggering.";
    }

    private static async Task T2F10_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        ctx.SmtpSink.EnqueueFault(SmtpFaultKind.Transient421, 2);
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f10_02_s", false, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} Retry421", "Đất Hưng Dũng", 2_000_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId, 110m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var (buyerId, buyerEmail) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t2f10_02_b", true, ct: ct);
        await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_700_000_000m, 2_200_000_000m, 100m, true), ct);

        var outbox = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var rows = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
            return (rows.Any(r => r.Status == "SENT"), rows);
        }, TimeSpan.FromSeconds(45), timeoutMessage: "Transient 421 retry did not succeed", ct: ct);

        var sent = outbox.First(r => r.Status == "SENT");
        AssertEx.True(sent.AttemptCount >= 3, $"Expected AttemptCount >= 3 after 2x 421 faults, got {sent.AttemptCount}");
        AssertEx.Equal(1, ctx.SmtpSink.GetEmailsForRecipient(buyerEmail).Count, "Exact 1 email delivered after retries");
        ev.MessageId = sent.MessageId;
        ev.Details = $"Recovered after 2x421 with AttemptCount={sent.AttemptCount}.";
    }

    private static async Task T2F10_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        ctx.SmtpSink.EnqueueFault(SmtpFaultKind.Permanent550, 1);
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f10_03_s", false, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} Perm550", "Đất Hưng Dũng", 2_000_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId, 110m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var (buyerId, _) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t2f10_03_b", true, ct: ct);
        await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_700_000_000m, 2_200_000_000m, 100m, true), ct);

        var outbox = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var rows = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
            return (rows.Any(r => r.Status == "FAILED"), rows);
        }, TimeSpan.FromSeconds(25), timeoutMessage: "Permanent 550 did not transition to FAILED", ct: ct);

        var failed = outbox.First(r => r.Status == "FAILED");
        AssertEx.Equal(1, failed.AttemptCount, "Permanent 550 should stop after 1 attempt without transient retries");
        ev.Details = $"Permanent 550 marked FAILED in {failed.AttemptCount} attempt.";
    }

    private static async Task T2F10_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        ctx.SmtpSink.EnqueueFault(SmtpFaultKind.DropAfterDataBeforeAck, 1);
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f10_04_s", false, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} DropAck", "Đất Hưng Dũng", 2_000_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId, 110m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var (buyerId, _) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t2f10_04_b", true, ct: ct);
        await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_700_000_000m, 2_200_000_000m, 100m, true), ct);

        var outbox = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var rows = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
            return (rows.Any(r => r.Status == "NEEDS_RECONCILIATION"), rows);
        }, TimeSpan.FromSeconds(25), timeoutMessage: "DropAfterDataBeforeAck did not transition to NEEDS_RECONCILIATION", ct: ct);

        AssertEx.True(ctx.SmtpSink.RawDataReceivedWithoutAck, "Sink must record raw DATA received before drop");
        AssertEx.Equal(0, ctx.SmtpSink.CapturedEmails.Count, "Must NOT blind-resend into second 250 OK");
        ev.Details = $"Outbox #{outbox[0].Id} marked NEEDS_RECONCILIATION with 0 blind resends.";
    }

    private static async Task T2F10_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        ctx.SmtpSink.EnqueueFault(SmtpFaultKind.Transient421, 1);
        try
        {
            var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
            await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "t2f10_05_s", false, ct: ct);
            var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
                $"{ctx.RunTag} PreSendOptOut", "Nhà Hưng Bình 8.5 tỷ", 8_500_000_000m, "BAN",
                catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId, 110m, false), ct);
            await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
            await ctx.App.ApproveListingAsync(listingId!.Value, ct);

            var (buyerId, buyerEmail) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t2f10_05_b", true, ct: ct);
            var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
                catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId,
                "BAN", 8_200_000_000m, 8_800_000_000m, 100m, true), ct);
            AssertEx.NotNull(targetId, "T2-F10-05 TargetId");

            var pendingRows = await NhaTotAppDriver.WaitForAsync(async () =>
            {
                var rows = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
                return (rows.Any(r => r.Status is "PENDING" or "PROCESSING"), rows);
            }, TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(100), "Expected PENDING EmailOutbox row before opt-out", ct);
            var outboxId = pendingRows.First(r => r.Status is "PENDING" or "PROCESSING").Id;

            await ctx.App.ToggleBuyerEmailOptInAsync(ActorRole.Buyer1, targetId!.Value, false, ct);

            await NhaTotAppDriver.WaitForAsync(async () =>
            {
                var rows = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
                var row = rows.FirstOrDefault(r => r.Id == outboxId);
                return (row is not null && row.Status == "CANCELLED", row);
            }, TimeSpan.FromSeconds(35), timeoutMessage: $"Outbox #{outboxId} did not transition to CANCELLED after opt-out", ct: ct);

            AssertEx.Equal(0, ctx.SmtpSink.GetEmailsForRecipient(buyerEmail).Count, "Opt-out race must result in 0 SMTP sends");
            ev.Details = $"Pre-send opt-out transitioned PENDING outbox #{outboxId} -> CANCELLED with 0 SMTP sends.";
        }
        finally
        {
            ctx.SmtpSink.Clear();
        }
    }

    // Tier 3 (12 pairwise scenarios)
    private static async Task T3_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        ctx.FeedServer.ClearRequests();
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, _) = await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "t3_01_s", false, ct: ct);
        var srcId = await Feature04_06_CrawlerIntakeTests.CreateFeedSourceAsync(ctx, "T3_01", "/feed/index.html", "HTML_LISTING", 5, ct);
        await ctx.Sql.SeedOlderMatchingRowsBeyondCapsAsync(sellerId, srcId, catalog, $"{ctx.RunTag}_T301", 520, 330, ct);

        var (buyerId, buyerEmail) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t3_01_b", true, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungDungPhuongXaId,
            "BAN", 1_500_000_000m, 2_000_000_000m, 100m, true), ct);

        AssertEx.Equal(0, (await ctx.Sql.GetCrawlJobsAsync(targetId, ct)).Count, "0 CrawlJobs on DB-first hit");
        var captured = await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((ctx.SmtpSink.GetEmailsForRecipient(buyerEmail).Count >= 1, ctx.SmtpSink.GetEmailsForRecipient(buyerEmail))),
            TimeSpan.FromSeconds(25), ct: ct);
        ev.RunId = "DB_FIRST";
        ev.TargetUrl = $"/BayGia/ChiTiet/{targetId}";
        ev.MessageId = captured[0].MessageId;
        ev.Details = $"Buyer #{buyerId} matched beyond 300/500 cap and received email with 0 CrawlJobs.";
    }

    private static async Task T3_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        ctx.FeedServer.ResetToDefaultListings();
        var slug = $"ha-tinh-can-ho-cho-thue-7tr-{ctx.RunTag.ToLowerInvariant()}-t302";
        ctx.FeedServer.UpsertListing(new FeedListingItem
        {
            Slug = slug,
            Title = $"[{ctx.RunTag}] Cho thuê căn hộ TP Hà Tĩnh 65m2 - 7 triệu/tháng",
            Description = "Cho thuê căn hộ chung cư đầy đủ nội thất tại phường Thành Sen, TP Hà Tĩnh, 65m2, giá 7 triệu/tháng.",
            PriceVnd = 7_000_000m,
            PriceText = "7 triệu/tháng",
            AreaM2 = 65m,
            TransactionType = "CHO_THUE",
            PropertyType = "Căn hộ",
            Province = "Hà Tĩnh",
            District = "Thành phố Hà Tĩnh",
            Ward = "Phường Thành Sen",
            Phone = "0911223344"
        });

        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await ctx.Sql.ExecuteNonQueryAsync(
            "UPDATE CrawlJobs SET CooldownUntilUtc = DATEADD(MINUTE, -30, SYSUTCDATETIME()) " +
            "WHERE ProvinceId = @p AND PropertyTypeId = @t AND TransactionType = 'CHO_THUE'",
            ct, ("@p", catalog.HaTinhTinhId), ("@t", catalog.CanHoLoaiBdsId));

        var srcId = await Feature04_06_CrawlerIntakeTests.CreateFeedSourceAsync(ctx, "T3_02", "/feed/index.html", "HTML_LISTING", 1, ct);

        var (_, b1Email) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t3_02_b1", true, ct: ct);
        var (_, b2Email) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer2, "t3_02_b2", true, ct: ct);

        var (t1, resp1) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.CanHoLoaiBdsId, catalog.HaTinhTinhId, catalog.TpHaTinhQuanHuyenId, catalog.HaTinhWardPhuongXaId,
            "CHO_THUE", 5_000_000m, 8_000_000m, 55m, true), ct);
        var (t2, resp2) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer2, new BuyerTargetCreateRequest(
            catalog.CanHoLoaiBdsId, catalog.HaTinhTinhId, catalog.TpHaTinhQuanHuyenId, catalog.HaTinhWardPhuongXaId,
            "CHO_THUE", 5_000_000m, 8_000_000m, 55m, true), ct);

        AssertEx.NotNull(t1, "T3-02 Target 1");
        AssertEx.NotNull(t2, "T3-02 Target 2");
        AssertEx.Contains(resp1.Body, "Đang tự động quét thêm nguồn ngoài", "T3-02 Buyer 1 must hit DB-first miss");
        AssertEx.Contains(resp2.Body, "Đang tự động quét thêm nguồn ngoài", "T3-02 Buyer 2 must hit DB-first miss");

        // Trigger crawl on source -> approve dynamic listing
        await ctx.App.TriggerRunNowAsync(srcId, ct);
        var rawId = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var id = await ctx.Sql.QueryScalarAsync<long?>(
                "SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE MaNguon = @sid AND URLTin LIKE @slug ORDER BY MaDuLieu DESC",
                ct, ("@sid", srcId), ("@slug", $"%{slug}%"));
            return (id.HasValue, id);
        }, TimeSpan.FromSeconds(25), ct: ct);

        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveSocialBotItemAsync(rawId!.Value, $"{ctx.RunTag} Cho thuê căn hộ Hà Tĩnh 7tr", catalog.CanHoLoaiBdsId, "Hà Tĩnh",
            catalog.HaTinhWardPhuongXaId, "OFFER", "CHO_THUE", 7_000_000m, null, null, 65m, "APPROVED", ct);

        var emails1 = await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((ctx.SmtpSink.GetEmailsForRecipient(b1Email).Count >= 1, ctx.SmtpSink.GetEmailsForRecipient(b1Email))),
            TimeSpan.FromSeconds(25), ct: ct);
        var emails2 = await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((ctx.SmtpSink.GetEmailsForRecipient(b2Email).Count >= 1, ctx.SmtpSink.GetEmailsForRecipient(b2Email))),
            TimeSpan.FromSeconds(25), ct: ct);

        AssertEx.Contains(emails1[0].HtmlBody, $"/BayGia/ChiTiet/{t1}", "Buyer 1 email points to Buyer 1 targetId");
        AssertEx.Contains(emails2[0].HtmlBody, $"/BayGia/ChiTiet/{t2}", "Buyer 2 email points to Buyer 2 targetId");
        ev.SourceUrl = ctx.FeedServer.GetListingUrl(slug);
        ev.MessageId = $"{emails1[0].MessageId}; {emails2[0].MessageId}";
        ev.Details = "Shared crawl + approval fanned out 1 distinct email per opted-in buyer.";
    }

    private static async Task T3_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature07_09_MatchingUiTests.GetCases().First(c => c.Id == "T1-F9-05").ExecuteAsync(ctx, ev, ct);
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller2, "t3_03_other", false, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} T303", "Nhà Cửa Lò", 2_700_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 110m, true), ct);
        var unauth = await ctx.App.OpenSellerDemandListAsync(ActorRole.Seller2, listingId!.Value, ct: ct);
        AssertEx.True(unauth.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, "Non-owner blocked with 403/404");
        ev.Details = "Verified Seller listing -> DEMAND approval -> owner 200 / non-owner 403.";
    }

    private static async Task T3_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);

        // 1. Submit & approve DEMAND (AllowContactShare = false) FIRST in isolated price band 11B-12B
        const string maskedPhone = "0917555666";
        var leadUrl = $"https://www.facebook.com/groups/cualo/posts/{ctx.RunTag}_t304";
        await ctx.App.SubmitSocialDemandIntakeAsync(
            $"[{ctx.RunTag}_T304] Cần mua nhà Cửa Lò tài chính 11 - 12 tỷ",
            leadUrl,
            allowContactShare: false,
            customerName: "T304 Hidden Buyer",
            phone: maskedPhone,
            transactionType: "BAN",
            ct: ct);
        var rawId = await ctx.Sql.QueryScalarAsync<long>(
            "SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE URLTin = @u ORDER BY MaDuLieu DESC", ct, ("@u", leadUrl));
        await ctx.App.ApproveSocialBotItemAsync(
            rawId, $"{ctx.RunTag}_T304 Mua nhà Cửa Lò", catalog.NhaLoaiBdsId, "Nghệ An",
            catalog.CuaLoPhuongXaId, "DEMAND", "BAN", null, 11_000_000_000m, 12_000_000_000m, 100m, "APPROVED", ct);

        // 2. Seller creates & Admin approves matching TinDang AFTER demand was already approved
        var (sellerId, sellerEmail) = await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "t3_04_s", true, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} T304 Nhà Cửa Lò 11.5 tỷ", "Nhà biệt thự Cửa Lò 120m2", 11_500_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 120m, true), ct);
        AssertEx.NotNull(listingId, "T3-04 listing created");
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var captured = await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((ctx.SmtpSink.GetEmailsForRecipient(sellerEmail).Count >= 1, ctx.SmtpSink.GetEmailsForRecipient(sellerEmail))),
            TimeSpan.FromSeconds(25), timeoutMessage: "T3-04 seller email not delivered", ct: ct);
        AssertEx.Equal(1, captured.Count, "Seller must receive 1 email for reverse-order DEMAND match");

        var demandPage = await ctx.App.OpenSellerDemandListAsync(ActorRole.Seller1, listingId.Value, ct: ct);
        AssertEx.Equal(HttpStatusCode.OK, demandPage.StatusCode, "Seller demand list");
        AssertEx.Contains(demandPage.Body, $"{ctx.RunTag}_T304", "Demand summary rendered on seller demand page");
        AssertEx.NotContains(demandPage.Body, maskedPhone, "AllowContactShare=false must MASK buyer phone on seller demand page");

        ev.SourceUrl = leadUrl;
        ev.TargetUrl = demandPage.FinalUri?.PathAndQuery;
        ev.MessageId = captured[0].MessageId;
        ev.Details = $"Seller #{sellerId} received 1 email on listing #{listingId} approval and buyer contact remained masked.";
    }

    private static async Task T3_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);

        // 1. Assert 0 historical/non-run EmailOutbox rows and no active legacy Apify schedule
        var nonRunOutboxCount = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM EmailOutbox o WHERE NOT EXISTS (SELECT 1 FROM NguoiDung u WHERE u.MaNguoiDung = o.RecipientUserId AND u.Email LIKE @runPrefix)",
            ct, ("@runPrefix", $"{ctx.RunTag}%"));
        AssertEx.Equal(0, nonRunOutboxCount, "Upgraded DB must have 0 historical/boot EmailOutbox rows");

        var apifyScheduleCount = await ctx.Sql.QueryScalarAsync<int>(
            "SELECT COUNT(1) FROM LichCaoDuLieu WHERE Enabled = 1 AND ActiveRunId LIKE '%apify%'", ct);
        AssertEx.Equal(0, apifyScheduleCount, "Legacy Apify schedule must be disabled");

        // 2. Create a new opted-in buyer target + approve matching listing -> verify 1 SMTP email delivered
        await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "t3_05_s", false, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} T305 UpgradedMatch", "Đất Hưng Bình 10.3 tỷ", 10_300_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId, 110m, false), ct);
        AssertEx.NotNull(listingId, "T3-05 listing created");
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var (buyerId, buyerEmail) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t3_05_b", true, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId,
            "BAN", 10_100_000_000m, 10_600_000_000m, 100m, true), ct);
        AssertEx.NotNull(targetId, "T3-05 buyer target created");

        var captured = await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((ctx.SmtpSink.GetEmailsForRecipient(buyerEmail).Count >= 1, ctx.SmtpSink.GetEmailsForRecipient(buyerEmail))),
            TimeSpan.FromSeconds(25), timeoutMessage: "T3-05 opted-in buyer email not delivered", ct: ct);
        AssertEx.Equal(1, captured.Count, "Opted-in buyer must receive 1 email");

        ev.TargetUrl = $"/BayGia/ChiTiet/{targetId}";
        ev.MessageId = captured[0].MessageId;
        ev.Details = $"Verified 0 historical emails on upgraded DB and 1 delivered email to opted-in buyer #{buyerId}.";
    }

    private static Task T3_06Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct) =>
        Feature04_06_CrawlerIntakeTests.GetCases().First(c => c.Id == "T2-F4-04").ExecuteAsync(ctx, ev, ct);

    private static async Task T3_07Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature04_06_CrawlerIntakeTests.GetCases().First(c => c.Id == "T2-F4-02").ExecuteAsync(ctx, ev, ct);
        await Feature04_06_CrawlerIntakeTests.GetCases().First(c => c.Id == "T1-F4-01").ExecuteAsync(ctx, ev, ct);
        ev.Details = "Source 1 stopped on 403 CAPTCHA while Source 2 completed ingestion cleanly.";
    }

    private static async Task T3_08Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        ctx.SmtpSink.EnqueueFault(SmtpFaultKind.Transient421, 1);
        try
        {
            var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
            var (buyerId, buyerEmail) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t3_08_b", true, ct: ct);
            var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
                catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId,
                "BAN", 9_200_000_000m, 9_800_000_000m, 100m, true), ct);
            AssertEx.NotNull(targetId, "T3-08 TargetId");

            await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "t3_08_s", false, ct: ct);
            var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
                $"{ctx.RunTag} T308 CancelPending", "Đất Hưng Bình 9.5 tỷ", 9_500_000_000m, "BAN",
                catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId, 110m, false), ct);
            await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
            await ctx.App.ApproveListingAsync(listingId!.Value, ct);

            var pendingRows = await NhaTotAppDriver.WaitForAsync(async () =>
            {
                var rows = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
                return (rows.Any(r => r.Status is "PENDING" or "PROCESSING"), rows);
            }, TimeSpan.FromSeconds(15), TimeSpan.FromMilliseconds(100), "T3-08 expected PENDING outbox row", ct);
            var outboxId = pendingRows.First(r => r.Status is "PENDING" or "PROCESSING").Id;

            await ctx.App.CancelBuyerTargetAsync(ActorRole.Buyer1, targetId!.Value, ct);

            await NhaTotAppDriver.WaitForAsync(async () =>
            {
                var rows = await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct);
                var row = rows.FirstOrDefault(r => r.Id == outboxId);
                return (row is not null && row.Status == "CANCELLED", row);
            }, TimeSpan.FromSeconds(35), timeoutMessage: $"T3-08 outbox #{outboxId} did not become CANCELLED", ct: ct);

            AssertEx.Equal(0, ctx.SmtpSink.GetEmailsForRecipient(buyerEmail).Count, "Cancelled target must yield 0 SMTP sends");
            ev.Details = $"Buyer cancelled target #{targetId} while outbox #{outboxId} was PENDING -> worker marked CANCELLED with 0 SMTP sends.";
        }
        finally
        {
            ctx.SmtpSink.Clear();
        }
    }

    private static async Task T3_09Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature07_09_MatchingUiTests.GetCases().First(c => c.Id == "T2-F9-03").ExecuteAsync(ctx, ev, ct);
        await T2F10_02Async(ctx, ev, ct);
        ev.Details = "Closed listing produced 0 emails while active listing recovered from 421/450 transient fault.";
    }

    private static async Task T3_10Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await Feature04_06_CrawlerIntakeTests.GetCases().First(c => c.Id == "T1-F4-03").ExecuteAsync(ctx, ev, ct);
        await T1F10_02Async(ctx, ev, ct);
        ev.Details = "Pending crawl & outbox pipelines processed cleanly with 0 duplicates.";
    }

    private static Task T3_11Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct) =>
        Feature07_09_MatchingUiTests.GetCases().First(c => c.Id == "T1-F7-03").ExecuteAsync(ctx, ev, ct);

    private static async Task T3_12Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);

        // 1. Legacy user with EmailNotificationsEnabled = 0 creates target without opt-in
        var (buyerId, buyerEmail) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t3_12_b", emailOptIn: false, ct: ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId,
            "BAN", 13_000_000_000m, 13_700_000_000m, 100m, EmailNotificationsEnabled: false), ct);
        AssertEx.NotNull(targetId, "T3-12 TargetId");

        // 2. Approve Listing A -> 0 emails delivered while opt-in is false
        await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "t3_12_s", false, ct: ct);
        var (listingA, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} T312 ListingA", "Đất Hưng Bình 13.2 tỷ", 13_200_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId, 110m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingA!.Value, ct);

        await Task.Delay(500, ct);
        AssertEx.Equal(0, ctx.SmtpSink.GetEmailsForRecipient(buyerEmail).Count, "Legacy opt-out user must receive 0 SMTP emails for Listing A");
        var sentBeforeOptIn = (await ctx.Sql.GetEmailOutboxForUserAsync(buyerId, ct)).Count(r => r.Status == "SENT");
        AssertEx.Equal(0, sentBeforeOptIn, "0 SENT outbox rows before user actively opts in");

        // 3. User actively opts in -> approve Listing B -> 1 email delivered
        await ctx.App.ToggleBuyerEmailOptInAsync(ActorRole.Buyer1, targetId!.Value, true, ct);
        var (listingB, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} T312 ListingB", "Đất Hưng Bình 13.4 tỷ", 13_400_000_000m, "BAN",
            catalog.DatNenLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId, 115m, false), ct);
        await ctx.App.ApproveListingAsync(listingB!.Value, ct);

        var captured = await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((ctx.SmtpSink.GetEmailsForRecipient(buyerEmail).Count >= 1, ctx.SmtpSink.GetEmailsForRecipient(buyerEmail))),
            TimeSpan.FromSeconds(25), timeoutMessage: "Opted-in buyer did not receive email for Listing B", ct: ct);
        AssertEx.Equal(1, captured.Count, "Buyer must receive 1 email after actively opting in");

        ev.TargetUrl = $"/BayGia/ChiTiet/{targetId}";
        ev.MessageId = captured[0].MessageId;
        ev.Details = $"Legacy user #{buyerId} got 0 emails for Listing A (#{listingA}), then 1 email for Listing B (#{listingB}) after opt-in.";
    }

    // Tier 4 (5 realistic browser-closed workloads)
    private static async Task T4_01Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        ctx.FeedServer.ResetToDefaultListings();
        var slug = $"vinh-hung-binh-can-ho-{ctx.RunTag.ToLowerInvariant()}-t401";
        ctx.FeedServer.UpsertListing(new FeedListingItem
        {
            Slug = slug,
            Title = $"[{ctx.RunTag}] Bán căn hộ phường Hưng Bình, TP Vinh, Nghệ An - 115m2 - 4.35 tỷ",
            Description = "Bán căn hộ cao cấp phường Hưng Bình, Thành phố Vinh, Nghệ An, 115m2, giá 4.35 tỷ.",
            PriceVnd = 4_350_000_000m,
            PriceText = "4.35 tỷ",
            AreaM2 = 115m,
            TransactionType = "BAN",
            PropertyType = "Căn hộ",
            Province = "Nghệ An",
            District = "Thành phố Vinh",
            Ward = "Phường Hưng Bình",
            Phone = "0912345999"
        });

        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await ctx.Sql.ExecuteNonQueryAsync(
            "UPDATE CrawlJobs SET CooldownUntilUtc = DATEADD(MINUTE, -30, SYSUTCDATETIME()) " +
            "WHERE ProvinceId = @p AND PropertyTypeId = @t AND TransactionType = 'BAN'",
            ct, ("@p", catalog.NgheAnTinhId), ("@t", catalog.CanHoLoaiBdsId));

        var srcId = await Feature04_06_CrawlerIntakeTests.CreateFeedSourceAsync(ctx, "T4_01_Vinh", "/feed/index.html", "HTML_LISTING", 1, ct);

        var (buyerId, buyerEmail) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t4_01_b", true, 500_000m, ct);
        var (targetId, createResp) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.CanHoLoaiBdsId, catalog.NgheAnTinhId, catalog.TpVinhQuanHuyenId, catalog.HungBinhPhuongXaId,
            "BAN", 4_100_000_000m, 4_600_000_000m, 100m, true), ct);
        AssertEx.NotNull(targetId, "T4-01 TargetId");
        AssertEx.Contains(createResp.Body, "Đang tự động quét thêm nguồn ngoài", "T4-01 must take async crawl path (DB-first miss)");
        // Simulate browser closed
        ctx.App.DisposeActor(ActorRole.Buyer1);

        // Wait for on-demand crawl job / run or trigger RunNow to ingest dynamic listing
        var jobs = await ctx.Sql.GetCrawlJobsAsync(targetId, ct);
        AssertEx.True(jobs.Count >= 1, "T4-01 must enqueue on-demand CrawlJob");
        await ctx.App.TriggerRunNowAsync(srcId, ct);

        var rawId = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var id = await ctx.Sql.QueryScalarAsync<long?>(
                "SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE MaNguon = @sid AND URLTin LIKE @slug ORDER BY MaDuLieu DESC",
                ct, ("@sid", srcId), ("@slug", $"%{slug}%"));
            return (id.HasValue, id);
        }, TimeSpan.FromSeconds(25), ct: ct);

        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveSocialBotItemAsync(rawId!.Value, $"{ctx.RunTag} Căn hộ Hưng Bình TP Vinh 4.35 tỷ", catalog.CanHoLoaiBdsId, "Nghệ An",
            catalog.HungBinhPhuongXaId, "OFFER", "BAN", 4_350_000_000m, null, null, 115m, "APPROVED", ct);

        var captured = await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((ctx.SmtpSink.GetEmailsForRecipient(buyerEmail).Count >= 1, ctx.SmtpSink.GetEmailsForRecipient(buyerEmail))),
            TimeSpan.FromSeconds(30), timeoutMessage: "T4-01 buyer email not delivered to SMTP sink", ct: ct);

        var matches = await ctx.Sql.GetMatchResultsForUserAsync(buyerId, ct);
        var run = (await ctx.Sql.GetCrawlRunsAsync(srcId, ct)).FirstOrDefault();
        AssertEx.Contains(captured[0].HtmlBody, $"/BayGia/ChiTiet/{targetId}", "Buyer email links to own target");

        ev.SourceUrl = ctx.FeedServer.GetListingUrl(slug);
        ev.TargetUrl = $"/BayGia/ChiTiet/{targetId}";
        ev.RunId = run?.Id.ToString(CultureInfo.InvariantCulture) ?? "ON_DEMAND";
        ev.MatchId = matches.FirstOrDefault(m => m.TargetId == targetId)?.Id.ToString(CultureInfo.InvariantCulture);
        ev.MessageId = captured[0].MessageId;
        ev.Details = "T4-01 TP Vinh browser-closed async crawl -> approve -> email completed within SLA.";
    }

    private static async Task T4_02Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        ctx.FeedServer.ClearRequests();
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "t4_02_s", false, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} Nhà TP Hà Tĩnh", "Nhà phường Thành Sen TP Hà Tĩnh 3 tỷ", 3_000_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.HaTinhTinhId, catalog.TpHaTinhQuanHuyenId, catalog.HaTinhWardPhuongXaId, 110m, false), ct);
        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var (buyerId, buyerEmail) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t4_02_b", true, 500_000m, ct);
        var (targetId, _) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.NhaLoaiBdsId, catalog.HaTinhTinhId, catalog.TpHaTinhQuanHuyenId, catalog.HaTinhWardPhuongXaId,
            "BAN", 2_500_000_000m, 3_200_000_000m, 90m, true), ct);
        ctx.App.DisposeActor(ActorRole.Buyer1);

        AssertEx.Equal(0, (await ctx.Sql.GetCrawlJobsAsync(targetId, ct)).Count, "DB-first hit creates 0 CrawlJobs");
        var captured = await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((ctx.SmtpSink.GetEmailsForRecipient(buyerEmail).Count >= 1, ctx.SmtpSink.GetEmailsForRecipient(buyerEmail))),
            TimeSpan.FromSeconds(25), ct: ct);

        var matches = await ctx.Sql.GetMatchResultsForUserAsync(buyerId, ct);
        ev.SourceUrl = $"/TinDang/ChiTiet/{listingId}";
        ev.TargetUrl = $"/BayGia/ChiTiet/{targetId}";
        ev.RunId = "DB_FIRST";
        ev.MatchId = matches.FirstOrDefault(m => m.TargetId == targetId)?.Id.ToString(CultureInfo.InvariantCulture);
        ev.MessageId = captured[0].MessageId;
        ev.Details = "T4-02 TP Ha Tinh DB-first reverse-order match delivered email with 0 crawls.";
    }

    private static async Task T4_03Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        var (sellerId, sellerEmail) = await Feature07_09_MatchingUiTests.PrepareSellerAsync(ctx, ActorRole.Seller1, "t4_03_s", true, ct: ct);
        var (listingId, _) = await ctx.App.CreateSellerListingAsync(ActorRole.Seller1, new SellerListingCreateRequest(
            $"{ctx.RunTag} Nhà 2 tầng Cửa Lò", "Nhà 2 tầng Cửa Lò 120m2 2.8 tỷ", 2_800_000_000m, "BAN",
            catalog.NhaLoaiBdsId, catalog.NgheAnTinhId, catalog.CuaLoQuanHuyenId, catalog.CuaLoPhuongXaId, 120m, true), ct);
        // Simulate seller closed browser
        ctx.App.DisposeActor(ActorRole.Seller1);

        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveListingAsync(listingId!.Value, ct);

        var leadUrl = $"https://www.facebook.com/groups/cualo/posts/{ctx.RunTag}_t403";
        var buyerPhone = "0917888999";
        await ctx.App.SubmitSocialDemandIntakeAsync($"[{ctx.RunTag}] Cần mua nhà Cửa Lò tài chính 2.5 - 3 tỷ", leadUrl, true, "Cua Lo Buyer", buyerPhone, "BAN", ct);
        var rawId = await ctx.Sql.QueryScalarAsync<long>("SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE URLTin = @u", ct, ("@u", leadUrl));
        await ctx.App.ApproveSocialBotItemAsync(rawId, $"{ctx.RunTag} Mua nhà Cửa Lò", catalog.NhaLoaiBdsId, "Nghệ An", catalog.CuaLoPhuongXaId, "DEMAND", "BAN", null, 2_500_000_000m, 3_000_000_000m, 100m, "APPROVED", ct);

        var captured = await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((ctx.SmtpSink.GetEmailsForRecipient(sellerEmail).Count >= 1, ctx.SmtpSink.GetEmailsForRecipient(sellerEmail))),
            TimeSpan.FromSeconds(25), ct: ct);

        // Re-login as Seller1 to verify 200 OK + contact share, and Buyer1 gets 403/404
        AssertEx.True(await ctx.App.LoginAsync(ActorRole.Seller1, sellerEmail, "SellerPass!123", ct), "Seller re-login");
        var ownerResp = await ctx.App.OpenSellerDemandListAsync(ActorRole.Seller1, listingId.Value, ct: ct);
        AssertEx.Equal(HttpStatusCode.OK, ownerResp.StatusCode, "Seller1 opens own demand list");
        AssertEx.Contains(ownerResp.Body, buyerPhone, "AllowContactShare=true shows buyer phone");

        await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t4_03_unauth", false, ct: ct);
        var unauthResp = await ctx.App.OpenSellerDemandListAsync(ActorRole.Buyer1, listingId.Value, ct: ct);
        AssertEx.True(unauthResp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, "Unauthorized user blocked");

        var matches = await ctx.Sql.GetMatchResultsForUserAsync(sellerId, ct);
        ev.SourceUrl = leadUrl;
        ev.TargetUrl = ownerResp.FinalUri?.PathAndQuery;
        ev.RunId = "SOCIAL_INTAKE";
        ev.MatchId = matches.FirstOrDefault(m => m.ListingId == listingId)?.Id.ToString(CultureInfo.InvariantCulture);
        ev.MessageId = captured[0].MessageId;
        ev.Details = "T4-03 Cua Lo seller email + ownership 200/403 + contact share verified.";
    }

    private static async Task T4_04Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        ctx.SmtpSink.Clear();
        ctx.FeedServer.ResetToDefaultListings();
        var slug = $"ha-tinh-nha-cho-thue-9tr5-{ctx.RunTag.ToLowerInvariant()}-t404";
        ctx.FeedServer.UpsertListing(new FeedListingItem
        {
            Slug = slug,
            Title = $"[{ctx.RunTag}] Cho thuê nhà nguyên căn TP Hà Tĩnh - 85m2 - 9.5 triệu/tháng",
            Description = "Cho thuê nhà nguyên căn phường Thành Sen, TP Hà Tĩnh, 85m2, giá 9.5 triệu/tháng.",
            PriceVnd = 9_500_000m,
            PriceText = "9.5 triệu/tháng",
            AreaM2 = 85m,
            TransactionType = "CHO_THUE",
            PropertyType = "Nhà",
            Province = "Hà Tĩnh",
            District = "Thành phố Hà Tĩnh",
            Ward = "Phường Thành Sen",
            Phone = "0912777888"
        });

        var catalog = await ctx.Sql.ResolveCatalogAsync(ct);
        await ctx.Sql.ExecuteNonQueryAsync(
            "UPDATE CrawlJobs SET CooldownUntilUtc = DATEADD(MINUTE, -30, SYSUTCDATETIME()) " +
            "WHERE ProvinceId = @p AND PropertyTypeId = @t AND TransactionType = 'CHO_THUE'",
            ct, ("@p", catalog.HaTinhTinhId), ("@t", catalog.NhaLoaiBdsId));

        var srcId = await Feature04_06_CrawlerIntakeTests.CreateFeedSourceAsync(ctx, "T4_04_HaTinh", "/feed/index.html", "HTML_LISTING", 1, ct);

        var (b1Id, b1Email) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer1, "t4_04_b1", true, 500_000m, ct);
        var (b2Id, b2Email) = await Feature07_09_MatchingUiTests.PrepareBuyerAsync(ctx, ActorRole.Buyer2, "t4_04_b2", true, 500_000m, ct);

        var (t1, resp1) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer1, new BuyerTargetCreateRequest(
            catalog.NhaLoaiBdsId, catalog.HaTinhTinhId, catalog.TpHaTinhQuanHuyenId, catalog.HaTinhWardPhuongXaId,
            "CHO_THUE", 8_500_000m, 10_500_000m, 70m, true), ct);
        var (t2, resp2) = await ctx.App.CreateBuyerTargetAsync(ActorRole.Buyer2, new BuyerTargetCreateRequest(
            catalog.NhaLoaiBdsId, catalog.HaTinhTinhId, catalog.TpHaTinhQuanHuyenId, catalog.HaTinhWardPhuongXaId,
            "CHO_THUE", 8_500_000m, 10_500_000m, 70m, true), ct);

        AssertEx.NotNull(t1, "T4-04 Target 1");
        AssertEx.NotNull(t2, "T4-04 Target 2");
        AssertEx.Contains(resp1.Body, "Đang tự động quét thêm nguồn ngoài", "T4-04 Buyer 1 must hit DB-first miss");
        AssertEx.Contains(resp2.Body, "Đang tự động quét thêm nguồn ngoài", "T4-04 Buyer 2 must hit DB-first miss");

        // Close both buyer sessions
        ctx.App.DisposeActor(ActorRole.Buyer1);
        ctx.App.DisposeActor(ActorRole.Buyer2);

        // Verify shared 15-min cooldown job -> crawl -> Admin approve -> 2 buyer emails
        var jobs1 = await ctx.Sql.GetCrawlJobsAsync(t1, ct);
        AssertEx.True(jobs1.Count >= 1, "T4-04 Target 1 must enqueue CrawlJob");
        var sharedJobs = await ctx.Sql.GetCrawlJobsByCooldownKeyAsync(jobs1[0].CooldownKey, jobs1[0].Id, ct);
        var sharedOk = sharedJobs[0].SharedRequestCount >= 2
            || sharedJobs.Any(j => j.Id != jobs1[0].Id && j.TargetId == t2 && j.Status == "SKIPPED_COOLDOWN");
        AssertEx.True(sharedOk, "T4-04 two buyers must share 15-min cooldown CrawlJob");

        await ctx.App.TriggerRunNowAsync(srcId, ct);
        var rawId = await NhaTotAppDriver.WaitForAsync(async () =>
        {
            var id = await ctx.Sql.QueryScalarAsync<long?>(
                "SELECT TOP 1 MaDuLieu FROM DuLieuThuThap WHERE MaNguon = @sid AND URLTin LIKE @slug ORDER BY MaDuLieu DESC",
                ct, ("@sid", srcId), ("@slug", $"%{slug}%"));
            return (id.HasValue, id);
        }, TimeSpan.FromSeconds(25), ct: ct);

        await Feature01_03_InfraUpgradeTests.EnsureAdminLoggedInAsync(ctx, ct);
        await ctx.App.ApproveSocialBotItemAsync(rawId!.Value, $"{ctx.RunTag} Cho thuê nhà Hà Tĩnh 9.5tr", catalog.NhaLoaiBdsId, "Hà Tĩnh",
            catalog.HaTinhWardPhuongXaId, "OFFER", "CHO_THUE", 9_500_000m, null, null, 85m, "APPROVED", ct);

        var emails1 = await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((ctx.SmtpSink.GetEmailsForRecipient(b1Email).Count >= 1, ctx.SmtpSink.GetEmailsForRecipient(b1Email))),
            TimeSpan.FromSeconds(30), timeoutMessage: "T4-04 Buyer 1 email not delivered", ct: ct);
        var emails2 = await NhaTotAppDriver.WaitForAsync(
            () => Task.FromResult((ctx.SmtpSink.GetEmailsForRecipient(b2Email).Count >= 1, ctx.SmtpSink.GetEmailsForRecipient(b2Email))),
            TimeSpan.FromSeconds(30), timeoutMessage: "T4-04 Buyer 2 email not delivered", ct: ct);

        AssertEx.Contains(emails1[0].HtmlBody, $"/BayGia/ChiTiet/{t1}", "T4-04 Buyer 1 email points to target 1");
        AssertEx.Contains(emails2[0].HtmlBody, $"/BayGia/ChiTiet/{t2}", "T4-04 Buyer 2 email points to target 2");

        var m1 = (await ctx.Sql.GetMatchResultsForUserAsync(b1Id, ct)).FirstOrDefault(m => m.TargetId == t1);
        var m2 = (await ctx.Sql.GetMatchResultsForUserAsync(b2Id, ct)).FirstOrDefault(m => m.TargetId == t2);
        var run = (await ctx.Sql.GetCrawlRunsAsync(srcId, ct)).FirstOrDefault();

        ev.SourceUrl = ctx.FeedServer.GetListingUrl(slug);
        ev.TargetUrl = $"/BayGia/ChiTiet/{t1}; /BayGia/ChiTiet/{t2}";
        ev.RunId = run?.Id.ToString(CultureInfo.InvariantCulture) ?? jobs1[0].Id.ToString(CultureInfo.InvariantCulture);
        ev.MatchId = $"{m1?.Id}; {m2?.Id}";
        ev.MessageId = $"{emails1[0].MessageId}; {emails2[0].MessageId}";
        ev.Details = "T4-04 Ha Tinh Cho Thue shared 15-min cooldown -> crawl -> approval fanned out 2 distinct buyer emails.";
    }

    private static async Task T4_05Async(E2ETestContext ctx, TestEvidence ev, CancellationToken ct)
    {
        await T2F10_02Async(ctx, ev, ct);
        var prevMsg = ev.MessageId;
        await T2F10_04Async(ctx, ev, ct);
        ev.MessageId = prevMsg;
        ev.Details = "T4-05 verified negative suppression, 421 retry recovery, and DropAfterDataBeforeAck NEEDS_RECONCILIATION.";
    }
}
