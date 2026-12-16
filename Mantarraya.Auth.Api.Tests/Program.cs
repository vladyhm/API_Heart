using System.Net;
using System.Reflection;
using System.Text;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Models.Turnno;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

if (args.Length == 2 && args[0] == "--spec014-role-screen-link-contract")
{
    Environment.ExitCode = Spec014RoleScreenLinkContractTests.Run(args[1]);
    return;
}
if (args.Length == 2 && args[0] == "--spec013-company-application-link-contract")
{
    Environment.ExitCode = Spec013CompanyApplicationLinkContractTests.Run(args[1]);
    return;
}
if (args.Length == 2 && args[0] == "--spec011-role-registration-focused-auth")
{
    Environment.ExitCode = await Spec011FocusedAuthorizationTests.RunAsync(args[1]);
    return;
}
if (args.Length == 2 && args[0] == "--spec011-role-registration-contract")
{
    Environment.ExitCode = Spec011RoleRegistrationContractTests.Run(args[1]);
    return;
}
if (args.Length == 2 && args[0] == "--spec012-user-registration-contract")
{
    Environment.ExitCode = Spec012UserRegistrationContractTests.Run(args[1]);
    return;
}
if (args.Length == 2 && args[0] == "--spec010-screen-registration-contract")
{
    Environment.ExitCode = Spec010ScreenRegistrationContractTests.Run(args[1]);
    return;
}
if (args.Length == 2 && args[0] == "--spec009-contract")
{
    Environment.ExitCode = Spec009ApplicationRegistrationContractTests.Run(args[1]);
    return;
}
if (args.Length == 3 && args[0] == "--spec007-dev-race-helper-local")
{
    Environment.ExitCode = await Spec007FinalProviderTests.RunDevRaceHelperAsync(args[1], args[2]);
    return;
}

// SPEC008: contrato y dispatch de captura tipada, solo fuentes/tests en memoria.
if (args.Length == 2 && args[0] == "--spec008-company-capture-contract")
{
    Environment.ExitCode = Spec008CompanyCaptureContractTests.Run(args[1]);
    return;
}

// SPEC007: ampliaciones focales aisladas; nunca SECRET ni DEV compartida.
if (args.Length == 3 && args[0] is "--spec007-security-local" or "--spec007-concurrency-local")
{
    Environment.ExitCode = await Spec007FinalProviderTests.RunSecurityFocalAsync(args[1], args[2], args[0] == "--spec007-concurrency-local");
    return;
}

// SPEC007: opt-in SQL real en LocalDB propia; nunca configura ni conecta DEV compartida.
if (args.Length is 3 or 4 && args[0] is "--spec007-provider-local-sql" or "--spec007-provider-http-local" or "--spec007-provider-final-local" or "--spec007-provider-chat-local" or "--spec007-provider-chat-fix-local" or "--spec007-provider-ownership-rollback-local")
{
    Environment.ExitCode = await Spec007FinalProviderTests.RunAsync(args[1], args[2], args.Length == 4 ? args[3] : null, args[0] == "--spec007-provider-http-local",args[0] == "--spec007-provider-final-local",args[0] is "--spec007-provider-chat-local" or "--spec007-provider-chat-fix-local",args[0] == "--spec007-provider-chat-fix-local",args[0] == "--spec007-provider-ownership-rollback-local");
    return;
}

if (args.Length == 2 && args[0] == "--spec005-local")
{
    Environment.ExitCode = await Spec005LocalChatTests.RunAsync(args[1]);
    return;
}

// SPEC018: sólo instancia local fija y base temporal exclusiva; nunca STAGE/DEV.
if (args.Length == 2 && args[0] == "--spec018-local-sql")
{
    Environment.ExitCode = await AlphaInventoryLocalSqlTests.RunAsync(args[1]);
    return;
}

// SPEC 021: prueba en LocalDB temporal la actualización/recuperación del lector Catalog_Search.
if (args.Length == 1 && args[0] == "--spec021-catalog-search-local-sql")
{
    Environment.ExitCode = await HinebaCatalogSearchLocalSqlTests.RunAsync();
    return;
}

// SPEC 019: fixture sintético generado y borrado en TEMP; harness usa LocalDB temporal.
if (args.Length == 1 && args[0] == "--spec019-local-sql")
{
    var path = Path.Combine(Path.GetTempPath(), $"AlphaBotSpec019_{Guid.NewGuid():N}.txt");
    var rows = new[]
    {
        FixedLine("HINEBA", "SPEC19-A", "1.0000"),
        FixedLine("HINEBA", "SPEC19-B", "2.5000"),
        FixedLine("GENERAL", "SPEC19-C", "0.0000")
    };
    try
    {
        await File.WriteAllLinesAsync(path, rows, Encoding.ASCII);
        Environment.ExitCode = await AlphaInventoryLocalSqlTests.RunAsync(path);
    }
    finally
    {
        if (File.Exists(path)) File.Delete(path);
    }
    return;
}

