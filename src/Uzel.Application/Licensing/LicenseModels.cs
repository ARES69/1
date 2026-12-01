using Uzel.Domain;

namespace Uzel.Application.Licensing;

public enum LicenseEdition { Demo, Standard, Enterprise }

/// <summary>Подписываемые (Ed25519) поля лицензии. Ключ верификации — только из env/secret-store.</summary>
public sealed record LicensePayload(
    Guid OrgId,
    LicenseEdition Edition,
    int MaxSites,
    int MaxAssets,
    int MaxUsers,
    string[] Features,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? GraceUntil);

public sealed record LicenseValidation(LicenseStatus Status, string? Reason, DateTimeOffset? EffectiveDeadline);

public enum LicenseStatus { Valid, Warning, GraceExpired, Blocked, InvalidSignature, ExpiredNoGrace }

/// <summary>
/// Server-side enforcement (ТЗ §11): превышение лимитов → предупреждение, затем grace 14 дней → блокировка
/// только создания новых объектов/пользователей. Чтение и аварийные работы не блокируются никогда.
/// </summary>
public static class LicenseEnforcement
{
    public static readonly TimeSpan GracePeriod = TimeSpan.FromDays(14);

    public static LicenseStatus EvaluateUsage(LicensePayload license, DateTimeOffset now, int currentAssets, int currentUsers)
    {
        var overLimits = currentAssets > license.MaxAssets || currentUsers > license.MaxUsers;
        if (!overLimits) return LicenseStatus.Valid;
        if (license.GraceUntil is null) return LicenseStatus.Warning;
        return now <= license.GraceUntil ? LicenseStatus.GraceExpired : LicenseStatus.Blocked;
    }

    public static bool CanCreateObjects(LicenseStatus status) =>
        status is LicenseStatus.Valid or LicenseStatus.Warning;

    /// <summary>Проверка срока: expiry → grace → blocked.</summary>
    public static LicenseValidation ValidateTerm(LicensePayload license, DateTimeOffset now)
    {
        if (license.ExpiresAt is null) return new LicenseValidation(LicenseStatus.Valid, null, null);
        if (now <= license.ExpiresAt) return new LicenseValidation(LicenseStatus.Valid, null, license.ExpiresAt);
        var grace = license.GraceUntil ?? license.ExpiresAt.Value + GracePeriod;
        if (now <= grace)
            return new LicenseValidation(LicenseStatus.Warning, "Лицензия просрочена, идёт льготный период.", grace);
        return new LicenseValidation(LicenseStatus.ExpiredNoGrace, "Срок лицензии истёк, льготный период завершён.", grace);
    }
}

/// <summary>Интерфейс верификации подписи — реализация Ed25519 в Infrastructure.</summary>
public interface ILicenseSigner
{
    bool Verify(LicensePayload payload, byte[] signature);
    byte[] Sign(LicensePayload payload);
}
