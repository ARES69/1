namespace Uzel.Domain.Entities;

/// <summary>План-задание на день (форма 1).</summary>
public class DailyPlan : EntityBase
{
    public DateOnly Date { get; set; }
    public List<PlanTask> Tasks { get; set; } = [];

    /// <summary>Постоянная строка №1 создаётся автоматически каждый день (ТЗ §4.4, §5).</summary>
    public static PlanTask RecurringFirstLine(string workLine) => new()
    {
        WorkLine = workLine,
        Source = TaskSource.Recurring,
        SortOrder = 1,
    };

    public PlanTask AddAdhoc(string workLine, string? locationLine = null)
    {
        if (string.IsNullOrWhiteSpace(workLine))
            throw new DomainException("plan.workline_required", "Наименование работ обязательно.");
        var task = new PlanTask
        {
            PlanId = Id,
            WorkLine = workLine.Trim(),
            LocationLine = locationLine?.Trim(),
            Source = TaskSource.Adhoc,
            SortOrder = Tasks.Count + 1,
        };
        Tasks.Add(task);
        return task;
    }

    public PlanTask AddFromDefect(string workLine, Guid defectId)
    {
        var task = AddAdhoc(workLine);
        task.Source = TaskSource.FromDefect;
        task.DefectId = defectId;
        return task;
    }
}

public class PlanTask : EntityBase
{
    public Guid PlanId { get; set; }
    public int SortOrder { get; set; }
    public string? LocationLine { get; set; }
    public string WorkLine { get; set; } = "";
    public bool IsDone { get; set; }
    public string? Note { get; set; }
    public TaskSource Source { get; set; }
    public string? ScanRef { get; set; }
    public Guid? DefectId { get; set; }
}

/// <summary>Журнал ТО/ППР, страница за день (форма 2).</summary>
public class JournalPage : EntityBase
{
    public DateOnly Date { get; set; }
    public string Performers { get; set; } = "";
    public string DefectsText { get; set; } = "";
    public bool AcceptedByCustomer { get; set; }
    public string? LeaderSignaturePath { get; set; }
    public string? CustomerSignaturePath { get; set; }
    public bool IsClosed { get; set; }
    public List<JournalRow> Rows { get; set; } = [];

    /// <summary>Закрытый журнал не редактируется задним числом — только корректирующая запись (ТЗ §5).</summary>
    public void EnsureOpen()
    {
        if (IsClosed)
            throw new DomainException("journal.closed", "Закрытый журнал неизменяем; требуется корректирующая запись.");
    }
}

public class JournalRow : EntityBase
{
    public Guid PageId { get; set; }
    public string GroupPath { get; set; } = "";
    public string ItemText { get; set; } = "";
    public string Unit { get; set; } = "Комп. Раб";
    public decimal Volume { get; set; } = 1m;
    public bool IsDone { get; set; }
    public string? ScanRef { get; set; }
    public int SortOrder { get; set; }
}