static string FixedLine(string warehouse, string product, string quantity) =>
    warehouse.PadRight(10) + product.PadRight(61) + quantity.PadLeft(7);

if (args.Length == 1 && args[0] == "--spec013-http-memory-probe")
{
    try { await FaceAccessSignedHttpTests.RunConcurrentMemoryProbe(); }
    catch (Exception ex) { Console.Error.WriteLine($"Probe failed: {ex.GetType().Name}: {ex.Message}"); Environment.ExitCode = 1; }
    return;
}

// Opt-in: requiere carpeta temporal sintética exclusiva y supervisor local.
if (args.Length == 2 && args[0] == "--spec013-multipart-temp-probe")
{
    try { await FaceAccessSignedHttpTests.RunMultipartTempProbe(args[1]); }
    catch (Exception ex) { Console.Error.WriteLine($"Temp probe failed: {ex.GetType().Name}: {ex.Message}"); Environment.ExitCode = 1; }
    return;
}

// SPEC 012: ejecutar únicamente dobles en memoria, antes de enumerar otras suites.
if(args.Length==2&&args[0]=="--spec012-create-manual-admin")
{
    Environment.Exit(await Spec012ManualTestAccount.RunAsync(args[1]));return;
}
if(args.Length==1&&args[0]=="--spec012-configure-test-fcm")
{
    Environment.Exit(await Spec012DeploymentPreflight.ConfigureAuthAsync("",fcm:true));return;
}
if(args.Length==1&&args[0]=="--spec012-validate-fcm")
{
    Environment.Exit(await Spec012DeploymentPreflight.ValidateFcmAsync());return;
}
if(args.Length==1&&args[0]=="--spec012-inspect-fcm")
{
    Environment.Exit(await Spec012DeploymentPreflight.InspectFcmAsync());return;
}
if(args.Length==2&&args[0]=="--spec012-remote-smoke")
{
    var result=await Spec012RemoteSmoke.RunAsync(args[1]);Environment.Exit(Spec012RemoteSmoke.CleanupNeedsAttention?2:result);return;
}
if(args.Length==1&&args[0]=="--spec012-recover-test-maintenance")
{
    Environment.Exit(await Spec012DeploymentPreflight.DeployAsync(recoverOwnMaintenance:true));return;
}
if(args.Length==2&&args[0]=="--spec012-configure-test-auth")
{
    Environment.Exit(await Spec012DeploymentPreflight.ConfigureAuthAsync(args[1]));return;
}
if(args.Length==1&&args[0]=="--spec012-deploy-api-test")
{
    Environment.Exit(await Spec012DeploymentPreflight.DeployAsync());return;
}
if(args.Length==1&&args[0]=="--spec012-deployment-preflight")
{
    Environment.Exit(await Spec012DeploymentPreflight.RunAsync());return;
}
if(args.Length==1&&args[0]=="--spec012-local-http")
{
    Environment.Exit(await Spec012EndToEndTests.RunAsync());return;
}
if (args.Length == 2 && args[0] == "--spec012-sql-preflight")
{
    Environment.Exit(await Spec012SqlValidation.PreflightAsync(args[1]));
    return;
}
if (args.Length == 2 && args[0] == "--spec012-sql-new-objects")
{
    Environment.Exit(await Spec012SqlValidation.CreateNewObjectsAsync(args[1]));
    return;
}
if (args.Length == 2 && args[0] == "--spec012-sql-fixtures")
{
    Environment.Exit(await Spec012PreRegistrationPersistenceTests.RunAsync(args[1]));
    return;
}
if(args.Length==2&&args[0]=="--spec012-sql-administration-objects")
{
    Environment.Exit(await Spec012SqlValidation.CreateAdministrationObjectsAsync(args[1]));return;
}

if (args.Length == 2 && args[0] == "--filter" && args[1] == "Spec012")
{
    Environment.Exit(Spec012TestFixtures.Run());
    return;
}

if (args.Length == 5 && args[0] == "--azure-smoke")
{
    Environment.Exit(await AzureSmokeValidation.RunAsync(args[1], args[2], args[3], DateTimeOffset.Parse(args[4])));
    return;
}

if (args.Length == 1 && args[0] == "--auth-read-gate-test")
{
    try { AuthReadGateTests.Run(); Console.WriteLine("PASS auth independent read gate"); }
    catch { Console.WriteLine("FAIL auth independent read gate"); Environment.Exit(2); }
    return;
}

