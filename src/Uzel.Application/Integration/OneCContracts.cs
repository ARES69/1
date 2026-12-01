namespace Uzel.Application.Integration;

/// <summary>Контракт 1С-адаптера (ТЗ §9). Реализации: Http (основной), OData (чтение), File (fallback).</summary>
public sealed record OneCDepartment(string ExternalId, string Name);
public sealed record OneCEmployee(string ExternalId, string FullName, string DepartmentExternalId);
public sealed record OneCNomenclature(string ExternalId, string Name, string Unit);
public sealed record OneCAsset(string ExternalId, string Code, string Name);

public sealed record WorkResultPush(string ExternalId, DateOnly Date, decimal Volume, string Performer, IReadOnlyList<string> Errors);

public sealed record PushReceipt(bool Accepted, IReadOnlyList<string> Errors);

public interface IOneCAdapter
{
    Task<IReadOnlyList<OneCDepartment>> GetDepartmentsAsync(DateOnly? since, CancellationToken ct = default);
    Task<IReadOnlyList<OneCEmployee>> GetEmployeesAsync(DateOnly? since, CancellationToken ct = default);
    Task<IReadOnlyList<OneCNomenclature>> GetNomenclatureAsync(DateOnly? since, CancellationToken ct = default);
    Task<IReadOnlyList<OneCAsset>> GetAssetsAsync(DateOnly? since, CancellationToken ct = default);
    /// <summary>push externalId = WorkOrder.Code; partial errors обрабатываются без потери остальных записей.</summary>
    Task<PushReceipt> PushWorkResultsAsync(IReadOnlyList<WorkResultPush> results, string correlationId, CancellationToken ct = default);
}

/// <summary>Маппинг внешних id ↔ сущности системы (идемпотентность pull/push).</summary>
public sealed record ExternalMapping(string System, string ExternalId, string EntityType, Guid EntityId);

public interface IMappingRepository
{
    Task<ExternalMapping?> FindAsync(string system, string externalId, CancellationToken ct = default);
    Task UpsertAsync(ExternalMapping mapping, CancellationToken ct = default);
}
