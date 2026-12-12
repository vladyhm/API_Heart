using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

internal static class EmployeeBiometricStatusTests
{
    public static IEnumerable<(string Name, Action Test)> All =>
    [
        ("Biometric status returns NONE for an employee without biometrics", None),
        ("Biometric status returns ENROLLED and blocks enrollment", Enrolled),
        ("Biometric status returns FAILED as enrollable", Failed),
        ("Biometric status returns ENROLLING as non-enrollable", Enrolling),
        ("Biometric status returns 404 for an unknown employee", UnknownEmployee),
        ("Biometric status returns 400 for an invalid employee id", InvalidEmployee),
        ("Biometric status repository contract uses the status method", RepositoryContract)
    ];

    private static void None()
    {
        var (status, body) = Call(new EmployeeBiometricRecord { EmployeeId = 1, EnrollmentStatus = null });
        Check(status == 200 && body.Status == "NONE" && body.CanEnroll, "NONE contract failed.");
    }

    private static void Enrolled()
    {
        var (status, body) = Call(new EmployeeBiometricRecord { EmployeeId = 1, EnrollmentStatus = "ENROLLED" });
        Check(status == 200 && body.Status == "ENROLLED" && !body.CanEnroll && body.Message == "El empleado ya se encuentra enrolado.", "ENROLLED contract failed.");
    }

    private static void Failed()
    {
        var (status, body) = Call(new EmployeeBiometricRecord { EmployeeId = 1, EnrollmentStatus = "FAILED" });
        Check(status == 200 && body.Status == "FAILED" && body.CanEnroll, "FAILED contract failed.");
    }

    private static void Enrolling()
    {
        var (status, body) = Call(new EmployeeBiometricRecord { EmployeeId = 1, EnrollmentStatus = "ENROLLING" });
        Check(status == 200 && body.Status == "ENROLLING" && !body.CanEnroll, "ENROLLING contract failed.");
    }

    private static void UnknownEmployee()
    {
        var controller = Create(new FakeRepository(null));
        var result = controller.GetEmployeeBiometricStatus(99, CancellationToken.None).GetAwaiter().GetResult() as ObjectResult;
        Check(result?.StatusCode == 404, "Unknown employee must return 404.");
    }

    private static void InvalidEmployee()
    {
        var controller = Create(new FakeRepository(null));
        var result = controller.GetEmployeeBiometricStatus(0, CancellationToken.None).GetAwaiter().GetResult() as ObjectResult;
        Check(result?.StatusCode == 400, "Invalid employee id must return 400.");
    }

    private static void RepositoryContract()
    {
        var source = File.ReadAllText(Path.Combine(ProjectRoot(), "Mantarraya.Auth.Api", "Data", "TurnnoEmployeeBiometricsRepository.cs"));
        Check(source.Contains("GetStatusAsync") && source.Contains("CommandType.StoredProcedure"), "Repository status method/SP contract missing.");
        var procedure = File.ReadAllText(Path.Combine(ProjectRoot(), "DataBase", "TURNNO", "005_CreateSP_GetEmployeeBiometric.sql"));
        Check(procedure.Contains("[TURNNO].[GetEmployeeBiometric]"), "Expected biometric status stored procedure missing.");
    }

    private static (int? Status, EmployeeBiometricStatusResponse Body) Call(EmployeeBiometricRecord record)
    {
        var result = Create(new FakeRepository(record)).GetEmployeeBiometricStatus(1, CancellationToken.None).GetAwaiter().GetResult() as ObjectResult
            ?? throw new Exception("Expected object result.");
        return (result.StatusCode, (EmployeeBiometricStatusResponse)result.Value!);
    }

    private static RagTurnnoController Create(FakeRepository repository) =>
        new(null!, null!, null, repository, NullLogger<RagTurnnoController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

    private static string ProjectRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "Mantarraya.Auth.Api"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("API root not found.");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    private sealed class FakeRepository(EmployeeBiometricRecord? record) : ITurnnoEmployeeBiometricsRepository
    {
        public Task<EmployeeBiometricRecord?> GetAsync(long employeeId, CancellationToken cancellationToken) => Task.FromResult(record);
        public Task<EmployeeBiometricRecord?> GetStatusAsync(long employeeId, CancellationToken cancellationToken) => Task.FromResult(record);
        public Task<EmployeeBiometricRecord> UpsertAsync(long employeeId, string? azurePersonId, string? personGroupId, string enrollmentStatus, DateTime? enrollmentDate, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<EmployeeBiometricRecord> UpdateStatusAsync(long employeeId, string enrollmentStatus, DateTime? enrollmentDate, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
