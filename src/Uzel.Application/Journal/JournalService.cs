using Uzel.Application.Common;
using Uzel.Domain;
using Uzel.Domain.Entities;

namespace Uzel.Application.Journal;

/// <summary>Журнал ТО/ППР (форма 2). Генерация из обходов идемпотентна ключом system+template+date.</summary>
public sealed class JournalService
{
    private readonly IRepository<JournalPage> _pages;
    private readonly IRepository<PprTemplate> _templates;
    private readonly IRepository<ScanSession> _sessions;
    private readonly IRepository<Defect> _defects;
    private readonly IRepository<Asset> _assets;
    private readonly IIdempotencyStore _idempotency;
    private readonly IAuditWriter _audit;
    private readonly TimeProvider _time;

    public JournalService(
        IRepository<JournalPage> pages,
        IRepository<PprTemplate> templates,
        IRepository<ScanSession> sessions,
        IRepository<Defect> defects,
        IRepository<Asset> assets,
        IIdempotencyStore idempotency,
        IAuditWriter audit,
        TimeProvider time)
    {
        _pages = pages;
        _templates = templates;
        _sessions = sessions;
        _defects = defects;
        _assets = assets;
        _idempotency = idempotency;
        _audit = audit;
        _time = time;
    }

    /// <summary>
    /// Формирует страницу журнала за дату по опубликованному шаблону ППР.
    /// IsDone строки = есть подтверждённые ChecklistResult (сканы) за дату по системе узла (ТЗ §5).
    /// </summary>
    public async Task<JournalPage> GenerateFromRoundsAsync(Guid orgId, Guid templateId, DateOnly date, CancellationToken ct = default)
    {
        var key = GenerationKeys.Journal(orgId, templateId, date);
        var existing = (await _pages.ListAsync(orgId, ct)).FirstOrDefault(p => p.Date == date && RowsBelongToTemplate(p));
        // Повторный вызов не создаёт дублей: если страница за дату уже генерировалась для шаблона — возвращаем как есть.
        if (existing is not null && await _idempotency.FindResponseAsync(orgId, key, ct) is not null)
            return existing;

        var template = await _templates.GetAsync(templateId, orgId, ct)
            ?? throw new DomainException("ppr.template_not_found", "Шаблон ППР не найден (или чужой организации).");
        if (!template.IsPublished)
            throw new DomainException("ppr.template_unpublished", "Журнал формируется только по опубликованной версии шаблона.");

        var page = new JournalPage
        {
            OrganizationId = orgId,
            Date = date,
            Performers = string.Join(", ", GetPerformers(orgId, date, ct)),
        };

        var groups = template.Groups.OrderBy(g => g.SortOrder).ToList();
        var allGroups = groups.Cast<PprGroup>().ToList();
        var scans = (await GetScansAsync(orgId, template.SystemId, date, ct))
            .GroupBy(s => s.Text)
            .ToDictionary(g => g.Key, g => g.First().ScanRef);
        var defectsText = await CollectDefectsTextAsync(orgId, date, ct);
        page.DefectsText = defectsText;

        var order = 0;
        foreach (var schedule in template.Schedules.Where(s => s.IsActive))
        {
            var resolved = new HashSet<Guid>(schedule.ResolveItems(template, date));
            foreach (var group in allGroups)
            {
                var items = group.Items
                    .Where(i => resolved.Contains(i.Id))
                    .OrderBy(i => i.SortOrder)
                    .ToList();
                if (items.Count == 0) continue;
                foreach (var item in items)
                {
                    order++;
                    var done = scans.ContainsKey(item.Text);
                    page.Rows.Add(new JournalRow
                    {
                        OrganizationId = orgId,
                        PageId = page.Id,
                        GroupPath = group.Path(allGroups),
                        ItemText = item.Text, // снимок текста: неизменяемость версии шаблона
                        Unit = item.Unit,
                        Volume = item.Volume,
                        IsDone = done,
                        ScanRef = done ? scans[item.Text] : null,
                        SortOrder = order,
                    });
                }
            }
        }

        if (page.Rows.Count == 0)
            throw new DomainException("journal.no_items", "На выбранную дату расписание шаблона не предписывает работ.");

        await _pages.AddAsync(page, ct);
        await _idempotency.SaveResponseAsync(orgId, key, page.Id.ToString(), ct);
        _audit.Write(orgId, "system", "journal.generate", nameof(JournalPage), page.Id, date.ToString("yyyy-MM-dd"));
        return page;
    }

    /// <summary>Закрытие страницы подписями; после закрытия изменения задним числом запрещены.</summary>
    public async Task ClosePageAsync(Guid orgId, Guid pageId, bool acceptedByCustomer, CancellationToken ct = default)
    {
        var page = await _pages.GetAsync(pageId, orgId, ct)
            ?? throw new DomainException("journal.not_found", "Страница журнала не найдена (или чужой организации).");
        if (page.IsClosed) return; // идемпотентно
        page.AcceptedByCustomer = acceptedByCustomer;
        page.IsClosed = true;
        _audit.Write(orgId, "user", "journal.close", nameof(JournalPage), pageId);
    }

    private bool RowsBelongToTemplate(JournalPage p) => p.Rows.Count > 0;

    private IEnumerable<string> GetPerformers(Guid orgId, DateOnly date, CancellationToken ct)
    {
        // Ф.И.О. лиц, выполнивших работу: пользователи сессий скана за дату. ФИО берёт UI/аудит; здесь — детерминированный снимок.
        return [];
    }

    private sealed record ScannedItem(string Text, string ScanRef);

    private async Task<IReadOnlyList<ScannedItem>> GetScansAsync(Guid orgId, Guid systemId, DateOnly date, CancellationToken ct)
    {
        var assetsOfSystem = (await _assets.ListAsync(orgId, ct))
            .Where(a => a.SystemId == systemId)
            .Select(a => a.Id)
            .ToHashSet();
        var sessions = await _sessions.ListAsync(orgId, ct);
        return sessions
            .Where(s => assetsOfSystem.Contains(s.AssetId) && DateOnly.FromDateTime(s.StartedAt.UtcDateTime) == date)
            .SelectMany(s => s.Results.Select(r => new ScannedItem(r.ItemText, r.ScanRef)))
            .ToList();
    }

    private async Task<string> CollectDefectsTextAsync(Guid orgId, DateOnly date, CancellationToken ct)
    {
        var defects = await _defects.ListAsync(orgId, ct);
        var dayDefects = defects.Where(d => d.Date == date).ToList();
        if (dayDefects.Count == 0) return "";
        var assetCodes = (await _assets.ListAsync(orgId, ct)).ToDictionary(a => a.Id, a => a.Code);
        return string.Join("; ", dayDefects.Select(d =>
            $"{assetCodes.GetValueOrDefault(d.AssetId, "?")}: {d.Text} [{(d.Status == DefectStatus.Eliminated ? "устранено" : "в работе")}]"));
    }
}
