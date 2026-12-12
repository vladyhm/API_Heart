namespace Mantarraya.Auth.Api.Models.Turnno;

public sealed class FaceEnrollmentOptions
{
    public int PollingIntervalSeconds { get; init; } = 2;
    public int TrainingTimeoutSeconds { get; init; } = 60;
}
