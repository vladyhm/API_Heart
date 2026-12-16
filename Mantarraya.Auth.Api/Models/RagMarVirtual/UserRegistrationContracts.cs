using System.ComponentModel.DataAnnotations;

namespace Mantarraya.Auth.Api.Models.RagMarVirtual;

public sealed class UserRegistrationOpenRequest
{
    public Guid CreationRequestId { get; init; }
}

public sealed class UserRegistrationCaptureRequest
{
    public Guid OperationId { get; init; }
    public Guid ConversationId { get; init; }
    public Guid ViewId { get; init; }
    public int Revision { get; init; }
    public string? Field { get; init; }
    public string? Value { get; init; }
}

public sealed class UserRegistrationActionRequest
{
    public Guid OperationId { get; init; }
    public Guid ConversationId { get; init; }
    public Guid ViewId { get; init; }
    public int Revision { get; init; }
}

public sealed class UserRegistrationConfirmRequest
{
    public Guid OperationId { get; init; }
    public Guid ConversationId { get; init; }
    public Guid ViewId { get; init; }
    public int Revision { get; init; }
    public string? Password { get; set; }
}

public sealed class UserRegistrationStatusRequest { public Guid OperationId { get; init; } }
public sealed class UserRegistrationRoleSearchRequest { public Guid ApplicationId { get; init; } }

public sealed record UserRegistrationSnapshot(
    int Version, Guid ConversationId, Guid ViewId, Guid OperationId, int Revision,
    string Status, string CurrentStep, string? Email, bool? ExistingUser,
    Guid? TargetApplicationId, string? ApplicationName, string? ApplicationCode,
    int? TargetRoleId, string? RoleName, string? Name, string? Phone,
    IReadOnlyList<UserRegistrationScreen> Screens, Guid? ResultUserId,
    DateTime ExpiresAtUtc, bool CanConfirm, string Message);

public sealed record UserRegistrationScreen(int ScreenId, string Code, string? Title, string Route);
public sealed record UserRegistrationApplication(Guid ApplicationId, string Name, string Code);
public sealed record UserRegistrationRole(int RoleId, string Name, string? Description, IReadOnlyList<UserRegistrationScreen> Screens);
public sealed record UserRegistrationList<T>(IReadOnlyList<T> Items);
public sealed record UserRegistrationApiError(string Code, string Message, UserRegistrationSnapshot? Snapshot = null);

public sealed class UserRegistrationRequestValidator
{
    public static bool ValidOperation(Guid operationId, Guid conversationId, Guid viewId, int revision) =>
        operationId != Guid.Empty && conversationId != Guid.Empty && viewId != Guid.Empty && revision > 0;

    public static bool ValidEmail(string? email) => !string.IsNullOrWhiteSpace(email)
        && email.Length <= 256 && new EmailAddressAttribute().IsValid(email);
}