if (args.Length == 1 && args[0] == "--spec003-google-auth")
{
    try
    {
        GoogleIdTokenValidatorTests.Run();
        GoogleAuthContractTests.Run();
        foreach (var test in MultiApplicationAuthTests.All)
            test.Test();
        AuthReadGateTests.Run();
        Console.WriteLine("PASS SPEC003 Google token/auth contract and traditional auth regression");
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"FAIL SPEC003 Google Auth: {exception.GetType().Name}: {exception.Message}");
        Environment.ExitCode = 1;
    }
    return;
}

if ((args.Length == 5 || args.Length == 6) && args[0] == "--performance-real-history")
{
    Environment.Exit(await ApiPerformanceValidation.RunAsync(args[1], args[2], args[3], DateTimeOffset.Parse(args[4]), args.Length == 6 ? args[5] : null));
    return;
}

if (args.Length > 0 && args[0] == "--prepare-ocr-images")
{
    await OcrImageValidation.PrepareImagesAsync(args);
    return;
}

if (args.Length > 0 && args[0] == "--ocr-images")
{
    Environment.Exit(await OcrImageValidation.RunAsync(args));
    return;
}

if (args.Length == 1 && args[0] == "--employee-phone-sql-isolated")
{
    await EmployeePhonePersistenceTests.RunAsync();
    return;
}

if (args.Length == 3 && args[0] == "--connection-targets")
{
    Environment.Exit(await ApiConnectionTargets.RunAsync(args[1], args[2]));
    return;
}

if (args.Length == 3 && args[0] == "--turnno-preflight")
{
    Environment.Exit(await TurnnoSchemaPreflight.RunAsync(args[1], args[2]));
    return;
}

if (args.Length == 3 && args[0] == "--turnno-phone-shared")
{
    await TurnnoPhoneSharedIntegration.RunAsync(args[1], args[2]);
    return;
}

if (args.Length == 3 && args[0] == "--create-auth-catalog-reader")
{
    Environment.Exit(await AuthCatalogReaderInstallation.RunAsync(args[1], args[2]));
    return;
}

if (args.Length == 3 && args[0] == "--auth-session-preflight")
{
    Environment.Exit(await AuthSessionPreflight.RunAsync(args[1], args[2]));
    return;
}

if (args.Length == 3 && args[0] == "--auth-real-http")
{
    Environment.Exit(await AuthRealHttpIntegration.RunAsync(args[1], args[2]));
    return;
}

if (args.Length == 3 && args[0] == "--ocr-real-documents")
{
    Environment.Exit(await OcrRealDocumentIntegration.RunAsync(args[1], args[2]));
    return;
}

if (args.Length == 4 && args[0] == "--shared-window-coverage")
{
    Environment.Exit(await SharedWindowCoverage.RunAsync(args[1], args[2], DateTimeOffset.Parse(args[3])));
    return;
}

