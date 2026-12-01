namespace Uzel.Domain.Entities;

/// <summary>Реквизиты организации-объекта (ТЗ §4.1).</summary>
public class OrgSettings : EntityBase
{
    public string ObjectName { get; set; } = "";
    public string ContractorName { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public string ContractorPerson { get; set; } = "";
    public string CustomerPerson { get; set; } = "";
    public List<string> Brigade { get; set; } = [];
    public string TimeZone { get; set; } = "Europe/Moscow";
    public string? LogoPath { get; set; }
}

public class SystemEntity : EntityBase
{
    public string Name { get; set; } = "";
}

public class Asset : EntityBase
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid SystemId { get; set; }
    public string? Location { get; set; }
    /// <summary>Уникальный payload QR-метки узла.</summary>
    public string QrPayload { get; set; } = "";
    public Guid? ParentId { get; set; }
    public bool IsActive { get; set; } = true;
}
