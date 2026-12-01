namespace Uzel.Domain.Entities;

/// <summary>Шаблон ППР. Версии неизменяемы после публикации: журнал хранит снимок пунктов.</summary>
public class PprTemplate : EntityBase
{
    public Guid SystemId { get; set; }
    public string Name { get; set; } = "";
    public int Version { get; set; } = 1;
    public bool IsPublished { get; set; }
    public List<PprGroup> Groups { get; set; } = [];
    public List<PprSchedule> Schedules { get; set; } = [];

    public void Publish()
    {
        if (Groups.Count == 0)
            throw new DomainException("ppr.template_empty", "Шаблон не содержит групп и пунктов.");
        IsPublished = true;
    }

    /// <summary>Защищает неизменяемость опубликованной версии (корректировка — новая версия).</summary>
    public void EnsureEditable()
    {
        if (IsPublished)
            throw new DomainException("ppr.template_immutable", "Опубликованная версия шаблона неизменяема, создайте новую версию.");
    }

    public IEnumerable<PprItem> AllItems() => Groups.OrderBy(g => g.SortOrder).SelectMany(g => g.Items.OrderBy(i => i.SortOrder));
}

public class PprGroup : EntityBase
{
    public Guid TemplateId { get; set; }
    public GroupKind Kind { get; set; }
    public string Title { get; set; } = "";
    public int SortOrder { get; set; }
    public Guid? ParentGroupId { get; set; }
    public List<PprItem> Items { get; set; } = [];

    /// <summary>Полный путь группы для колонки «Вид тех. обсл-я» / GroupPath формы 2.</summary>
    public string Path(IEnumerable<PprGroup> all)
    {
        var parts = new List<string> { Title };
        var current = this;
        while (current.ParentGroupId is { } pid)
        {
            current = all.FirstOrDefault(g => g.Id == pid)
                ?? throw new DomainException("ppr.group_parent_missing", "Родительская группа шаблона не найдена.");
            parts.Insert(0, current.Title);
        }
        return string.Join(" / ", parts);
    }
}

public class PprItem : EntityBase
{
    public Guid GroupId { get; set; }
    public string Text { get; set; } = "";
    public string Unit { get; set; } = "Комп. Раб";
    public decimal Volume { get; set; } = 1m;
    public int SortOrder { get; set; }
}

public class PprSchedule : EntityBase
{
    public Guid TemplateId { get; set; }
    public Frequency Frequency { get; set; }
    /// <summary>Дни месяца для Monthly (1–31).</summary>
    public List<int> DaysOfMonth { get; set; } = [];
    /// <summary>Карта ротации: дата (dd.MM) → itemId, который выполняется в этот день (АОВ).</summary>
    public Dictionary<DateOnly, Guid> RotationMap { get; set; } = [];
    public bool IsActive { get; set; } = true;

    /// <summary>Активны ли пункты расписания на указанную дату.</summary>
    public bool AppliesOn(DateOnly date) => Frequency switch
    {
        Frequency.Daily => true,
        Frequency.Monthly => DaysOfMonth.Contains(date.Day),
        Frequency.Rotating => RotationMap.ContainsKey(date),
        _ => false,
    };

    /// <summary>Пункт, выбранный ротацией на дату (для Rotating).</summary>
    public Guid? RotatedItem(DateOnly date) => Frequency == Frequency.Rotating && RotationMap.TryGetValue(date, out var id) ? id : null;

    /// <summary>
    /// Возвращает ids пунктов, подлежащих выполнению на дату. Идемпотентность генерации
    /// обеспечивается ключом system+template+date на уровне сервиса.
    /// </summary>
    public IReadOnlyList<Guid> ResolveItems(PprTemplate template, DateOnly date)
    {
        if (!IsActive || !AppliesOn(date))
            return [];
        var all = template.AllItems().ToList();
        if (Frequency == Frequency.Rotating)
        {
            var picked = RotatedItem(date)
                ?? throw new DomainException("ppr.rotation_item_missing", "В карте ротации указан отсутствующий пункт шаблона.");
            var item = all.FirstOrDefault(i => i.Id == picked)
                ?? throw new DomainException("ppr.rotation_item_missing", "В карте ротации указан пункт чужого шаблона.");
            return [item.Id];
        }
        return all.Select(i => i.Id).ToList();
    }
}
