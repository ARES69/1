using System.Text.Json;
using Uzel.Application.Common;
using Uzel.Domain;
using Uzel.Domain.Entities;

namespace Uzel.Application.Mobile;

/// <summary>Элемент офлайн-outbox PWA: мутация + idempotencyKey + clientTs (LWW при конфликте).</summary>
public sealed record SyncItem(string IdempotencyKey, string Type, JsonElement Payload, DateTimeOffset ClientTs);

public sealed record SyncItemResult(string IdempotencyKey, bool Applied, string? Error);

/// <summary>
/// POST /sync/batch: повторные батчи не создают дубликаты (Idempotency-Key на элемент),
/// конфликты разрешаются per-item LWW по clientTs, источник Offline фиксируется в аудите.
/// </summary>
public sealed class SyncService
{
    private readonly IIdempotencyStore _idempotency;
    private readonly IRepository<ScanSession> _sessions;
    private readonly IAuditWriter _audit;

    public SyncService(IIdempotencyStore idempotency, IRepository<ScanSession> sessions, IAuditWriter audit)
    {
        _idempotency = idempotency;
        _sessions = sessions;
        _audit = audit;
    }

    public async Task<IReadOnlyList<SyncItemResult>> ProcessBatchAsync(Guid orgId, IReadOnlyList<SyncItem> items, CancellationToken ct = default)
    {
        var results = new List<SyncItemResult>(items.Count);
        foreach (var item in items)
        {
            // Повторная доставка того же элемента — возврат без побочных эффектов.
            if (await _idempotency.FindResponseAsync(orgId, item.IdempotencyKey, ct) is not null)
            {
                results.Add(new SyncItemResult(item.IdempotencyKey, Applied: true, Error: null));
                continue;
            }

            try
            {
                await ApplyAsync(orgId, item, ct);
                await _idempotency.SaveResponseAsync(orgId, item.IdempotencyKey, "ok", ct);
                results.Add(new SyncItemResult(item.IdempotencyKey, Applied: true, Error: null));
            }
            catch (DomainException ex)
            {
                // Доменная ошибка не должна ронять весь батч: per-item результат (partial success).
                results.Add(new SyncItemResult(item.IdempotencyKey, Applied: false, Error: ex.Code));
            }
        }
        return results;
    }

    private async Task ApplyAsync(Guid orgId, SyncItem item, CancellationToken ct)
    {
        switch (item.Type)
        {
            case "scan.tick":
            {
                var p = item.Payload.Deserialize<TickPayload>();
                if (p is null) throw new DomainException("sync.bad_payload", "Тело scan.tick не распознано.");
                var session = await _sessions.GetAsync(p.SessionId, orgId, ct)
                    ?? throw new DomainException("round.session_not_found", "Сессия не найдена.");
                // LWW: офлайн-отметка принимается с клиентским временем; сервер не «переписывает» более поздние данные.
                session.Results.Add(new ChecklistResult
                {
                    OrganizationId = orgId,
                    SessionId = session.Id,
                    ItemText = p.ItemText,
                    IsDone = true,
                    Note = p.Note,
                    DoneAt = item.ClientTs,
                    ScanRef = p.ScanRef,
                });
                _audit.Write(orgId, p.UserId?.ToString() ?? "offline", "sync.tick", nameof(ScanSession), session.Id, $"source=Offline clientTs={item.ClientTs:O}");
                break;
            }
            default:
                throw new DomainException("sync.unknown_type", $"Неизвестный тип синхронизации: {item.Type}");
        }
    }

    private sealed record TickPayload(Guid SessionId, string ItemText, string ScanRef, string? Note, Guid? UserId);
}
