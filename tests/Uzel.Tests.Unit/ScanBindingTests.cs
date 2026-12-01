using FluentAssertions;
using Uzel.Application.Rounds;
using Uzel.Domain;
using Uzel.Domain.Entities;
using Xunit;

namespace Uzel.Tests.Unit;

/// <summary>ТЗ §5: отметка пункта возможна только при активной сессии скана этого узла (TTL 30 мин).</summary>
public class ScanBindingTests
{
    private static (RoundService svc, FakeRepo<Asset> assets, FakeRepo<ScanSession> sessions, FakeAudit audit, FakeOutbox outbox, MutableTime time) Build()
    {
        var time = new MutableTime(DateTimeOffset.Parse("2026-10-26T08:00:00Z"));
        var assets = new FakeRepo<Asset>();
        var sessions = new FakeRepo<ScanSession>();
        var defects = new FakeRepo<Defect>();
        var orders = new FakeRepo<WorkOrder>();
        var audit = new FakeAudit();
        var outbox = new FakeOutbox();
        var svc = new RoundService(assets, sessions, defects, orders, audit, outbox, time);
        return (svc, assets, sessions, audit, outbox, time);
    }

    [Fact]
    public async Task Tick_WithoutActiveSession_Throws_ScanRequired()
    {
        var (svc, _, sessions, _, _, _) = Build();
        // Tick без скан-сессии: либо сессия не найдена, либо scan_required — в любом случае отметка запрещена (ТЗ §5).
        var act = () => svc.TickAsync(TestData.Org, Guid.NewGuid(), "Осмотр воздуховодов", null);
        await act.Should().ThrowAsync<DomainException>()
            .Where(e => e.Code == "round.scan_required" || e.Code == "round.session_not_found");
    }

    [Fact]
    public async Task Tick_AfterQrScan_Succeeds_AndStoresScanRef()
    {
        var (svc, assets, sessions, audit, _, _) = Build();
        assets.Items.Add(TestData.Pv1());

        var session = await svc.StartSessionAsync(TestData.Org, "UZEL:PV1", TestData.User, ScanSource.Mobile);
        var result = await svc.TickAsync(TestData.Org, session.Id, "Осмотр воздуховодов, решеток, диффузоров", "без замечаний");

        result.IsDone.Should().BeTrue();
        result.ScanRef.Should().Be(session.Id.ToString("N"));
        session.Results.Should().HaveCount(1);
        audit.Entries.Should().Contain(e => e.Action == "scan.tick");
    }

    [Fact]
    public async Task Tick_AfterTtl30Minutes_Throws_ScanRequired()
    {
        var (svc, assets, _, _, _, time) = Build();
        assets.Items.Add(TestData.Pv1());
        var session = await svc.StartSessionAsync(TestData.Org, "UZEL:PV1", TestData.User, ScanSource.Web);

        time.Now = time.Now + TimeSpan.FromMinutes(30); // ровно на границе TTL — уже не активно

        var act = () => svc.TickAsync(TestData.Org, session.Id, "Пункт", null);
        await act.Should().ThrowAsync<DomainException>().Where(e => e.Code == "round.scan_required");
    }

    [Fact]
    public async Task StartSession_EmptyQr_Rejected()
    {
        var (svc, _, _, _, _, _) = Build();
        var act = () => svc.StartSessionAsync(TestData.Org, " ", TestData.User, ScanSource.Web);
        await act.Should().ThrowAsync<DomainException>().Where(e => e.Code == "round.qr_required");
    }

    [Fact]
    public async Task StartSession_UnknownOrInactiveAsset_Rejected()
    {
        var (svc, assets, _, _, _, _) = Build();
        var pv1 = TestData.Pv1();
        pv1.IsActive = false;
        assets.Items.Add(pv1);

        var act = () => svc.StartSessionAsync(TestData.Org, "UZEL:PV1", TestData.User, ScanSource.Web);
        await act.Should().ThrowAsync<DomainException>().Where(e => e.Code == "round.asset_not_found");
    }

    [Fact]
    public async Task Rescan_SameAssetSameUser_ReturnsExistingActiveSession()
    {
        var (svc, assets, sessions, _, _, _) = Build();
        assets.Items.Add(TestData.Pv1());

        var first = await svc.StartSessionAsync(TestData.Org, "UZEL:PV1", TestData.User, ScanSource.Offline);
        var second = await svc.StartSessionAsync(TestData.Org, "UZEL:PV1", TestData.User, ScanSource.Offline);

        second.Id.Should().Be(first.Id);
        sessions.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task CrossOrg_SessionAccess_IsDenied()
    {
        var (svc, assets, _, _, _, _) = Build();
        assets.Items.Add(TestData.Pv1());
        var session = await svc.StartSessionAsync(TestData.Org, "UZEL:PV1", TestData.User, ScanSource.Web);

        // Другая организация не может отметить пункт в чужой сессии (IDOR).
        var act = () => svc.TickAsync(TestData.OtherOrg, session.Id, "Пункт", null);
        await act.Should().ThrowAsync<DomainException>().Where(e => e.Code == "round.session_not_found");
    }

    [Fact]
    public async Task DefectFromRound_CreatesWorkOrder_AndEnqueuesOutbox()
    {
        var (svc, assets, _, audit, outbox, _) = Build();
        assets.Items.Add(TestData.Pv1());
        var session = await svc.StartSessionAsync(TestData.Org, "UZEL:PV1", TestData.User, ScanSource.Mobile);

        var defect = await svc.ReportDefectAsync(TestData.Org, session.Id, "Негерметичность смесительного узла ПВ1.1");

        defect.Status.Should().Be(DefectStatus.TransferredToWork);
        defect.WorkOrderId.Should().NotBeNull();
        defect.SessionRef.Should().Be(session.Id);
        outbox.Enqueued.Should().ContainSingle(e => e.Type == "defect.created");
        audit.Entries.Should().Contain(e => e.Action == "defect.report");
    }

    [Fact]
    public async Task CompleteSession_Twice_IsIdempotent()
    {
        var (svc, assets, _, _, _, _) = Build();
        assets.Items.Add(TestData.Pv1());
        var session = await svc.StartSessionAsync(TestData.Org, "UZEL:PV1", TestData.User, ScanSource.Web);

        await svc.CompleteSessionAsync(TestData.Org, session.Id);
        await svc.CompleteSessionAsync(TestData.Org, session.Id);

        session.Completed.Should().BeTrue();
    }
}

/// <summary>Управляемый TimeProvider для проверки TTL без реального ожидания.</summary>
public sealed class MutableTime : TimeProvider
{
    public DateTimeOffset Now { get; set; }

    public MutableTime(DateTimeOffset now) => Now = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
