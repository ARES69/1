using Uzel.Application.Common;
using Uzel.Domain;
using Uzel.Domain.Entities;

namespace Uzel.Application.Plans;

/// <summary>План-задание на день (форма 1): постоянная строка 1 + разовые задачи. Генерация идемпотентна по дате.</summary>
public sealed class PlanService
{
    /// <summary>Постоянная строка №1 из эталонных форм (ТЗ §20).</summary>
    public const string RecurringLine = "Диагностика работы систем ОВиК., Руфтопов, ПВ1÷ПВ21.";

    private readonly IRepository<DailyPlan> _plans;
    private readonly IAuditWriter _audit;
    private readonly TimeProvider _time;

    public PlanService(IRepository<DailyPlan> plans, IAuditWriter audit, TimeProvider time)
    {
        _plans = plans;
        _audit = audit;
        _time = time;
    }

    /// <summary>Возвращает план на дату, создавая его с постоянной строкой 1 при отсутствии (идемпотентно: дата+org уникальны).</summary>
    public async Task<DailyPlan> GetOrCreateAsync(Guid orgId, DateOnly date, CancellationToken ct = default)
    {
        var existing = (await _plans.ListAsync(orgId, ct)).FirstOrDefault(p => p.Date == date);
        if (existing is not null) return existing;

        var plan = new DailyPlan { OrganizationId = orgId, Date = date };
        plan.Tasks.Add(DailyPlan.RecurringFirstLine(RecurringLine));
        await _plans.AddAsync(plan, ct);
        _audit.Write(orgId, "system", "plan.generate", nameof(DailyPlan), plan.Id, date.ToString("yyyy-MM-dd"));
        return plan;
    }

    public async Task<PlanTask> AddTaskAsync(Guid orgId, Guid planId, string workLine, string? locationLine, CancellationToken ct = default)
    {
        var plan = await GetPlanAsync(orgId, planId, ct);
        var task = plan.AddAdhoc(workLine, locationLine);
        _audit.Write(orgId, "user", "plan.task_add", nameof(DailyPlan), planId, task.WorkLine);
        return task;
    }

    /// <summary>Отметка/примечание — как на бумаге. Закрытый месяц не редактируется задним числом.</summary>
    public async Task MarkTaskAsync(Guid orgId, Guid planId, Guid taskId, bool isDone, string? note, string? scanRef, CancellationToken ct = default)
    {
        var plan = await GetPlanAsync(orgId, planId, ct);
        var task = plan.Tasks.FirstOrDefault(t => t.Id == taskId)
            ?? throw new DomainException("plan.task_not_found", "Задача план-задания не найдена.");
        task.IsDone = isDone;
        task.Note = note?.Trim();
        if (scanRef is not null) task.ScanRef = scanRef;
        _audit.Write(orgId, "user", "plan.task_mark", nameof(DailyPlan), planId, $"{task.WorkLine} done={isDone}");
    }

    private async Task<DailyPlan> GetPlanAsync(Guid orgId, Guid planId, CancellationToken ct)
        => await _plans.GetAsync(planId, orgId, ct)
           ?? throw new DomainException("plan.not_found", "План-задание не найдено (или чужой организации).");
}
