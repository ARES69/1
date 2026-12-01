using Uzel.Application.Common;
using Uzel.Domain;
using Uzel.Domain.Entities;

namespace Uzel.Application.Rounds;

/// <summary>Сценарий обхода: скан QR → сессия (TTL 30 мин) → tick пунктов → дефект → завершение.</summary>
public sealed class RoundService
{
    private readonly IRepository<Asset> _assets;
    private readonly IRepository<ScanSession> _sessions;
    private readonly IRepository<Defect> _defects;
    private readonly IRepository<WorkOrder> _workOrders;
    private readonly IAuditWriter _audit;
    private readonly IOutbox _outbox;
    private readonly TimeProvider _time;

    public RoundService(
        IRepository<Asset> assets,
        IRepository<ScanSession> sessions,
        IRepository<Defect> defects,
        IRepository<WorkOrder> workOrders,
        IAuditWriter audit,
        IOutbox outbox,
        TimeProvider time)
    {
        _assets = assets;
        _sessions = sessions;
        _defects = defects;
        _workOrders = workOrders;
        _audit = audit;
        _outbox = outbox;
        _time = time;
    }

    /// <summary>Старт сессии по QR-payload. Повторный скан того же узла тем же пользователем возвращает активную сессию (идемпотентно).</summary>
    public async Task<ScanSession> StartSessionAsync(Guid orgId, string qrPayload, Guid userId, ScanSource source, DateTimeOffset? clientTs = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(qrPayload))
            throw new DomainException("round.qr_required", "QR-код не распознан.");
        var assets = await _assets.ListAsync(orgId, ct);
        var asset = assets.FirstOrDefault(a => a.QrPayload == qrPayload && a.IsActive)
            ?? throw new DomainException("round.asset_not_found", "Узел с такой QR-меткой не найден или неактивен.");

        var now = _time.GetUtcNow();
        var existing = (await _sessions.ListAsync(orgId, ct))
            .FirstOrDefault(s => s.AssetId == asset.Id && s.UserId == userId && s.IsActive(now));
        if (existing is not null) return existing;

        var session = ScanSession.Start(orgId, asset.Id, userId, now, source, clientTs);
        await _sessions.AddAsync(session, ct);
        _audit.Write(orgId, userId.ToString(), "scan.start", nameof(ScanSession), session.Id, asset.Code);
        return session;
    }

    /// <summary>Отметка пункта чек-листа. Вне активной сессии — round.scan_required (ТЗ §5).</summary>
    public async Task<ChecklistResult> TickAsync(Guid orgId, Guid sessionId, string itemText, string? note, CancellationToken ct = default)
    {
        var session = await GetActiveSessionAsync(orgId, sessionId, ct);
        var result = session.Tick(itemText, _time.GetUtcNow(), scanRef: session.Id.ToString("N"), note);
        _audit.Write(orgId, session.UserId.ToString(), "scan.tick", nameof(ScanSession), session.Id, itemText);
        return result;
    }

    public async Task CompleteSessionAsync(Guid orgId, Guid sessionId, CancellationToken ct = default)
    {
        var session = await _sessions.GetAsync(sessionId, orgId, ct)
            ?? throw new DomainException("round.session_not_found", "Сессия не найдена.");
        session.Complete(_time.GetUtcNow()); // повторный вызов идемпотентен
        _audit.Write(orgId, session.UserId.ToString(), "scan.complete", nameof(ScanSession), sessionId);
    }

    /// <summary>Дефект из обхода: фиксируется + автоматически создаёт заявку/наряд (ТЗ §4.7).</summary>
    public async Task<Defect> ReportDefectAsync(Guid orgId, Guid sessionId, string text, CancellationToken ct = default)
    {
        var session = await GetActiveSessionAsync(orgId, sessionId, ct);
        if (string.IsNullOrWhiteSpace(text))
            throw new DomainException("defect.text_required", "Описание дефекта обязательно.");

        var defect = new Defect
        {
            OrganizationId = orgId,
            Date = DateOnly.FromDateTime(session.StartedAt.UtcDateTime),
            AssetId = session.AssetId,
            Text = text.Trim(),
            SessionRef = session.Id,
        };
        await _defects.AddAsync(defect, ct);

        var order = new WorkOrder
        {
            OrganizationId = orgId,
            Code = $"WO-{defect.Id.ToString("N")[..8]}".ToUpperInvariant(),
            DefectId = defect.Id,
            Text = defect.Text,
        };
        await _workOrders.AddAsync(order, ct);
        defect.WorkOrderId = order.Id;

        _outbox.Enqueue(orgId, "defect.created", new { defect.Id, defect.AssetId, order.Code });
        _audit.Write(orgId, session.UserId.ToString(), "defect.report", nameof(Defect), defect.Id, defect.Text);
        return defect;
    }

    private async Task<ScanSession> GetActiveSessionAsync(Guid orgId, Guid sessionId, CancellationToken ct)
    {
        var session = await _sessions.GetAsync(sessionId, orgId, ct)
            ?? throw new DomainException("round.session_not_found", "Сессия не найдена.");
        if (!session.IsActive(_time.GetUtcNow()))
            throw new DomainException("round.scan_required", "Сессия сканирования неактивна или истекла (TTL 30 мин).");
        return session;
    }
}