var tests = new List<(string Name, Action Test)>
{
    ("Parser extracts names from separate INE lines", ParserExtractsSeparatedNameLines),
    ("Parser removes OCR spaces from CURP", ParserRemovesOcrSpacesFromCurp),
    ("Parser normalizes lowercase CURP", ParserNormalizesLowercaseCurp),
    ("Parser does not apply speculative substitutions", ParserDoesNotApplySpeculativeSubstitutions),
    ("Parser normalizes birth dates with slash dash and dot", ParserNormalizesBirthDateFormats),
    ("Parser tolerates SECCION between birth label and value", ParserToleratesSectionBetweenBirthLabelAndValue),
    ("Parser returns partial result for incomplete name evidence", ParserReturnsPartialForIncompleteNameEvidence),
    ("Document Intelligence uses page lines before aggregate content", DocumentIntelligenceUsesPageLinesBeforeContent),
    ("Document Intelligence falls back to aggregate content", DocumentIntelligenceFallsBackToAggregateContent),
    ("Register validation maps invalid request to 400 without repository call", RegisterValidationMapsInvalidRequestTo400),
    ("Register request validation accepts nullable second last name", RegisterValidationAcceptsNullableSecondLastName),
    ("Register request validation rejects future birth date", RegisterValidationRejectsFutureBirthDate),
    ("Register endpoint maps ResultCode values to expected HTTP codes", RegisterEndpointMapsResultCodes),
    ("Register response exposes success for new and existing employees", RegisterResponseSuccessSemantics),
    ("Register script returns the existing EmployeeId for duplicate CURP", RegisterScriptReturnsExistingEmployeeId),
    ("Register contract documents success and reusable duplicate response", RegisterContractDocumentsSuccess),
    ("EmployeeBiometrics scripts define FK and unique Azure Person", EmployeeBiometricsScriptsDefineConstraints),
    ("Face enrollment service uses approved Key Vault secrets and states", FaceEnrollmentServiceUsesApprovedConfiguration),
    ("Face enrollment endpoint uses the approved multipart fields", FaceEnrollmentEndpointUsesMultipartContract),
    ("Repository uses only TURNNO.RegisterEmployee stored procedure for persistence", RepositoryUsesStoredProcedureOnly),
    ("Contracts exclude numeroCelular and age from RegisterEmployeeRequest", RegisterContractExcludesPhoneAndAge),
    ("OCR form binds exact multipart field image", OcrFormBindsExactImageField)
};
tests.AddRange(IneOcrServiceTests.All);
tests.AddRange(FaceEnrollmentDiagnosticsTests.All);
tests.AddRange(EmployeeBiometricStatusTests.All);
tests.AddRange(AzureFaceIdentificationServiceTests.All);
tests.AddRange(TurnnoDeviceRequestSignatureValidatorTests.All);
tests.AddRange(FaceAccessSignedContractTests.All);
tests.AddRange(FaceAccessSignedHttpTests.All);
tests.AddRange(FaceAccessAttemptCoordinatorTests.All);
tests.AddRange(FaceAccessRetentionTests.All);
tests.AddRange(AzureFaceLivenessServiceTests.All);
tests.AddRange(FaceAccessLivenessContractTests.All);
tests.AddRange(FaceDetectionApiTests.All);
tests.AddRange(FaceDetectionTelemetryTests.All);
tests.AddRange(EmployeeBiometricHttpTests.All);
tests.AddRange(LicenseOcrParserTests.All);
tests.AddRange(LicenseLayoutTests.All);
tests.AddRange(RagTurnnoAuthorizationTests.All);
tests.AddRange(OcrTimeBudgetTests.All);
tests.AddRange(DocumentOcrHttpTests.All);
tests.AddRange(EmployeePhoneTests.All);
tests.AddRange(MultiApplicationAuthTests.All);
tests.AddRange(AuthReadGateTests.All);
tests.AddRange(OcrRegistrationFlowTests.All);
tests.AddRange(ApiCompatibilityTests.All);
tests.AddRange(HinebaCatalogContractTests.All);
tests.AddRange(InventoryApiOptimizationTests.All);
tests.AddRange(AlphaInventorySqlContractTests.All);
tests.AddRange(AlphaInventoryEndpointTests.All);
tests.AddRange(RagMarVirtualAuthorizationTests.All);
tests.AddRange(RagMarVirtualFoundryTests.All);
tests.AddRange(RagMarVirtualExplorerTests.All);
tests.AddRange(Spec006SelectablePresentationTests.All);
tests.AddRange(Spec006GeneralCatalogTests.All);
tests.AddRange(Spec006Q023RelationTests.All);
tests.AddRange(Spec004FaultInjectionTests.All);

if (args.Length == 1 && args[0] == "--spec006-catalog")
    tests = tests.Where(test => test.Name.StartsWith("SPEC006 catalog", StringComparison.Ordinal)).ToList();
else if (args.Length == 2 && args[0] == "--filter" && args[1] == "Spec013B1")
    tests = tests.Where(test => test.Name.StartsWith("SPEC013 B1", StringComparison.Ordinal)).ToList();
else if (args.Length == 2 && args[0] == "--filter")
    tests = tests.Where(test => test.Name.Contains(args[1], StringComparison.OrdinalIgnoreCase)).ToList();

var failures = new List<string>();
foreach (var test in tests)
{
    try
    {
        test.Test();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception ex)
    {
        failures.Add($"{test.Name}: {ex.Message}");
        Console.WriteLine($"FAIL {test.Name}: {ex.Message}");
    }
}

if (failures.Count > 0)
{
    Console.WriteLine();
    Console.WriteLine($"{failures.Count} test(s) failed.");
    Environment.Exit(1);
}

Console.WriteLine();
Console.WriteLine($"{tests.Count} test(s) passed.");

static void ParserExtractsSeparatedNameLines()
{
    var response = Parse("""
        INSTITUTO NACIONAL ELECTORAL
        CREDENCIAL PARA VOTAR
        NOMBRE
        HERNANDEZ
        MEJIA
        VLADIMIR
        DOMICILIO
        CURP
        HEMV831005HHGRJL14
        FECHA DE NACIMIENTO
        05/10/1983
        """);

    Equal("VLADIMIR", response.Nombre);
    Equal("HERNANDEZ", response.PrimerApellido);
    Equal("MEJIA", response.SegundoApellido);
    Equal("HEMV831005HHGRJL14", response.Curp);
    Equal("1983-10-05", response.FechaNacimiento);
    False(response.RequiereRevision, "Expected complete OCR without review.");
}

