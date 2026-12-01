namespace Uzel.Domain.Entities;

/// <summary>Базовая сущность: все доменные объекты принадлежат организации (изоляция + IDOR-тесты).</summary>
public abstract class EntityBase
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrganizationId { get; set; }
}

public enum Frequency { Daily, Monthly, Rotating }

public enum GroupKind { System, Periodicity, Subblock }

public enum TaskSource { Recurring, Adhoc, FromDefect }

public enum ScanSource { Web, Mobile, Offline }

public enum DefectStatus { TransferredToWork, Eliminated }

public enum SignatureRole { Contractor, Customer, Leader }
