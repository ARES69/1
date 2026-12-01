using Uzel.Domain.Entities;

namespace Uzel.Application.Common;

/// <summary>Хранилища — тонкие интерфейсы; реализация EF в Infrastructure. Application не знает про БД.</summary>
public interface IRepository<T> where T : EntityBase
{
    Task<T?> GetAsync(Guid id, Guid orgId, CancellationToken ct = default);
    Task AddAsync(T entity, CancellationToken ct = default);
    Task<IReadOnlyList<T>> ListAsync(Guid orgId, CancellationToken ct = default);
}

/// <summary>Outbox: события публикуются в той же транзакции, что и данные (не теряются при падении).</summary>
public record OutboxMessage(Guid Id, string Type, string Payload, DateTimeOffset EnqueuedAt);

public interface IOutbox
{
    void Enqueue(Guid orgId, string type, object payload);
    Task<IReadOnlyList<OutboxMessage>> TakePendingAsync(int max, CancellationToken ct = default);
    Task MarkDoneAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);
}

/// <summary>Idempotency-Key для мутаций API и sync/batch (повторные запросы без дублей).</summary>
public interface IIdempotencyStore
{
    Task<string?> FindResponseAsync(Guid orgId, string key, CancellationToken ct = default);
    Task SaveResponseAsync(Guid orgId, string key, string responseJson, CancellationToken ct = default);
}

public interface IAuditWriter
{
    /// <summary>Append-only: обновления/удаления аудит-записей не предусмотрено интерфейсом.</summary>
    void Write(Guid orgId, string actorUserId, string action, string entityType, Guid entityId, string? details = null);
}

/// <summary>Ключ идемпотентности генерации ППР: system+template+date (ТЗ §5).</summary>
public static class GenerationKeys
{
    public static string Plan(Guid systemId, Guid templateId, DateOnly date) => $"plan:{systemId:N}:{templateId:N}:{date:yyyy-MM-dd}";
    public static string Journal(Guid systemId, Guid templateId, DateOnly date) => $"journal:{systemId:N}:{templateId:N}:{date:yyyy-MM-dd}";
}