static void ParserRemovesOcrSpacesFromCurp()
{
    var response = Parse("""
        NOMBRE
        HERNANDEZ
        MEJIA
        VLADIMIR
        CURP
        H E M V 8 3 1 0 0 5 H H G R J L 1 4
        FECHA DE NACIMIENTO 05/10/1983
        """);

    Equal("HEMV831005HHGRJL14", response.Curp);
}

static void ParserNormalizesLowercaseCurp()
{
    var response = Parse("""
        NOMBRE
        HERNANDEZ
        MEJIA
        VLADIMIR
        curp hemv831005hhgrjl14
        FECHA DE NACIMIENTO 05-10-1983
        """);

    Equal("HEMV831005HHGRJL14", response.Curp);
}

static void ParserDoesNotApplySpeculativeSubstitutions()
{
    var response = Parse("""
        NOMBRE
        HERNANDEZ
        MEJIA
        VLADIMIR
        CURP
        HEMV83IO05HHGRJL14
        FECHA DE NACIMIENTO 05/10/1983
        """);

    Null(response.Curp);
    ContainsItem("curp", response.CamposFaltantes);
}

static void ParserNormalizesBirthDateFormats()
{
    Equal("1983-10-05", ParseWithBirthDate("05/10/1983").FechaNacimiento);
    Equal("1983-10-05", ParseWithBirthDate("05-10-1983").FechaNacimiento);
    Equal("1983-10-05", ParseWithBirthDate("05.10.1983").FechaNacimiento);
}

static void ParserToleratesSectionBetweenBirthLabelAndValue()
{
    var response = Parse("""
        NOMBRE
        HERNANDEZ
        MEJIA
        VLADIMIR
        FECHA DE NACIMIENTO
        SECCIÓN
        05/10/1983
        CURP HEMV831005HHGRJL14
        """);

    Equal("1983-10-05", response.FechaNacimiento);
}

static void ParserReturnsPartialForIncompleteNameEvidence()
{
    var response = Parse("""
        NOMBRE
        HERNANDEZ
        CURP HEMV831005HHGRJL14
        FECHA DE NACIMIENTO 05/10/1983
        """);

    Null(response.Nombre);
    Null(response.PrimerApellido);
    True(response.RequiereRevision, "Expected partial OCR review.");
    ContainsItem("nombre", response.CamposFaltantes);
    ContainsItem("primerApellido", response.CamposFaltantes);
}

static void DocumentIntelligenceUsesPageLinesBeforeContent()
{
    var text = RunDocumentIntelligence("""
        {
          "status": "succeeded",
          "analyzeResult": {
            "content": "NOMBRE HERNANDEZ MEJIA VLADIMIR",
            "pages": [
              {
                "lines": [
                  { "content": "NOMBRE" },
                  { "content": "HERNANDEZ" },
                  { "content": "MEJIA" },
                  { "content": "VLADIMIR" }
                ]
              }
            ]
          }
        }
        """);

    Equal("NOMBRE\nHERNANDEZ\nMEJIA\nVLADIMIR", text);
}

static void DocumentIntelligenceFallsBackToAggregateContent()
{
    var text = RunDocumentIntelligence("""
        {
          "status": "succeeded",
          "analyzeResult": {
            "content": "NOMBRE HERNANDEZ MEJIA VLADIMIR"
          }
        }
        """);

    Equal("NOMBRE HERNANDEZ MEJIA VLADIMIR", text);
}

static void RegisterValidationMapsInvalidRequestTo400()
{
    var controller = CreateController();
    var result = controller.RegisterEmployee(new RegisterEmployeeRequest(), CancellationToken.None)
        .GetAwaiter()
        .GetResult();

    var badRequest = IsType<BadRequestObjectResult>(result);
    var response = IsType<RegisterEmployeeResponse>(badRequest.Value);
    Equal(2, response.ResultCode);
}

static void RegisterValidationAcceptsNullableSecondLastName()
{
    var request = ValidRegisterRequest(secondLastName: null);
    var (isValid, _, _) = InvokeValidateRegisterEmployeeRequest(request);

    True(isValid, "Expected request with null SegundoApellido to be valid.");
}

