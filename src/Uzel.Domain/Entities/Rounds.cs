namespace Uzel.Domain.Entities;

/// <summary>Скан-сессия обхода: TTL 30 минут (ТЗ §4.6). Отметка пункта возможна только внутри активной сессии.</summary>
public class ScanSession : EntityBase
{
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(30);

    public Guid AssetId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ClientTs { get; set; }
    public ScanSource Source { get; set; }
    public bool Completed { get; set; }
    public List<string> PhotoPaths { get; set; } = [];
    public List<ChecklistResult> Results { get; set; } = [];

    public static ScanSession Start(Guid orgId, Guid assetId, Guid userId, DateTimeOffset now, ScanSource source, DateTimeOffset? clientTs = null)
        => new()
        {
            OrganizationId = orgId,
            AssetId = assetId,
            UserId = userId,
            StartedAt = now,
            ExpiresAt = now.Add(Ttl),
            Source = source,
            ClientTs = clientTs,
        };

    /// <summary>Активна ли сессия в указанный момент (строго до ExpiresAt).</summary>
    public bool IsActive(DateTimeOffset now) => !Completed && now >= StartedAt && now < ExpiresAt;

    public ChecklistResult Tick(string itemText, DateTimeOffset now, string scanRef, string? note = null)
    {
        if (!IsActive(now))
            throw new DomainException("round.scan_required", "Отметка возможна только в активной сессии сканирования QR этого узла.");
        var result = new ChecklistResult
        {
            OrganizationId = OrganizationId,
            SessionId = Id,
            ItemText = itemText,
            IsDone = true,
            Note = note,
            DoneAt = now,
            ScanRef = scanRef,
        };
        Results.Add(result);
        return result;
    }

    public void Complete(DateTimeOffset now)
    {
        if (Completed) return; // повторный вызов идемпотентен
        Completed = true;
    }
}

/// <summary>Результат пункта чек-листа; каждый выполненный пункт хранит ScanRef (доказательство).</summary>
public class ChecklistResult : EntityBase
{
    public Guid SessionId { get; set; }
    public string ItemText { get; set; } = "";
    public bool IsDone { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset DoneAt { get; set; }
    public string ScanRef { get; set; } = "";
}

/// <summary>Дефект из обхода → колонка «Выявленные замечания» журнала + заявка/наряд (ТЗ §4.7).</summary>
public class Defect : EntityBase
{
    public DateOnly Date { get; set; }
    public Guid AssetId { get; set; }
    public string Text { get; set; } = "";
    public DefectStatus Status { get; set; } = DefectStatus.TransferredToWork;
    public Guid? SessionRef { get; set; }
    public Guid? WorkOrderId { get; set; }

    public void MarkEliminated()
    {
        if (Status == DefectStatus.Eliminated) return; // идемпотентно
        Status = DefectStatus.Eliminated;
    }
}

public class WorkOrder : EntityBase
{
    public string Code { get; set; } = "";
    public Guid DefectId { get; set; }
    public string Text { get; set; } = "";
    public bool Closed { get; set; }
}

public class Signature : EntityBase
{
    public string EntityType { get; set; } = "";
    public Guid EntityId { get; set; }
    public SignatureRole Role { get; set; }
    public string PersonName { get; set; } = "";
    public string? ImagePath { get; set; }
    public DateTimeOffset? SignedAt { get; set; }
}
