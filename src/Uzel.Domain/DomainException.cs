namespace Uzel.Domain;

/// <summary>
/// Доменная ошибка с машинным кодом (пробрасывается в ProblemDetails.code).
/// </summary>
public class DomainException : Exception
{
    public string Code { get; }

    public DomainException(string code, string message) : base(message) => Code = code;
}
