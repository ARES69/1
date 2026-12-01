using System.Text.Json;
using Uzel.Application.Common;
using Uzel.Domain.Entities;

namespace Uzel.Tests.Unit;

/// <summary>In-memory репозиторий для unit-тестов Application-сервисов.</summary>
public sealed class FakeRepo<T> : IRepository<T> where T : EntityBase
{
    public List<T> Items { get; } = [];

    public Task<T?> GetAsync(Guid id, Guid orgId, CancellationToken ct = default)
        => Task.FromResult(Items.FirstOrDefault(i => i.Id == id && i.OrganizationId == orgId)); // изоляция по org = защита от IDOR

    public Task AddAsync(T entity, CancellationToken ct = default)
    {
        Items.Add(entity);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<T>> ListAsync(Guid orgId, CancellationToken ct = default)
        => Task.FromResult((IReadOnlyList<T>)Items.Where(i => i.OrganizationId == orgId).ToList());
}

public sealed class FakeIdempotency : IIdempotencyStore
{
    private readonly Dictionary<(Guid, string), string> _map = [];

    public Task<string?> FindResponseAsync(Guid orgId, string key, CancellationToken ct = default)
        => Task.FromResult(_map.GetValueOrDefault((orgId, key)));

    public Task SaveResponseAsync(Guid orgId, string key, string responseJson, CancellationToken ct = default)
    {
        _map[(orgId, key)] = responseJson;
        return Task.CompletedTask;
    }
}

public sealed record AuditEntry(Guid OrgId, string Actor, string Action, string EntityType, Guid EntityId, string? Details);

public sealed class FakeAudit : IAuditWriter
{
    public List<AuditEntry> Entries { get; } = [];

    public void Write(Guid orgId, string actorUserId, string action, string entityType, Guid entityId, string? details = null)
        => Entries.Add(new AuditEntry(orgId, actorUserId, action, entityType, entityId, details));
}

public sealed class FakeOutbox : IOutbox
{
    public List<(Guid OrgId, string Type, object Payload)> Enqueued { get; } = [];

    public void Enqueue(Guid orgId, string type, object payload) => Enqueued.Add((orgId, type, payload));

    public Task<IReadOnlyList<OutboxMessage>> TakePendingAsync(int max, CancellationToken ct = default)
        => Task.FromResult((IReadOnlyList<OutboxMessage>)[]);

    public Task MarkDoneAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) => Task.CompletedTask;
}

public static class TestData
{
    public static PprTemplate BuildOvkTemplate(out PprItem dailyItem, out PprItem monthlyItem, out PprItem rotatingItem)
    {
        var template = new PprTemplate
        {
            OrganizationId = Org,
            SystemId = SystemId,
            Name = "Обслуживание систем общеобменной вентиляции",
            IsPublished = true,
        };
        var sysGroup = new PprGroup { OrganizationId = Org, TemplateId = template.Id, Kind = GroupKind.System, Title = "ОВ", SortOrder = 1 };
        var daily = new PprGroup { OrganizationId = Org, TemplateId = template.Id, Kind = GroupKind.Periodicity, ParentGroupId = sysGroup.Id, Title = "Ежедневные осмотры", SortOrder = 2 };
        var monthly = new PprGroup { OrganizationId = Org, TemplateId = template.Id, Kind = GroupKind.Periodicity, ParentGroupId = sysGroup.Id, Title = "Ежемесячные осмотры", SortOrder = 3 };
        var aov = new PprGroup { OrganizationId = Org, TemplateId = template.Id, Kind = GroupKind.Subblock, ParentGroupId = sysGroup.Id, Title = "АОВ", SortOrder = 4 };

        dailyItem = new PprItem { OrganizationId = Org, GroupId = daily.Id, Text = "Осмотр воздуховодов, решеток, диффузоров", SortOrder = 1 };
        monthlyItem = new PprItem { OrganizationId = Org, GroupId = monthly.Id, Text = "Осмотр оборудования, креплений, гибких вставок", SortOrder = 1 };
        rotatingItem = new PprItem { OrganizationId = Org, GroupId = aov.Id, Text = "Загрязнение частотных регуляторов, чистка", SortOrder = 1 };
        var rotatingItem2 = new PprItem { OrganizationId = Org, GroupId = aov.Id, Text = "Дифференциальные датчики-реле давления", SortOrder = 2 };

        daily.Items.Add(dailyItem);
        monthly.Items.Add(monthlyItem);
        aov.Items.AddRange([rotatingItem, rotatingItem2]);
        template.Groups.AddRange([sysGroup, daily, monthly, aov]);

        template.Schedules.Add(new PprSchedule { OrganizationId = Org, TemplateId = template.Id, Frequency = Frequency.Daily });
        template.Schedules.Add(new PprSchedule { OrganizationId = Org, TemplateId = template.Id, Frequency = Frequency.Monthly, DaysOfMonth = [2, 5, 6] });
        template.Schedules.Add(new PprSchedule
        {
            OrganizationId = Org,
            TemplateId = template.Id,
            Frequency = Frequency.Rotating,
            RotationMap = { [new DateOnly(2026, 10, 2)] = rotatingItem.Id, [new DateOnly(2026, 10, 5)] = rotatingItem2.Id },
        });
        return template;
    }

    public static readonly Guid Org = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid OtherOrg = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly Guid SystemId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    public static readonly Guid User = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static Asset Pv1() => new() { OrganizationId = Org, Code = "ПВ1", Name = "Приточная установка №1", SystemId = SystemId, QrPayload = "UZEL:PV1" };
}