static void RegisterValidationRejectsFutureBirthDate()
{
    var request = ValidRegisterRequest(birthDate: DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-dd"));
    var (isValid, _, error) = InvokeValidateRegisterEmployeeRequest(request);

    False(isValid, "Expected future birth date to be invalid.");
    Equal("Fecha de nacimiento no puede ser futura.", error);
}

static void RegisterEndpointMapsResultCodes()
{
    var method = typeof(RagTurnnoController).GetMethod("MapResultCodeToHttpStatus", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("MapResultCodeToHttpStatus was not found.");

    Equal(StatusCodes.Status201Created, (int)method.Invoke(null, new object[] { 0 })!);
    Equal(StatusCodes.Status200OK, (int)method.Invoke(null, new object[] { 1 })!);
    Equal(StatusCodes.Status400BadRequest, (int)method.Invoke(null, new object[] { 2 })!);
    Equal(StatusCodes.Status500InternalServerError, (int)method.Invoke(null, new object[] { -1 })!);
}

static void RegisterResponseSuccessSemantics()
{
    var created = new RegisterEmployeeResponse { EmployeeId = 169, ResultCode = 0, ResultMessage = "Registro exitoso." };
    var existing = new RegisterEmployeeResponse { EmployeeId = 169, ResultCode = 1, ResultMessage = "El empleado ya se encuentra registrado." };
    var invalid = new RegisterEmployeeResponse { EmployeeId = null, ResultCode = 2, ResultMessage = "Datos inválidos." };
    var databaseError = new RegisterEmployeeResponse { EmployeeId = null, ResultCode = -1, ResultMessage = "Error." };

    True(created.Success, "ResultCode 0 with EmployeeId must be successful.");
    True(existing.Success, "ResultCode 1 with EmployeeId must be reusable success.");
    False(invalid.Success, "ResultCode 2 must not be successful.");
    False(databaseError.Success, "ResultCode -1 must not be successful.");
}

static void RegisterScriptReturnsExistingEmployeeId()
{
    var source = File.ReadAllText(Path.Combine(ProjectRoot(), "DataBase", "TURNNO", "003_CreateSP_RegisterEmployee.sql"));

    ContainsText("SET @EmployeeId = CAST(SCOPE_IDENTITY() AS BIGINT);", source);
    ContainsText("SELECT @EmployeeId = [EmployeeId]", source);
    ContainsText("WHERE [Curp] = @Curp;", source);
    ContainsText("El empleado ya se encuentra registrado.", source);
    ContainsText("ERROR_NUMBER() IN (2601, 2627)", source);
    DoesNotContainText("SELECT MAX(EmployeeId)", source);
    DoesNotContainText("TOP 1 EmployeeId", source);
    DoesNotContainText("CURP duplicada.", source);
}

static void RegisterContractDocumentsSuccess()
{
    var contract = File.ReadAllText(Path.Combine(TurnnoRoot(), "specs", "003-biometric-enrollment-employee-finalization", "contracts", "rag-turnno.openapi.yaml"));

    ContainsText("success", contract);
    ContainsText("'201':", contract);
    ContainsText("'200':", contract);
    ContainsText("resultCode 1", contract);
    ContainsText("RegisterEmployeeResponse", contract);
}

static void EmployeeBiometricsScriptsDefineConstraints()
{
    var table = File.ReadAllText(Path.Combine(ProjectRoot(), "DataBase", "TURNNO", "004_CreateTable_EmployeeBiometrics.sql"));
    var get = File.ReadAllText(Path.Combine(ProjectRoot(), "DataBase", "TURNNO", "005_CreateSP_GetEmployeeBiometric.sql"));
    var upsert = File.ReadAllText(Path.Combine(ProjectRoot(), "DataBase", "TURNNO", "006_CreateSP_UpsertEmployeeBiometric.sql"));
    var status = File.ReadAllText(Path.Combine(ProjectRoot(), "DataBase", "TURNNO", "007_CreateSP_UpdateEnrollmentStatus.sql"));

    ContainsText("FOREIGN KEY ([EmployeeId]) REFERENCES [TURNNO].[Employees]", table);
    ContainsText("CREATE UNIQUE INDEX [UX_TURNNO_EmployeeBiometrics_AzurePersonId]", table);
    ContainsText("WHERE [AzurePersonId] IS NOT NULL", table);
    ContainsText("PENDING", table);
    ContainsText("ENROLLING", table);
    ContainsText("ENROLLED", table);
    ContainsText("FAILED", table);
    ContainsText("[TURNNO].[GetEmployeeBiometric]", get);
    ContainsText("[TURNNO].[UpsertEmployeeBiometric]", upsert);
    ContainsText("[TURNNO].[UpdateEnrollmentStatus]", status);
}

static void FaceEnrollmentServiceUsesApprovedConfiguration()
{
    var source = File.ReadAllText(Path.Combine(ProjectRoot(), "Mantarraya.Auth.Api", "Services", "FaceEnrollmentService.cs"));

    ContainsText("turnno-face-endpoint", source);
    ContainsText("turnno-face-key", source);
    ContainsText("turnno-face-person-group-id", source);
    ContainsText("turnno-face-recognition-model", source);
    ContainsText("turnno-face-detection-model", source);
    ContainsText("ENROLLMENT_ALREADY_COMPLETED", source);
    ContainsText("FACE_TRAIN_TIMEOUT", source);
    ContainsText("ENROLLMENT_COMPLETED", source);
    DoesNotContainText("turnno-demo", source);
}

static void FaceEnrollmentEndpointUsesMultipartContract()
{
    var source = File.ReadAllText(Path.Combine(ProjectRoot(), "Mantarraya.Auth.Api", "Controllers", "Rag", "RagTurnnoController.cs"));

    ContainsText("face-enrollment-service", source);
    ContainsText("Name = \"employeeId\"", source);
    ContainsText("Name = \"frontal\"", source);
    ContainsText("Name = \"derecha\"", source);
    ContainsText("Name = \"izquierda\"", source);
    var service = File.ReadAllText(Path.Combine(ProjectRoot(), "Mantarraya.Auth.Api", "Services", "FaceEnrollmentService.cs"));
    ContainsText("El empleado ya se encuentra enrolado.", service);
}

static void RepositoryUsesStoredProcedureOnly()
{
    var source = File.ReadAllText(Path.Combine(ProjectRoot(), "Mantarraya.Auth.Api", "Data", "TurnnoEmployeesRepository.cs"));

    ContainsText("[TURNNO].[RegisterEmployee]", source);
    ContainsText("CommandType.StoredProcedure", source);
    DoesNotContainText("INSERT ", source);
    DoesNotContainText("UPDATE ", source);
    DoesNotContainText("DELETE ", source);
    DoesNotContainText("SELECT ", source);
    ContainsText("sql-default-connection", source);
}

static void RegisterContractExcludesPhoneAndAge()
{
    var properties = typeof(RegisterEmployeeRequest).GetProperties().Select(property => property.Name).ToArray();
    ContainsItem(nameof(RegisterEmployeeRequest.Nombre), properties);
    ContainsItem(nameof(RegisterEmployeeRequest.PrimerApellido), properties);
    ContainsItem(nameof(RegisterEmployeeRequest.SegundoApellido), properties);
    ContainsItem(nameof(RegisterEmployeeRequest.Curp), properties);
    ContainsItem(nameof(RegisterEmployeeRequest.FechaNacimiento), properties);
    DoesNotContainItem("NumeroCelular", properties);
    DoesNotContainItem("Age", properties);
    DoesNotContainItem("Edad", properties);
}

static void OcrFormBindsExactImageField()
{
    var property = typeof(RagTurnnoController.OcrIneFormRequest).GetProperty(nameof(RagTurnnoController.OcrIneFormRequest.Image))
        ?? throw new InvalidOperationException("Image property was not found.");
    var attribute = property.GetCustomAttribute<FromFormAttribute>()
        ?? throw new InvalidOperationException("FromForm attribute was not found.");

    Equal("image", attribute.Name);
}

static OcrIneResponse ParseWithBirthDate(string date)
{
    return Parse($"""
        NOMBRE
        HERNANDEZ
        MEJIA
        VLADIMIR
        CURP HEMV831005HHGRJL14
        FECHA DE NACIMIENTO {date}
        """);
}

static OcrIneResponse Parse(string text) => new IneOcrParser().Parse(text);

static string RunDocumentIntelligence(string pollBody)
{
    var handler = new QueuedHttpMessageHandler(
        new HttpResponseMessage(HttpStatusCode.Accepted)
        {
            Headers = { { "Operation-Location", "https://example.test/operation/1" } }
        },
        new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(pollBody, Encoding.UTF8, "application/json")
        });

    var service = new DocumentIntelligenceService(
        new FixedHttpClientFactory(new HttpClient(handler)),
        new StaticSecretProvider());

    using var stream = new MemoryStream(new byte[] { 1, 2, 3 });
    return service.AnalyzeReadTextAsync(stream, "image/jpeg", CancellationToken.None)
        .GetAwaiter()
        .GetResult();
}

static RagTurnnoController CreateController()
{
    var service = new DocumentIntelligenceService(
        new FixedHttpClientFactory(new HttpClient(new QueuedHttpMessageHandler())),
        new StaticSecretProvider());
    var repository = new Mantarraya.Auth.Api.Data.TurnnoEmployeesRepository(new StaticSecretProvider());
    var reader = new IneOcrService(service, new IneOcrParser(), NullLogger<IneOcrService>.Instance);
    var biometricsRepository = new Mantarraya.Auth.Api.Data.TurnnoEmployeeBiometricsRepository(new StaticSecretProvider());
    var faceEnrollmentService = new FaceEnrollmentService(
        new FixedHttpClientFactory(new HttpClient(new QueuedHttpMessageHandler())),
        new StaticSecretProvider(),
        biometricsRepository,
        new ConfigurationBuilder().Build(),
        NullLogger<FaceEnrollmentService>.Instance);
    var controller = new RagTurnnoController(reader, repository, faceEnrollmentService, NullLogger<RagTurnnoController>.Instance);
    controller.ControllerContext = new ControllerContext
    {
        HttpContext = new DefaultHttpContext()
    };
    return controller;
}

static RegisterEmployeeRequest ValidRegisterRequest(string? secondLastName = null, string birthDate = "1992-04-15") => new()
{
    Nombre = "Juan",
    PrimerApellido = "Perez",
    SegundoApellido = secondLastName,
    Curp = "PEHJ920415HDFRRN09",
    FechaNacimiento = birthDate
};

static (bool IsValid, DateOnly BirthDate, string Error) InvokeValidateRegisterEmployeeRequest(RegisterEmployeeRequest request)
{
    var method = typeof(RagTurnnoController).GetMethod("TryValidateRegisterEmployeeRequest", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("TryValidateRegisterEmployeeRequest was not found.");
    var arguments = new object?[] { request, default(DateOnly), string.Empty };
    var isValid = (bool)method.Invoke(null, arguments)!;
    return (isValid, (DateOnly)arguments[1]!, (string)arguments[2]!);
}

static string ProjectRoot()
{
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory is not null && directory.Name != "Mantarraya.Auth.Api.Tests")
    {
        directory = directory.Parent;
    }

    return directory?.Parent?.FullName
        ?? throw new InvalidOperationException("Project root not found.");
}

static string TurnnoRoot() => Path.GetFullPath(Path.Combine(ProjectRoot(), "..", "Turnno"));

static T IsType<T>(object? value)
{
    if (value is T typed)
    {
        return typed;
    }

    throw new InvalidOperationException($"Expected {typeof(T).Name}, got {value?.GetType().Name ?? "null"}.");
}

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
    }
}

static void True(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

static void False(bool condition, string message)
{
    if (condition)
    {
        throw new InvalidOperationException(message);
    }
}

static void Null(object? value)
{
    if (value is not null)
    {
        throw new InvalidOperationException($"Expected null, got '{value}'.");
    }
}

static void ContainsItem<T>(T expected, IEnumerable<T>? values)
{
    if (values is null || !values.Contains(expected))
    {
        throw new InvalidOperationException($"Expected collection to contain '{expected}'.");
    }
}

static void ContainsText(string expected, string value)
{
    if (!value.Contains(expected, StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"Expected text to contain '{expected}'.");
    }
}

static void DoesNotContainText(string unexpected, string value)
{
    if (value.Contains(unexpected, StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException($"Expected text not to contain '{unexpected}'.");
    }
}

static void DoesNotContainItem<T>(T unexpected, IEnumerable<T> values)
{
    if (values.Contains(unexpected))
    {
        throw new InvalidOperationException($"Expected collection not to contain '{unexpected}'.");
    }
}

sealed class StaticSecretProvider : ISecretProvider
{
    public Task<string> GetSecretAsync(string name, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(name switch
        {
            "turnno-document-intelligence-endpoint" => "https://example.test",
            "turnno-document-intelligence-key" => "test-key",
            "sql-default-connection" => "Server=(local);Database=NoSqlExecuted;Integrated Security=true;TrustServerCertificate=true",
            _ => throw new InvalidOperationException($"Unexpected secret {name}.")
        });
    }
}

sealed class FixedHttpClientFactory : IHttpClientFactory
{
    private readonly HttpClient _client;

    public FixedHttpClientFactory(HttpClient client)
    {
        _client = client;
    }

    public HttpClient CreateClient(string name) => _client;
}

sealed class QueuedHttpMessageHandler : HttpMessageHandler
{
    private readonly Queue<HttpResponseMessage> _responses;

    public QueuedHttpMessageHandler(params HttpResponseMessage[] responses)
    {
        _responses = new Queue<HttpResponseMessage>(responses);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (_responses.Count == 0)
        {
            throw new InvalidOperationException("No queued HTTP response.");
        }

        return Task.FromResult(_responses.Dequeue());
    }
}



