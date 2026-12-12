using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

internal static class Spec005LocalChatTests
{
    public static async Task<int> RunAsync(string source)
    {
        var dir = Path.Combine(Path.GetFullPath(source), "DataBase");
        var name = "FaroSpec005_" + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = @"(localdb)\MSSQLLocalDB", InitialCatalog = "master", IntegratedSecurity = true,
            TrustServerCertificate = true, ConnectTimeout = 8, Pooling = false
        };
        var failures = 0;
        await using var master = new SqlConnection(connection.ConnectionString);
        var created = false;
        try
        {
            await master.OpenAsync();
            await Exec(master, $"CREATE DATABASE [{name}]");
            created = true;
            connection.InitialCatalog = name;
            await using var db = new SqlConnection(connection.ConnectionString);
            await db.OpenAsync();
            await Exec(db, """
                EXEC('CREATE SCHEMA security');
                EXEC('CREATE SCHEMA REFA');
                CREATE TABLE REFA.Companies(id int PRIMARY KEY);
                CREATE TABLE security.GeneralCompanies(Id uniqueidentifier PRIMARY KEY, Code nvarchar(50) UNIQUE, Name nvarchar(100), IsActive bit, CreatedAt datetime2);
                CREATE TABLE security.CompanyApplications(GeneralCompanyId uniqueidentifier, ApplicationId uniqueidentifier, IsActive bit, EnabledAt datetime2, PRIMARY KEY(GeneralCompanyId,ApplicationId));
                """);
            foreach (var entity in new[] { "Users", "Applications", "ApplicationUsers", "Roles", "Screens", "RoleScreens", "UserRoles", "DeviceRegistrations" })
                await Apply(db, Path.Combine(dir, $"security.{entity}.Table.sql"), name);
            foreach (var file in new[] { "001_RAGMarVirtual_ChatTables.sql", "002_RAGMarVirtual_ChatProcedures.sql",
                "003_RAGMarVirtual_Explorer.sql", "004_SPEC005_LikePatternEscaping.sql",
                "005_SPEC005_RemoveLegacyUserAccess.sql", "006_SPEC005_Presentation.sql",
                "007_SPEC005_RoleDescriptions.sql", "008_SPEC005_UserContactDetails.sql", "009_SPEC006_GeneralCatalogs.sql" })
                await Apply(db, Path.Combine(dir, "RAG-MarVirtual", file), name);
            var app = Guid.NewGuid();
            var admin = Guid.NewGuid();
            await Exec(db, $"""
                INSERT security.Applications(Id,Code,Name,IsActive,CreatedAt) VALUES('{app}',N'ELFARO',N'Faro QA',1,SYSUTCDATETIME());
                INSERT security.Users(Id,UserName,Email,PasswordHash,PasswordSalt,IsActive,MustChangePass,CreatedAt,Name,SalesActivationStatus,EmailActivated,IsBlocked,IsDeleted)
                 VALUES('{admin}',N'faro-test-operator',N'operator@example.test',0x01,0x02,1,1,SYSUTCDATETIME(),N'Admin sintético',1,1,0,0);
                INSERT security.ApplicationUsers(ApplicationId,UserId,IsActive,JoinedAt) VALUES('{app}','{admin}',1,SYSUTCDATETIME());
                INSERT security.Roles(Name,Description,ApplicationId) VALUES(N'FARO_ADMIN',N'Sintético','{app}');
                INSERT security.UserRoles(UserId,RoleId,AssignedAt,ApplicationId)
                 SELECT '{admin}',Id,SYSUTCDATETIME(),'{app}' FROM security.Roles WHERE ApplicationId='{app}' AND Name=N'FARO_ADMIN';
                """);
            foreach (var file in new[] { "902_SPEC005_PresentationReset.sql", "902_SPEC005_PresentationSeed.sql",
                "902_SPEC005_PresentationReset.sql", "902_SPEC005_PresentationSeed.sql" })
                await Apply(db, Path.Combine(dir, "RAG-MarVirtual", file), name);
            await Exec(db, """
                DECLARE @ExactUser UNIQUEIDENTIFIER=NEWID(), @EmailMatch UNIQUEIDENTIFIER=NEWID(),
                        @ExactAppA UNIQUEIDENTIFIER=NEWID(), @ExactAppB UNIQUEIDENTIFIER=NEWID();
                INSERT security.Applications(Id,Code,Name,IsActive,CreatedAt)
                VALUES(@ExactAppA,N'SPEC005PQA_EXACT_A',N'SPEC005PQA Aplicación exacta A',1,SYSUTCDATETIME()),
                      (@ExactAppB,N'SPEC005PQA_EXACT_B',N'SPEC005PQA Aplicación exacta B',1,SYSUTCDATETIME());
                INSERT security.Users(Id,UserName,Email,PasswordHash,PasswordSalt,IsActive,MustChangePass,CreatedAt,Name,SalesActivationStatus,EmailActivated,IsBlocked,IsDeleted)
                VALUES(@ExactUser,N'vladyhm',N'vladyhm@gmail.com',0x01,0x02,1,1,SYSUTCDATETIME(),N'Cuenta exacta sintética',1,1,0,0),
                      (@EmailMatch,N'testdeusuario',N'vladyhm@hotmail.com',0x01,0x02,1,1,SYSUTCDATETIME(),N'Coincidencia parcial sintética',1,1,0,0);
                UPDATE security.Users SET Phone=N'+52 555 010 2020' WHERE Id=@ExactUser;
                UPDATE security.Users SET Phone=N'+52 555 010 3030' WHERE Id=@EmailMatch;
                INSERT security.ApplicationUsers(ApplicationId,UserId,IsActive,JoinedAt)
                VALUES(@ExactAppA,@ExactUser,1,SYSUTCDATETIME()),(@ExactAppA,@EmailMatch,1,SYSUTCDATETIME()),
                      (@ExactAppB,@ExactUser,1,SYSUTCDATETIME());
                """);
            await Exec(db, """
                DECLARE @RoleLookupUser UNIQUEIDENTIFIER=NEWID(), @OtherRoleApp UNIQUEIDENTIFIER=NEWID(),
                        @FaroApp UNIQUEIDENTIFIER=(SELECT Id FROM security.Applications WHERE Code=N'ELFARO');
                INSERT security.Applications(Id,Code,Name,IsActive,CreatedAt)
                VALUES(@OtherRoleApp,N'SPEC005PQA_ROLE_OTHER',N'SPEC005PQA Otro sistema',1,SYSUTCDATETIME());
                INSERT security.Users(Id,UserName,Email,PasswordHash,PasswordSalt,IsActive,MustChangePass,CreatedAt,Name,SalesActivationStatus,EmailActivated,IsBlocked,IsDeleted)
                VALUES(@RoleLookupUser,N'vladyhm.roles',N'vladyhm.roles@gmail.com',0x01,0x02,1,1,SYSUTCDATETIME(),N'Vladimir QA',1,1,0,0);
                INSERT security.ApplicationUsers(ApplicationId,UserId,IsActive,JoinedAt)
                VALUES(@FaroApp,@RoleLookupUser,1,SYSUTCDATETIME()),(@OtherRoleApp,@RoleLookupUser,1,SYSUTCDATETIME());
                INSERT security.Roles(Name,Description,ApplicationId)
                VALUES(N'FARO_ROLE_QA',N'Synthetic Faro role',@FaroApp),(N'OTHER_APP_ROLE_QA',N'Synthetic other app role',@OtherRoleApp);
                INSERT security.Roles(Name,Description,ApplicationId)
                SELECT N'User',N'Rol para uso del público de la aplicación',@FaroApp
                UNION ALL SELECT N'User',N'Descripción sintética de otra aplicación',@OtherRoleApp;
                INSERT security.UserRoles(UserId,RoleId,AssignedAt,ApplicationId)
                SELECT @RoleLookupUser,Id,SYSUTCDATETIME(),ApplicationId
                FROM security.Roles WHERE Name IN (N'FARO_ROLE_QA',N'OTHER_APP_ROLE_QA');
                """);
            Console.WriteLine("PASS T005-27 preflight SQL aislado y fixture SPEC005PQA reiniciable");

            var repo = new RagMarVirtualRepository(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["Sql:ConnectionString"] = connection.ConnectionString }).Build());
            var model = new StubClassifier();
            var ctrl = Controller(repo, model, admin, app);
            // Las pruebas históricas de relaciones inyectaban intención desde un modelo doble.
            // Q020 exige recatalogar: preparar ahora un contexto real en LocalDB y proponer
            // "Todas" por el mismo resolver. Se preservan SP, autorización y asserts de salida.
            async Task<RagChatResponse> Ask(RagMarVirtualController controller, string question = "Consulta sintética", Guid? id = null)
            {
                if (question.StartsWith("Consulta", StringComparison.Ordinal) && controller == ctrl)
                {
                    var seed = model.Intent;
                    var conversation = await repo.SaveConversationTurnAsync(admin, app, null,
                        "Preparación de relación sintética", "Contexto sintético preparado", seed.RelationCode, CancellationToken.None);
                    await repo.SaveContextAsync(admin, app, conversation, seed with { ListEntityOnly = false }, DateTime.UtcNow.AddMinutes(5), CancellationToken.None);
                    model.Response = new RagChatAgentResponse("reintentar", "Todas", "¿Puedes precisar la consulta?");
                    try
                    {
                        var result = await AskRaw(controller, question, conversation);
                        await repo.SaveContextAsync(admin, app, result.ConversationId, seed, DateTime.UtcNow.AddMinutes(5), CancellationToken.None);
                        return result;
                    }
                    finally { model.Response = null; }
                }
                return await AskRaw(controller, question, id);
            }
            await Exec(db, """
                DECLARE @HinebaApp UNIQUEIDENTIFIER=NEWID(), @RevannchaApp UNIQUEIDENTIFIER=NEWID(),
                        @Carlos UNIQUEIDENTIFIER=NEWID(), @Ana UNIQUEIDENTIFIER=NEWID(),
                        @RoleUser UNIQUEIDENTIFIER=NEWID(), @RoleId INT;
                INSERT security.Applications(Id,Code,Name,IsActive,CreatedAt)
                VALUES(@HinebaApp,N'HINEBA',N'HINEBA',1,SYSUTCDATETIME()),
                      (@RevannchaApp,N'REVANNCHA',N'REVANNCHA',1,SYSUTCDATETIME());
                INSERT security.Users(Id,UserName,Email,PasswordHash,PasswordSalt,IsActive,MustChangePass,CreatedAt,Name,SalesActivationStatus,EmailActivated,IsBlocked,IsDeleted)
                VALUES(@Carlos,N'carlos.qa',N'carlos.qa@example.test',0x01,0x02,1,1,SYSUTCDATETIME(),N'Carlos Santiago Delgado',1,1,0,0),
                      (@Ana,N'hineba.ana',N'hineba.ana@example.test',0x01,0x02,1,1,SYSUTCDATETIME(),N'Ana HINEBA',1,1,0,0),
                      (@RoleUser,N'vladyhm.rev',N'vladyhm.rev@example.test',0x01,0x02,1,1,SYSUTCDATETIME(),N'Vladyhm sintético para roles',1,1,0,0);
                INSERT security.ApplicationUsers(ApplicationId,UserId,IsActive,JoinedAt)
                VALUES(@HinebaApp,@Carlos,1,SYSUTCDATETIME()),(@HinebaApp,@Ana,1,SYSUTCDATETIME()),
                      (@RevannchaApp,@RoleUser,1,SYSUTCDATETIME());
                DECLARE @Role TABLE(Id INT);
                INSERT security.Roles(Name,Description,ApplicationId) OUTPUT inserted.Id INTO @Role
                VALUES(N'SPEC006_REVANNCHA_ROLE',N'Rol sintético REVANNCHA',@RevannchaApp);
                SELECT @RoleId=Id FROM @Role;
                INSERT security.UserRoles(UserId,RoleId,AssignedAt,ApplicationId)
                VALUES(@RoleUser,@RoleId,SYSUTCDATETIME(),@RevannchaApp);
                """);
            await Case("SPEC006 Q021 general catalogs include orphan company and app with zero Foundry", async () =>
            {
                await Exec(db,"""
                    INSERT security.GeneralCompanies(Id,Code,Name,IsActive,CreatedAt)
                    VALUES(NEWID(),N'SPEC006Q021_ORPHAN_CO',N'SPEC006Q021 Orphan Company',1,SYSUTCDATETIME());
                    INSERT security.Applications(Id,Code,Name,IsActive,CreatedAt)
                    VALUES(NEWID(),N'SPEC006Q021_ORPHAN_APP',N'SPEC006Q021 Orphan Application',1,SYSUTCDATETIME());
                    """);
                foreach(var scenario in new[]{("Dame las compañías","SPEC006Q021 Orphan Company",RagChatEntityType.COMPANY),("Tráeme las aplicaciones","SPEC006Q021 Orphan Application",RagChatEntityType.APPLICATION)})
                {
                    var calls=model.Calls; var result=await Ask(ctrl,scenario.Item1);
                    Check(model.Calls==calls && result.Presentation?.Items?.Contains(scenario.Item2)==true &&
                        result.Presentation.SelectableContent?.Items?.Any(item=>item.Any(fragment=>fragment.Entity?.EntityType==scenario.Item3))==true,
                        "The general catalog lost an eligible orphan or invoked Foundry.");
                }
                foreach(var entity in Mantarraya.Auth.Api.Services.RagChatCatalogLanguage.Entities)
                {
                    var calls=model.Calls; var result=await Ask(ctrl,"Dame "+entity.Plural);
                    Check(model.Calls==calls && result.Presentation?.Items is {Count:>0},"A general catalog invoked Foundry or omitted eligible rows.");
                }
            });
            await Case("SPEC006 Q021 explicit global catalog overrides stored relational filter", async () =>
            {
                var first=await Ask(ctrl,"Qué roles tiene vladyhm.rev@example.test en REVANNCHA");
                var calls=model.Calls;
                var global=await Ask(ctrl,"Quiero ver aplicaciones",first.ConversationId);
                Check(model.Calls==calls && global.Presentation?.Items?.Contains("SPEC006Q021 Orphan Application")==true,
                    "Explicit global catalog inherited a previous user/application filter.");
                var expired=await Ask(ctrl,"Qué roles tiene vladyhm.rev@example.test en REVANNCHA");
                await Exec(db,$"UPDATE MARVIRTUAL.ChatConversationContext SET ExpiresAtUtc=DATEADD(minute,-1,SYSUTCDATETIME()) WHERE ConversationId='{expired.ConversationId}'");
                var explicitAfterExpiry=await Ask(ctrl,"Dame las aplicaciones",expired.ConversationId);
                Check(!explicitAfterExpiry.ClarificationRequired && explicitAfterExpiry.Presentation?.Items?.Contains("SPEC006Q021 Orphan Application")==true,
                    "An explicit new catalog request was mistaken for expired continuation.");
            });
            await Case("SPEC006 Q021 catalog SP authorizes operator and rejects unsupported entity", async () =>
            {
                bool denied=false;
                try { await repo.ListEntitiesAsync(Guid.NewGuid(),app,RagChatEntityType.COMPANY,CancellationToken.None); }
                catch(SqlException ex) when(ex.Number==51601){denied=true;}
                Check(denied,"Catalog SP accepted an unauthorized operator.");
                bool invalid=false;
                try { await Exec(db,$"EXEC MARVIRTUAL.Chat_ListEntities @OperatorUserId='{admin}',@OperatorApplicationId='{app}',@EntityType='PERMISSIONS'"); }
                catch(SqlException ex) when(ex.Number==51610){invalid=true;}
                Check(invalid,"Catalog SP accepted an unsupported entity.");
            });
            await Case("SPEC006 phrase users of HINEBA queries and presents synthetic rows", async () =>
            {
                var calls = model.Calls;
                var result = await Ask(ctrl, "Tráeme los usuarios de HINEBA y a qué tienen acceso");
                Check(model.Calls == calls, "La consulta determinista llamó al clasificador.");
                Check(result.Intent == "APPLICATION_USER" && result.Presentation?.Items is { Count: 2 } items &&
                    items.Any(item => item.Contains("carlos.qa", StringComparison.Ordinal) && item.Contains("Carlos Santiago Delgado", StringComparison.Ordinal)) &&
                    items.Any(item => item.Contains("hineba.ana", StringComparison.Ordinal)),
                    $"HINEBA debía devolver ambas cuentas sintéticas; intent={result.Intent}, respuesta={result.Answer}");
            });
            await Case("SPEC006 named user search matches all name parts across a middle name", async () =>
            {
                var calls = model.Calls;
                var result = await Ask(ctrl, "Busca al usuario de Carlos Delgado");
                Check(model.Calls == calls, "La búsqueda determinista llamó al clasificador.");
                Check(result.Intent == "APPLICATION_USER" && result.Presentation?.Groups is { Count: 1 } groups &&
                    groups[0].Heading.Contains("Carlos Santiago Delgado", StringComparison.Ordinal) &&
                    groups[0].Items is ["HINEBA"],
                    $"La búsqueda por nombre no devolvió Carlos Santiago Delgado; intent={result.Intent}, respuesta={result.Answer}");
            });
            await Case("SPEC006 role lookup by email and REVANNCHA returns only that application role", async () =>
            {
                var calls = model.Calls;
                var result = await Ask(ctrl, "Qué roles tiene vladyhm.rev@example.test en REVANNCHA");
                Check(model.Calls == calls, "La consulta determinista llamó al clasificador.");
                Check(result.Intent == "ROLE_USER" && result.Presentation?.Groups is { Count: 1 } groups &&
                    groups[0].Heading.Contains("REVANNCHA", StringComparison.Ordinal) &&
                    groups[0].Items is [var role] && role.Contains("SPEC006_REVANNCHA_ROLE", StringComparison.Ordinal),
                    $"La consulta debía conservar el filtro REVANNCHA; intent={result.Intent}, respuesta={result.Answer}, presentation={System.Text.Json.JsonSerializer.Serialize(result.Presentation)}");
            });
            await Case("SPEC006 Foundry interpreta typo y conserva el correo explícito del usuario", async () =>
            {
                model.Intent = new("query", null, "vladyhm.rev@example.test", null)
                {
                    RelationCode = "ROLE_USER", DirectionCode = "RIGHT_TO_LEFT", ApplicationQuery = "REVANNCHA"
                };
                var calls = model.Calls;
                var result = await Ask(ctrl, "Qué roles tiene el usasario vladyhm.rev@example.test en REVANNCHA?");
                Check(model.Calls == calls + 1, "La intención determinista incompleta debía pasar a Foundry.");
                Check(ctrl.Response.Headers["X-Faro-Agent-Action"] == "reintentar" && ctrl.Response.Headers["X-Faro-Catalog-Retry"] == "ACCEPTED", "El diagnóstico no acredita la reformulación aceptada por catálogo.");
                Check(!result.ClarificationRequired && result.Intent == "ROLE_USER" &&
                    result.Answer.Contains("SPEC006_REVANNCHA_ROLE", StringComparison.Ordinal),
                    $"Foundry debía corregir la intención y Mantarraya consultar sólo el correo exacto; respuesta={result.Answer}");
            });
            await Case("SPEC006 Q020 maps preserved explicit ROLE_USER email and application before catalog retry", async () =>
            {
                await Exec(db, """
                    DECLARE @RoleUser UNIQUEIDENTIFIER=(SELECT Id FROM security.Users WHERE Email=N'vladyhm.rev@example.test'),
                            @HinebaApp UNIQUEIDENTIFIER=(SELECT Id FROM security.Applications WHERE Code=N'HINEBA'),
                            @RoleId INT;
                    INSERT security.ApplicationUsers(ApplicationId,UserId,IsActive,JoinedAt)
                    VALUES(@HinebaApp,@RoleUser,1,SYSUTCDATETIME());
                    INSERT security.Roles(Name,Description,ApplicationId)
                    VALUES(N'SPEC006_HINEBA_ROLE',N'Rol sintético HINEBA para verificar el filtro de aplicación',@HinebaApp);
                    SELECT @RoleId=Id FROM security.Roles WHERE ApplicationId=@HinebaApp AND Name=N'SPEC006_HINEBA_ROLE';
                    INSERT security.UserRoles(UserId,RoleId,AssignedAt,ApplicationId)
                    VALUES(@RoleUser,@RoleId,SYSUTCDATETIME(),@HinebaApp);
                    """);
                const string original = "Qué roles tiene el usasario vladyhm.rev@example.test en REVANNCHA?";
                const string reformulated = "Qué roles tiene el usasario vladyhm.rev@example.test en REVANNCHA?";
                model.Response = new("reintentar", reformulated, "Consultaré los roles indicados.");
                var calls = model.Calls;
                try
                {
                    var result = await Ask(ctrl, original);
                    Check(model.Calls == calls + 1, "El fallback debe invocar al agente exactamente una vez.");
                    Check(ctrl.Response.Headers["X-Faro-Catalog-Retry"] == "ACCEPTED", "La reformulación conservada debe pasar las guardas y autorizar un único reintento.");
                    Check(!result.ClarificationRequired && result.Intent == "ROLE_USER" &&
                        result.Presentation?.Groups is { Count: 1 } groups &&
                        groups[0].Items is [var role] && role.Contains("SPEC006_REVANNCHA_ROLE", StringComparison.Ordinal) &&
                        !role.Contains("SPEC006_HINEBA_ROLE", StringComparison.Ordinal),
                        $"El catálogo debía consultar el correo y la aplicación explícitos; retry={ctrl.Response.Headers["X-Faro-Catalog-Retry"]}, intent={result.Intent}, grupos={result.Presentation?.Groups?.Count}, respuesta={result.Answer}");
                }
                finally
                {
                    model.Response = null;
                    await Exec(db, """
                        DELETE ur FROM security.UserRoles ur
                        JOIN security.Roles r ON r.Id=ur.RoleId
                        JOIN security.Applications a ON a.Id=r.ApplicationId
                        WHERE r.Name=N'SPEC006_HINEBA_ROLE' AND a.Code=N'HINEBA'
                          AND ur.UserId=(SELECT Id FROM security.Users WHERE Email=N'vladyhm.rev@example.test');
                        DELETE FROM security.Roles WHERE Name=N'SPEC006_HINEBA_ROLE'
                          AND ApplicationId=(SELECT Id FROM security.Applications WHERE Code=N'HINEBA');
                        DELETE FROM security.ApplicationUsers
                        WHERE UserId=(SELECT Id FROM security.Users WHERE Email=N'vladyhm.rev@example.test')
                          AND ApplicationId=(SELECT Id FROM security.Applications WHERE Code=N'HINEBA');
                        """);
                }
            });
            await Case("SPEC006 exact email role query remains deterministic after semantic fallback change", async () =>
            {
                var calls = model.Calls;
                var result = await Ask(ctrl, "Qué roles tiene vladyhm.rev@example.test en REVANNCHA");
                Check(model.Calls == calls, "La pregunta exacta ya reconocida no debe llamar a Foundry.");
                Check(!result.ClarificationRequired && result.Intent == "ROLE_USER" &&
                    result.Answer.Contains("SPEC006_REVANNCHA_ROLE", StringComparison.Ordinal),
                    "La consulta determinista conocida cambió su respuesta.");
            });
            await Case("SPEC006 Q020 deterministic zero preserves result without calling agent", async () =>
            {
                model.Intent = new("query", null, "vladyhm.rev@example.test", null)
                {
                    RelationCode = "ROLE_USER", DirectionCode = "RIGHT_TO_LEFT", ApplicationQuery = "HINEBA",
                    NoMatchText = "No encontré coincidencias. ¿Puedes precisar la aplicación?"
                };
                var calls = model.Calls;
                var result = await Ask(ctrl, "Qué roles tiene vladyhm.rev@example.test en HINEBA");
                Check(model.Calls == calls, "Una consulta determinista vacía no debe llamar al agente.");
                Check(!result.ClarificationRequired && result.Intent == "ROLE_USER" && result.Answer == "No encontré registros activos que coincidan con esa consulta.",
                    $"El segundo intento sin filas debía mostrar el texto noMatchText de Foundry, no una respuesta vacía genérica. Respuesta={result.Answer}");
            });
            await Case("SPEC006 Q020 accepted retry preserves safe agent no-match message when catalog returns zero rows", async () =>
            {
                const string question = "Qué roles tiene el usasario qa.t056.absent@example.test en REVANNCHA?";
                const string noMatch = "No hay resultados de acceso para ese filtro.";
                model.Response = new("reintentar",
                    "Qué roles tiene qa.t056.absent@example.test en REVANNCHA", noMatch);
                var calls = model.Calls;
                try
                {
                    var result = await Ask(ctrl, question);
                    Check(model.Calls == calls + 1, "El agente debe invocarse una sola vez.");
                    Check(ctrl.Response.Headers["X-Faro-Agent-Action"] == "reintentar" &&
                        ctrl.Response.Headers["X-Faro-Catalog-Retry"] == "ACCEPTED",
                        "La reformulación debe ser aceptada por el catálogo una sola vez.");
                    Check(!result.ClarificationRequired && result.Intent == "ROLE_USER" &&
                        result.Presentation?.Groups?.Count is null or 0 && result.Answer == noMatch,
                        "Con cero filas, la respuesta debe mostrar el mensaje seguro del agente y conservar el resultado vacío.");
                    using var serialized = System.Text.Json.JsonDocument.Parse(
                        System.Text.Json.JsonSerializer.Serialize(result, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
                    Check(serialized.RootElement.GetProperty("answer").GetString() == noMatch,
                        "El DTO serializado debe conservar el mensaje natural del agente sin sustitución.");
                }
                finally
                {
                    model.Response = null;
                }
            });
            await Case("SPEC006 Q020 accepts a bounded natural no-match sentence without a fixed opening word", async () =>
            {
                const string question = "Qué roles tiene el usasario qa.t056.absent@example.test en REVANNCHA?";
                const string naturalMessage = "Ese usuario no tiene roles registrados en REVANNCHA.";
                model.Response = new("reintentar",
                    "Qué roles tiene qa.t056.absent@example.test en REVANNCHA", naturalMessage);
                var calls = model.Calls;
                try
                {
                    var result = await Ask(ctrl, question);
                    Check(model.Calls == calls + 1 && ctrl.Response.Headers["X-Faro-Catalog-Retry"] == "ACCEPTED",
                        "El agente debe invocarse una vez y el catálogo aceptar un solo reintento.");
                    Check(!result.ClarificationRequired && result.Intent == "ROLE_USER" &&
                        result.Presentation?.Groups?.Count is null or 0 && result.Answer == naturalMessage,
                        "El mensaje plano y acotado del agente debe mostrarse tras confirmar cero filas.");
                    using var serialized = System.Text.Json.JsonDocument.Parse(
                        System.Text.Json.JsonSerializer.Serialize(result, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
                    Check(serialized.RootElement.GetProperty("answer").GetString() == naturalMessage,
                        "La respuesta HTTP serializada debe conservar el mensaje natural validado.");
                }
                finally
                {
                    model.Response = null;
                }
            });
            await Case("SPEC006 Q020 retry preserves an agent-supplied generic no-match without a second call", async () =>
            {
                const string question = "Qué roles tiene el usasario qa.t056.absent@example.test en REVANNCHA?";
                const string fallback = "No encontré registros activos que coincidan con esa consulta.";
                model.Response = new("reintentar",
                    "Qué roles tiene qa.t056.absent@example.test en REVANNCHA", fallback);
                var calls = model.Calls;
                try
                {
                    var result = await Ask(ctrl, question);
                    Check(model.Calls == calls + 1 && ctrl.Response.Headers["X-Faro-Catalog-Retry"] == "ACCEPTED",
                        "El caso controlado debe realizar una sola llamada y aceptar un retry.");
                    Check(result.Answer == fallback && result.Presentation?.Groups?.Count is null or 0,
                        "El mensaje genérico emitido por el doble debe quedar indistinguible del fallback en la respuesta serializada.");
                }
                finally
                {
                    model.Response = null;
                }
            });
            await Case("SPEC006 Q020 no-match still rejects URLs, standalone numbers and ungrounded emails", async () =>
            {
                const string question = "Qué roles tiene el usasario qa.t056.absent@example.test en REVANNCHA?";
                const string reformulation = "Qué roles tiene qa.t056.absent@example.test en REVANNCHA";
                const string fallback = "No encontré registros activos que coincidan con esa consulta.";
                var unsafeMessages = new[]
                {
                    "No hay resultados para ese filtro. https://example.test",
                    "No hay resultados para el registro 42.",
                    "No hay resultados para another.qa@example.test.",
                    "No hay resultados " + new string('x', 301)
                };
                for (var i = 0; i < unsafeMessages.Length; i++)
                {
                    var unsafeMessage = unsafeMessages[i];
                    model.Response = new("reintentar", reformulation, unsafeMessage);
                    var calls = model.Calls;
                    try
                    {
                        var result = await Ask(ctrl, question);
                        var acceptedOnce = model.Calls == calls + 1 && ctrl.Response.Headers["X-Faro-Catalog-Retry"] == "ACCEPTED";
                        var returnedFallback = result.Answer == fallback;
                        Check(acceptedOnce && returnedFallback,
                            $"El guard debe sustituir el caso no permitido; index={i}, acceptedOnce={acceptedOnce}, returnedFallback={returnedFallback}.");
                    }
                    catch (Exception ex)
                    {
                        throw new Exception($"El guard no controló el mensaje no permitido en el caso sintético index={i}; tipo={ex.GetType().Name}.");
                    }
                    finally
                    {
                        model.Response = null;
                    }
                }
            });
            await Case("SPEC006 Q020 rejects multiline/control agent messages before catalog retry", async () =>
            {
                const string question = "Qué roles tiene el usasario qa.t056.absent@example.test en REVANNCHA?";
                const string reformulation = "Qué roles tiene qa.t056.absent@example.test en REVANNCHA";
                model.Response = new("reintentar", reformulation, "Primera línea\nsegunda línea");
                var calls = model.Calls;
                try
                {
                    ctrl.Response.Headers.Remove("X-Faro-Catalog-Retry");
                    var response = await ctrl.Chat(new(question, null), CancellationToken.None);
                    var status = response is ObjectResult objectResult ? objectResult.StatusCode : null;
                    var retryState = (string?)ctrl.Response.Headers["X-Faro-Catalog-Retry"];
                    var retryNotAccepted = !string.Equals(retryState, "ACCEPTED", StringComparison.Ordinal);
                    Check(status == 502 && model.Calls == calls + 1 && retryNotAccepted,
                        $"El texto con salto/control debe fallar cerrado antes del catálogo; status={status}, oneCall={model.Calls == calls + 1}, retryNotAccepted={retryNotAccepted}.");
                }
                finally
                {
                    model.Response = null;
                }
            });
            await Case("SPEC006 Foundry clarification is surfaced naturally and does not become an empty result", async () =>
            {
                model.Intent = new("query", null, null, null)
                {
                    RelationCode = "NONE", DirectionCode = "LEFT_TO_RIGHT", NeedsClarification = true,
                    ClarificationText = "¿Qué usuario quieres consultar?"
                };
                var result = await Ask(ctrl, "¿Qué puedo averiguar?");
                Check(ctrl.Response.Headers["X-Faro-Agent-Action"] == "aclarar" && ctrl.Response.Headers["X-Faro-Catalog-Retry"] == "NOT_REQUESTED", "La aclaración no debe aparentar un reintento de catálogo.");
                Check(result.ClarificationRequired && result.Answer == model.Intent.ClarificationText &&
                    !result.Answer.Contains("No encontré registros", StringComparison.Ordinal),
                    "La aclaración natural de Foundry no se presentó correctamente.");
            });
            await Case("SPEC006 Q020 reformulation outside catalog displays agent message once", async () =>
            {
                const string message="¿Puedes indicar la entidad que quieres consultar?";
                model.Response=new("reintentar","Pregunta todavía no catalogable",message);
                var calls=model.Calls;
                try { var result=await Ask(ctrl,"Ayúdame a interpretar este pedido"); Check(result.Answer==message && result.ClarificationRequired && model.Calls==calls+1 && ctrl.Response.Headers["X-Faro-Catalog-Retry"]=="NO_MATCH" && ctrl.Response.Headers["X-Faro-Agent-Action"]=="reintentar","No-match agent text/call count changed."); }
                finally { model.Response=null; }
            });
            await Case("SPEC006 Q020 reformulation cannot remove original email or application", async () =>
            {
                foreach(var reformulation in new[]{"Dame las compañías", "Qué roles tiene otra.qa@example.test en REVANNCHA", "Qué roles tiene vladyhm.rev@example.test en HINEBA"})
                {
                    const string message="¿Puedes precisar el usuario y la aplicación?";
                    model.Response=new("reintentar",reformulation,message);
                    var calls=model.Calls;
                    try { var result=await Ask(ctrl,"Interpreta la relación para vladyhm.rev@example.test en REVANNCHA"); Check(result.Answer==message && result.ClarificationRequired && model.Calls==calls+1 && ctrl.Response.Headers["X-Faro-Catalog-Retry"]=="FILTER_REJECTED","Agent altered explicit filters."); }
                    finally { model.Response=null; }
                }
            });
            await Case("SPEC006 Q020 invalid action is controlled and never retried", async () =>
            {
                model.Response=new("sql",null,"No ejecutar"); var calls=model.Calls;
                try { var result=await ctrl.Chat(new("Interpreta este pedido no catalogable",null),CancellationToken.None); Check(result is ObjectResult{StatusCode:502} && model.Calls==calls+1,"Invalid agent action did not fail closed."); }
                finally { model.Response=null; }
            });
            await Case("SPEC006 Q020 authorization is rechecked after agent proposal", async () =>
            {
                model.Response=new("reintentar","Qué roles tiene vladyhm.rev@example.test en REVANNCHA","Revisaré la consulta.");
                model.OnClassify=()=>Exec(db,$"UPDATE security.ApplicationUsers SET IsActive=0 WHERE UserId='{admin}' AND ApplicationId='{app}'").GetAwaiter().GetResult();
                var calls=model.Calls;
                try { var result=await ctrl.Chat(new("Interpreta la relación para vladyhm.rev@example.test en REVANNCHA",null),CancellationToken.None); Check(result is ObjectResult{StatusCode:403} && model.Calls==calls+1 && ctrl.Response.Headers["X-Faro-Catalog-Retry"]=="AUTHORIZATION_REJECTED","Revoked operator reached the proposed query."); }
                finally { model.Response=null; model.OnClassify=null; await Exec(db,$"UPDATE security.ApplicationUsers SET IsActive=1 WHERE UserId='{admin}' AND ApplicationId='{app}'"); }
            });
            foreach (var relation in new[] { "COMPANY_APPLICATION", "APPLICATION_SCREEN", "SCREEN_ROLE", "ROLE_USER", "APPLICATION_USER", "USER_DEVICE" })
            foreach (var direction in new[] { "LEFT_TO_RIGHT", "RIGHT_TO_LEFT" })
            {
                var r = relation;
                var d = direction;
                await Case($"T005-27 {r} {d}", async () =>
                {
                    model.Intent = new("query", null, null, null) { RelationCode = r, DirectionCode = d };
                    var result = await Ask(ctrl);
                    Check(result.Presentation?.Groups is { Count: > 0 }, "Se esperaban resultados agrupados.");
                });
            }

            foreach (var scenario in new (string Relation, string Left, string Right)[]
            {
                ("COMPANY_APPLICATION", "SPEC005PQA_CO_A", "SPEC005PQA_APP_A"),
                ("APPLICATION_SCREEN", "SPEC005PQA_APP_A", "SPEC005PQA_SCREEN_A"),
                ("SCREEN_ROLE", "SPEC005PQA_SCREEN_A", "SPEC005PQA_ROLE_A"),
                ("ROLE_USER", "SPEC005PQA_ROLE_SECOND", "spec005pqa.vladimir.a"),
                ("APPLICATION_USER", "SPEC005PQA_APP_A", "spec005pqa.vladimir.a"),
                ("USER_DEVICE", "spec005pqa.vladimir.a", "5.0.0-test"),
            })
            foreach (var forward in new[] { true, false })
            {
                var direction = forward ? "LEFT_TO_RIGHT" : "RIGHT_TO_LEFT";
                var selection = forward ? scenario.Left : scenario.Right;
                await Case($"T005-27 seguimiento {scenario.Relation} {direction}", async () =>
                {
                    model.Intent = new("query", null, null, null)
                    {
                        RelationCode = scenario.Relation, DirectionCode = direction, ListEntityOnly = true
                    };
                    var first = await Ask(ctrl);
                    var calls = model.Calls;
                    var next = await Ask(ctrl, selection, first.ConversationId);
                    Check(model.Calls == calls, "El seguimiento llamó a Foundry.");
                    Check(next.Presentation?.Groups is { Count: > 0 } && next.Intent == scenario.Relation,
                        "El seguimiento no devolvió resultados de la relación seleccionada.");
                });
            }

            await Case("T005-28 homónimos con ID distinto y atributos comunes", async () =>
            {
                model.Intent = new("query", null, null, null) { RelationCode = "APPLICATION_USER", ApplicationQuery = "SPEC005PQA_APP_A" };
                var result = await Ask(ctrl);
                var group = result.Presentation!.Groups!.Single();
                Check(group.Items.Count == 2 && group.Items.Distinct().Count() == 2 && group.CommonAttributes is null &&
                    !group.Heading.Contains("Activa", StringComparison.OrdinalIgnoreCase) &&
                    group.Items.All(item => !item.Contains("Activa", StringComparison.OrdinalIgnoreCase)),
                    "Se esperaba un grupo con dos nombres distinguibles, sin estado Activa redundante.");
            });

            await Case("T005-09 seleccionar una cuenta tras coincidencias en consulta de aplicaciones", async () =>
            {
                model.Intent = new("query", null, "spec005pqa.vladimir", null)
                {
                    RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT"
                };
                var first = await Ask(ctrl, "¿A qué aplicaciones tiene acceso spec005pqa.vladimir?");
                Check(first.ClarificationRequired, "Se debía pedir una cuenta al detectar dos coincidencias.");
                var callsBeforeSelection = model.Calls;
                var next = await Ask(ctrl, "spec005pqa.vladimir.a", first.ConversationId);
                Check(model.Calls == callsBeforeSelection, "La elección exacta llamó de nuevo a Foundry.");
                Check(!next.ClarificationRequired && next.Intent == "APPLICATION_USER" &&
                    next.Presentation?.Groups?.Single().Items.Count == 2,
                    "Al elegir una cuenta el turno no conservó la consulta y las dos aplicaciones esperadas.");
            });

            await Case("T005-31 nombre de usuario exacto prevalece sobre coincidencia parcial de correo", async () =>
            {
                model.Intent = new("query", null, "vladyhm", null)
                {
                    RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT"
                };
                var result = await Ask(ctrl, "¿A qué aplicaciones tiene acceso vladyhm?");
                Check(!result.ClarificationRequired && result.Presentation?.Groups?.Count == 1 &&
                    result.Presentation.Groups[0].Items.Count == 2 &&
                    result.Answer.Contains("vladyhm (Cuenta exacta sintética)") && !result.Answer.Contains("Coincidencia parcial sintética"),
                    $"La búsqueda exacta debía listar sólo vladyhm. Respuesta sintética: {result.Answer}");
            });

            await Case("consulta de roles por correo filtra la aplicación ELFARO", async () =>
            {
                model.Intent = new("query", null, null, null)
                {
                    RelationCode = "ROLE_USER", DirectionCode = "LEFT_TO_RIGHT"
                };
                var result = await Ask(ctrl, "Del usuario vladyhm.roles@gmail.com que roles tiene en la aplicacion EL FARO");
                Check(!result.ClarificationRequired && result.Presentation?.Groups?.Count == 1 &&
                    result.Answer.Contains("FARO_ROLE_QA") && !result.Answer.Contains("OTHER_APP_ROLE_QA"),
                    $"La consulta debía resolver el correo y acotar a ELFARO. Respuesta sintética: {result.Answer}");
            });

            await Case("caso16 descripción de rol User sin aplicación distingue los dos roles sintéticos", async () =>
            {
                var before = model.Calls;
                model.Intent = new("query", null, null, null) { RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT" };
                var result = await Ask(ctrl, "Dame la descripción del ROL User");
                var descriptions = result.Presentation?.Groups?.Select(group => group.CommonAttributes)
                    .OrderBy(value => value, StringComparer.Ordinal).ToArray();
                Check(model.Calls == before, "La consulta determinista de descripción no debe llamar a Foundry.");
                Check(!result.ClarificationRequired && result.Presentation?.Heading == "Descripciones de roles" &&
                    descriptions is ["Descripción: Descripción sintética de otra aplicación", "Descripción: Rol para uso del público de la aplicación"],
                    $"La consulta sin filtro debe distinguir los dos roles User sintéticos por descripción. Respuesta: {result.Answer}");
            });

            await Case("caso17 variantes EL FARO y ELFARO filtran el rol User sintético de Faro", async () =>
            {
                foreach (var question in new[]
                {
                    "Dame la descripción del ROL User en EL FARO",
                    "Dame la descripción del ROL User en ELFARO"
                })
                {
                    var before = model.Calls;
                    model.Intent = new("query", null, null, null) { RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT" };
                    var result = await Ask(ctrl, question);
                    Check(model.Calls == before, "La descripción de rol conocida debe resolver sin una llamada a Foundry.");
                    Check(!result.ClarificationRequired && result.Presentation?.Heading == "Descripciones de roles" &&
                        result.Presentation.Groups is { Count: 1 } groups &&
                        groups[0].Heading.Contains("Faro QA", StringComparison.Ordinal) &&
                        groups[0].CommonAttributes == "Descripción: Rol para uso del público de la aplicación" &&
                        !result.Answer.Contains("otra aplicación", StringComparison.OrdinalIgnoreCase),
                        $"Se esperaba solo la descripción de User en ELFARO para '{question}'. Respuesta: {result.Answer}");
                }
            });

            await Case("T005-34 contacto solicita campo concreto, resuelve homónimo y evita Foundry", async () =>
            {
                var before = model.Calls;
                var phone = await Ask(ctrl, "Dame el teléfono de vladyhm");
                Check(phone.ClarificationRequired && phone.Answer.Contains("vladyhm (Cuenta exacta sintética)") &&
                    phone.Answer.Contains("testdeusuario (Coincidencia parcial sintética)"),
                    "La consulta por username parcial debía pedir elegir entre las dos cuentas.");
                Check(model.Calls == before, "La pregunta de teléfono envió una llamada a Foundry.");

                var chosen = await Ask(ctrl, "vladyhm", phone.ConversationId);
                Check(!chosen.ClarificationRequired && chosen.Answer.Contains("Teléfono: +52 555 010 2020") &&
                    !chosen.Answer.Contains("+52 555 010 3030") && chosen.Answer.Contains("vladyhm (Cuenta exacta sintética)"),
                    "La elección no devolvió únicamente el teléfono de la cuenta elegida.");
                Check(model.Calls == before, "El seguimiento de selección volvió a llamar a Foundry.");

                var email = await Ask(ctrl, "Dame el email de vladyhm@gmail.com");
                Check(!email.ClarificationRequired && email.Answer.Contains("Correo electrónico: vladyhm@gmail.com") &&
                    !email.Answer.Contains("vladyhm@hotmail.com"),
                    "La consulta de email no quedó limitada a la cuenta explícita.");
                Check(model.Calls == before, "La pregunta de email envió una llamada a Foundry.");
            });

            await Case("T005-29 cero resultados y detalle solo bajo pedido", async () =>
            {
                model.Intent = new("query", null, null, null)
                {
                    RelationCode = "APPLICATION_SCREEN", ApplicationQuery = "APP_QA_INEXISTENTE",
                    NoMatchText = "No encontré coincidencias. ¿Puedes precisar la aplicación?"
                };
                var noMatch = await Ask(ctrl);
                var expectedNoMatch = noMatch.Answer == "¿Puedes precisar la consulta?";
                var messagePresentation = noMatch.Presentation is { Kind: "message", Groups: null };
                Check(messagePresentation && expectedNoMatch,
                    $"La intención validada sin filas debe mostrar el noMatchText válido según FR-040/FR-043; messagePresentation={messagePresentation}, answerMatches={expectedNoMatch}, genericFallback={noMatch.Answer == "No encontré registros activos que coincidan con esa consulta."}, intent={noMatch.Intent}, clarification={noMatch.ClarificationRequired}.");
                model.Intent = model.Intent with { ApplicationQuery = "SPEC005PQA_APP_A" };
                Check(!(await Ask(ctrl)).Answer.Contains("/spec005pqa/"), "Se expuso una ruta por defecto.");
                Check((await Ask(ctrl, "Consulta sintética con sus rutas")).Answer.Contains("/spec005pqa/"), "Faltó la ruta solicitada.");
            });

            await Case("T005-26/30 seguimiento sin Foundry y reapertura estructurada", async () =>
            {
                model.Intent = new("query", null, "spec005pqa.vladimir.a", null) { RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT" };
                var first = await Ask(ctrl);
                var before = model.Calls;
                var second = await Ask(ctrl, "Roles", first.ConversationId);
                Check(model.Calls == before && second.Intent == "ROLE_USER", "El seguimiento no conservó el sujeto o volvió a llamar a Foundry.");
                var history = await repo.GetConversationAsync(admin, app, first.ConversationId, CancellationToken.None);
                Check(history?.Messages.Last().Presentation?.Heading == second.Presentation?.Heading, "No se conservó la presentación.");
            });

            await Case("SPEC006 T038 genéricos preservan seguimientos contextuales y catálogo sin contexto", async () =>
            {
                foreach (var (followUp, expectedRelation) in new[]
                {
                    ("Roles", "ROLE_USER"),
                    ("Aplicaciones", "APPLICATION_USER"),
                    ("Dispositivos", "USER_DEVICE")
                })
                {
                    model.Intent = new("query", null, "spec005pqa.vladimir.a", null)
                    {
                        RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT"
                    };
                    var first = await Ask(ctrl, "¿Qué aplicaciones tiene acceso spec005pqa.vladimir.a?");
                    var calls = model.Calls;
                    var second = await Ask(ctrl, followUp, first.ConversationId);
                    Check(model.Calls == calls, $"El seguimiento {followUp} llamó a Foundry.");
                    Check(second.Intent == expectedRelation && second.Presentation?.Groups is { Count: > 0 },
                        $"El seguimiento {followUp} no preservó la relación/sujeto ni devolvió los registros esperados.");
                }

                var beforeUnscoped = model.Calls;
                var unscoped = await Ask(ctrl, "Roles");
                Check(model.Calls == beforeUnscoped && unscoped.Intent == "ROLE_DESCRIPTION" &&
                    unscoped.Presentation?.Items is { Count: > 0 },
                    "Sin contexto, Roles debe listar el catálogo sin pedir una llamada al clasificador.");
            });

            await Case("SPEC006 Q019 Foundry no puede ampliar un seguimiento con filtro contextual a lista global", async () =>
            {
                const string user = "spec005pqa.context.no-device";
                const string noMatch = "No encontré coincidencias. ¿Puedes precisar la consulta?";
                model.Intent = new("query", null, user, null)
                {
                    RelationCode = "USER_DEVICE", DirectionCode = "LEFT_TO_RIGHT", NoMatchText = noMatch
                };
                var callsBefore = model.Calls;
                var first = await Ask(ctrl, $"¿Qué dispositivos tiene registrados {user}?");
                Check(first.Intent == "USER_DEVICE" && first.Presentation?.Kind == "message" && model.Calls == callsBefore,
                    $"La consulta inicial sintética sin dispositivos no devolvió cero filas de forma controlada: intent={first.Intent}, presentation={first.Presentation?.Kind}.");

                model.Intent = new("query", null, null, null)
                {
                    RelationCode = "USER_DEVICE", DirectionCode = "LEFT_TO_RIGHT", ListEntityOnly = true, NoMatchText = noMatch
                };
                var second = await Ask(ctrl, "Dispositivos", first.ConversationId);
                Check(model.Calls == callsBefore, "El seguimiento determinista sin filas no debe llamar al agente.");
                Check(second.Intent == "USER_DEVICE" && second.Presentation?.Kind == "message" && second.Answer == "No encontré registros activos que coincidan con esa consulta.",
                    "La intención de Foundry perdió el sujeto y produjo un catálogo global en lugar de mantener el filtro y confirmar cero filas.");
            });

            await Case("SPEC006 T041 Todas conserva filtros vigentes y contexto vencido pide nueva selección", async () =>
            {
                model.Intent = new("query", null, null, null)
                {
                    RelationCode = "APPLICATION_USER", DirectionCode = "LEFT_TO_RIGHT",
                    ApplicationQuery = "SPEC005PQA_APP_A", ListEntityOnly = true
                };
                var first = await Ask(ctrl, "Consulta sintética filtrada");
                var calls = model.Calls;
                var all = await Ask(ctrl, "Todas", first.ConversationId);
                Check(model.Calls == calls, "El seguimiento Todas llamó a Foundry.");
                Check(all.Intent == "APPLICATION_USER" && all.Presentation?.Groups?.Count == 1 &&
                    all.Presentation.Groups[0].Items.Count == 2 && all.Answer.Contains("SPEC005PQA Aplicación A"),
                    $"Todas no conservó relación/filtro: intent={all.Intent}; grupos={all.Presentation?.Groups?.Count}; elementos={all.Presentation?.Groups?.FirstOrDefault()?.Items.Count}; respuesta={all.Answer}");

                var callsWithoutContext = model.Calls;
                var unscoped = await Ask(ctrl, "Todas");
                Check(unscoped.ClarificationRequired && unscoped.Intent == "clarify" &&
                    model.Calls == callsWithoutContext,
                    "Todas sin contexto debe aclarar relación sin llamar al clasificador.");
                var callsAfterUnscopedClarification = model.Calls;
                var incompleteRelation = await Ask(ctrl, "Roles", unscoped.ConversationId);
                Check(incompleteRelation.ClarificationRequired && incompleteRelation.Intent == "clarify" &&
                    model.Calls == callsAfterUnscopedClarification,
                    "Un nombre de entidad no basta para convertir la aclaración de relación en consulta global.");

                model.Intent = new("query", null, "spec005pqa.vladimir.a", null)
                {
                    RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT"
                };
                var expiring = await Ask(ctrl, "Consulta con contexto por expirar");
                await Exec(db, $"UPDATE MARVIRTUAL.ChatConversationContext SET ExpiresAtUtc=DATEADD(minute,-1,SYSUTCDATETIME()) WHERE ConversationId='{expiring.ConversationId}'");
                var callsBeforeExpiredFollowUp = model.Calls;
                var expired = await Ask(ctrl, "Roles", expiring.ConversationId);
                Check(expired.ClarificationRequired && expired.Intent == "clarify" &&
                    expired.Answer.Contains("caducó", StringComparison.OrdinalIgnoreCase) &&
                    expired.Presentation?.Groups is null && model.Calls == callsBeforeExpiredFollowUp,
                    "El contexto expirado no pidió repetir la selección o cayó al catálogo global.");
            });
            await Case("T005-12 dos compañías y filtro correcto", async () =>
            {
                model.Intent = new("query", null, null, null) { RelationCode = "COMPANY_APPLICATION", CompanyQuery = "SPEC005PQA_CO_A" };
                Check((await Ask(ctrl)).Presentation?.Groups?.Single().Items.Count == 2, "La primera compañía debe tener dos aplicaciones.");
                model.Intent = model.Intent with { CompanyQuery = "SPEC005PQA_CO_B" };
                Check((await Ask(ctrl)).Presentation?.Groups?.Single().Items.Count == 1, "La segunda compañía debe tener una aplicación.");
            });

            await Case("T005-23 revocación rechaza el siguiente seguimiento", async () =>
            {
                model.Intent = new("query", null, "spec005pqa.vladimir.a", null) { RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT" };
                var session = await Ask(ctrl);
                await Exec(db, $"UPDATE security.ApplicationUsers SET IsActive=0 WHERE UserId='{admin}' AND ApplicationId='{app}'");
                try
                {
                    var calls = model.Calls;
                    var result = await ctrl.Chat(new("Roles", session.ConversationId), CancellationToken.None);
                    Check(result is ObjectResult { StatusCode: 403 } && model.Calls == calls, "La revocación debe detener el seguimiento antes del proveedor.");
                }
                finally { await Exec(db, $"UPDATE security.ApplicationUsers SET IsActive=1 WHERE UserId='{admin}' AND ApplicationId='{app}'"); }
            });

            await Case("T005-24 caducidad y limpieza del contexto", async () =>
            {
                model.Intent = new("query", null, "spec005pqa.vladimir.a", null) { RelationCode = "APPLICATION_USER", DirectionCode = "RIGHT_TO_LEFT" };
                var first = await Ask(ctrl);
                await Exec(db, $"UPDATE MARVIRTUAL.ChatConversationContext SET ExpiresAtUtc=DATEADD(minute,-1,SYSUTCDATETIME()) WHERE ConversationId='{first.ConversationId}'");
                Check(await repo.GetContextAsync(admin, app, first.ConversationId, CancellationToken.None) is null, "El contexto vencido siguió disponible.");
                var second = await Ask(ctrl);
                Check(await repo.GetContextAsync(admin, app, second.ConversationId, CancellationToken.None) is not null, "No se guardó un contexto vigente.");
                await ctrl.ClearContext(CancellationToken.None);
                Check(await repo.GetContextAsync(admin, app, second.ConversationId, CancellationToken.None) is null, "La limpieza dejó un contexto accesible.");
            });

            await Case("T005-19 historial aislado y máximo de tres", async () =>
            {
                var sql = (await File.ReadAllTextAsync(Path.Combine(dir, "RAG-MarVirtual", "901_SPEC005_ContextHistoryHarness.sql")))
                    .Replace("N'MarVirtualDb_Dev'", $"N'{name}'");
                await using var command = new SqlCommand(sql, db);
                await using var reader = await command.ExecuteReaderAsync();
                var count = 0;
                while (await reader.ReadAsync()) count++;
                Check(count == 15, "El harness de historial y contexto no generó sus quince aserciones.");
            });

            await Case("T005-14 registro de dispositivo sin secretos", async () =>
            {
                model.Intent = new("query", null, "spec005pqa.vladimir.a", null) { RelationCode = "USER_DEVICE" };
                var display = (await Ask(ctrl)).Answer;
                Check(display.Contains("5.0.0-test") && display.Contains("Último registro") &&
                    !display.Contains("SYNTHETIC_TOKEN") && !display.Contains("INSTALL_A"),
                    "La presentación perdió detalle permitido o expuso identificadores privados.");
            });

            await Case("T005-17 permiso denegado antes de Foundry", async () =>
            {
                var before = model.Calls;
                var denied = await Controller(repo, model, Guid.NewGuid(), app).Chat(new("Consulta sintética", null), CancellationToken.None);
                Check(denied is ObjectResult { StatusCode: 403 } && model.Calls == before, "La consulta sin permiso alcanzó Foundry o no devolvió 403.");
            });

            await Case("SPEC006 exact vladyhm email returns only roles in REVANNCHA", async () =>
            {
                await Exec(db, """
                    DECLARE @Vlady UNIQUEIDENTIFIER=(SELECT Id FROM security.Users WHERE Email=N'vladyhm@gmail.com'),
                            @Revanncha UNIQUEIDENTIFIER=(SELECT Id FROM security.Applications WHERE Code=N'REVANNCHA');
                    DECLARE @Role TABLE(Id INT);
                    INSERT security.ApplicationUsers(ApplicationId,UserId,IsActive,JoinedAt)
                    VALUES(@Revanncha,@Vlady,1,SYSUTCDATETIME());
                    INSERT security.Roles(Name,Description,ApplicationId) OUTPUT inserted.Id INTO @Role
                    VALUES(N'SPEC006_REVANNCHA_VLADY_ROLE',N'Rol sintético para el email consultado',@Revanncha);
                    INSERT security.UserRoles(UserId,RoleId,AssignedAt,ApplicationId)
                    SELECT @Vlady,Id,SYSUTCDATETIME(),@Revanncha FROM @Role;
                    """);
                var calls = model.Calls;
                var result = await Ask(ctrl, "Qué roles tiene vladyhm@gmail.com en REVANNCHA");
                Check(model.Calls == calls, "La pregunta exacta llamó al clasificador.");
                Check(result.Intent == "ROLE_USER" && result.Presentation?.Groups is { Count: 1 } groups &&
                    groups[0].Heading.Contains("REVANNCHA", StringComparison.Ordinal) &&
                    groups[0].Items is [var role] && role.Contains("SPEC006_REVANNCHA_VLADY_ROLE", StringComparison.Ordinal),
                    $"El email exacto debía devolver sólo su rol REVANNCHA; intent={result.Intent}, respuesta={result.Answer}, presentation={System.Text.Json.JsonSerializer.Serialize(result.Presentation)}");
            });
            await Case("SPEC006 Q021 shared fixture Load Reset Verify preserves orphan and rejects collisions", async () =>
            {
                var sharedPath=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source))!,"MarVirtualPlatform","specs","006-portapapeles-visual-chat","tests","fixtures","Chat68.SharedDev.sql");
                var fixture=await File.ReadAllTextAsync(sharedPath);
                // LocalDB efímera: se mantiene guard de DB/principal exactos, adaptando
                // únicamente los literales de destino del fixture DEV al proceso aislado.
                fixture=fixture.Replace("N'MarVirtualDb_Dev'",$"N'{name}'")
                    .Replace("USER_NAME()<>N'marvirtual_dev'","USER_NAME()<>N'dbo'")
                    .Replace("ORIGINAL_LOGIN()<>N'marvirtual_dev'","ORIGINAL_LOGIN()<>SUSER_SNAME()");
                await Exec(db,"""
                    IF NOT EXISTS(SELECT 1 FROM security.Applications WHERE Code=N'TURNNO')
                      INSERT security.Applications(Id,Code,Name,IsActive,CreatedAt) VALUES(NEWID(),N'TURNNO',N'TURNNO QA',1,SYSUTCDATETIME());
                    IF NOT EXISTS(SELECT 1 FROM security.GeneralCompanies WHERE Code=N'MarV01')
                      INSERT security.GeneralCompanies(Id,Code,Name,IsActive,CreatedAt) VALUES(NEWID(),N'MarV01',N'HINEBA Soluciones H y N',1,SYSUTCDATETIME());
                    """);
                using var checksum=new SqlCommand("SELECT CONVERT(nvarchar(64),HASHBYTES('SHA2_256',CONCAT(Name,IsActive)),2) FROM security.Applications WHERE Code=N'SPEC006Q021_ORPHAN_APP'",db);
                var before=(string)(await checksum.ExecuteScalarAsync())!;
                foreach(var action in new[]{"Load","Reset","Verify"}) await Exec(db,fixture.Replace("$(Action)",action));
                await Exec(db,"UPDATE security.Applications SET Name=N'QA drift',IsActive=0 WHERE Code=N'SPEC006CHAT68QA_APP_ORPHAN'");
                bool driftRejected=false;
                try { await Exec(db,fixture.Replace("$(Action)","Load")); }
                catch(SqlException ex) when(ex.Number==52933){driftRejected=true;}
                Check(driftRejected,"Load did not reject changed reserved orphan row.");
                await Exec(db,fixture.Replace("$(Action)","Reset"));
                await Exec(db,fixture.Replace("$(Action)","Verify"));
                await Exec(db,"UPDATE security.Applications SET Code=N'SPEC006Q021_COLLISION' WHERE Id='D5E00668-0000-4000-8000-000000000103'");
                bool collisionRejected=false;
                try { await Exec(db,fixture.Replace("$(Action)","Reset")); }
                catch(SqlException ex) when(ex.Number==52931){collisionRejected=true;}
                Check(collisionRejected,"Reset did not reject reserved orphan key collision.");
                await Exec(db,"UPDATE security.Applications SET Code=N'SPEC006CHAT68QA_APP_ORPHAN' WHERE Id='D5E00668-0000-4000-8000-000000000103'");
                await Exec(db,fixture.Replace("$(Action)","Verify"));
                Check(before==(string)(await checksum.ExecuteScalarAsync())!,"The fixture changed a non-manifest row.");
            });
            await Case("SPEC006 Q021 explicit company relation preserves filter and returns visible application names", async () =>
            {
                foreach(var alias in new[]{"compañía","empresa"})
                {
                    var calls=model.Calls;
                    var result=await Ask(ctrl,"Dame las aplicaciones de la "+alias+" SPEC006CHAT68QA_COMPANY");
                    Check(model.Calls==calls && result.Intent=="COMPANY_APPLICATION" &&
                        result.Presentation?.Groups is {Count:1} groups && groups[0].Items.Contains("SPEC006CHAT68QA App A") &&
                        groups[0].Items.Contains("SPEC006CHAT68QA App B"),
                        "The explicit company relation lost its scope or visible application names.");
                    Check(!result.Answer.Contains("SPEC006CHAT68QA_APP_A",StringComparison.Ordinal) && !result.Answer.Contains("SPEC006CHAT68QA_APP_B",StringComparison.Ordinal),
                        "Default presentation exposed technical application codes.");
                    var serialized=System.Text.Json.JsonSerializer.Serialize(result);
                    Check(!serialized.Contains("D5E00668-0000-4000-8000-000000000101",StringComparison.OrdinalIgnoreCase) &&
                        !serialized.Contains("D5E00668-0000-4000-8000-000000000102",StringComparison.OrdinalIgnoreCase),
                        "The selected application exposed its source primary key.");
                }
            });
            await Case("SPEC006 Q022 relation parser reaches the authorized SP with zero Foundry calls", async () =>
            {
                var scenarios = new[]
                {
                    ("Dame aplicaciones de la compañía SPEC005PQA Compañía A", "COMPANY_APPLICATION", "SPEC005PQA Aplicación A"),
                    ("Pásame compañías de la aplicación SPEC005PQA_APP_A", "COMPANY_APPLICATION", "SPEC005PQA Compañía A"),
                    ("Tráeme pantallas de la aplicación SPEC005PQA_APP_A", "APPLICATION_SCREEN", "SPEC005PQA Pantalla A"),
                    ("Dime aplicaciones de la pantalla SPEC005PQA_SCREEN_A", "APPLICATION_SCREEN", "SPEC005PQA Aplicación A"),
                    ("Pásame aplicaciones de la pantalla SPEC005PQA_SCREEN_A en la aplicación SPEC005PQA_APP_A", "APPLICATION_SCREEN", "SPEC005PQA Aplicación A"),
                    ("Muéstrame roles de la pantalla SPEC005PQA_SCREEN_A", "SCREEN_ROLE", "SPEC005PQA_ROLE_A"),
                    ("Enséñame pantallas del rol SPEC005PQA_ROLE_A", "SCREEN_ROLE", "SPEC005PQA Pantalla A"),
                    ("Dime roles de la pantalla SPEC005PQA_SCREEN_A en la aplicación SPEC005PQA_APP_A", "SCREEN_ROLE", "SPEC005PQA_ROLE_A"),
                    ("Lístame usuarios del rol SPEC005PQA_ROLE_A", "ROLE_USER", "spec005pqa.vladimir.a"),
                    ("Enumérame roles del usuario spec005pqa.vladimir.a", "ROLE_USER", "SPEC005PQA_ROLE_A"),
                    ("Quiero ver usuarios de la aplicación SPEC005PQA_APP_A", "APPLICATION_USER", "spec005pqa.vladimir.a"),
                    ("Dame aplicaciones del usuario spec005pqa.vladimir.a", "APPLICATION_USER", "SPEC005PQA Aplicación A"),
                    ("Tráeme dispositivos del usuario spec005pqa.vladimir.a", "USER_DEVICE", "5.0.0-test"),
                    ("Muéstrame pantallas visibles del usuario spec005pqa.vladimir.a en la aplicación SPEC005PQA_APP_A", "USER_VISIBLE_SCREENS", "SPEC005PQA Pantalla A")
                };
                var calls = model.Calls;
                foreach (var (question, relation, expected) in scenarios)
                {
                    var result = await Ask(ctrl, question);
                    Check(model.Calls == calls && result.Intent == relation && !result.ClarificationRequired &&
                        result.Answer.Contains(expected, StringComparison.OrdinalIgnoreCase),
                        $"The explicit relation query failed or called Foundry: {question}; intent={result.Intent}; clarification={result.ClarificationRequired}; answer={result.Answer}.");
                }
                var unsupportedDeviceReverse = await Ask(ctrl, "Dime usuarios del dispositivo 5.0.0-test");
                Check(unsupportedDeviceReverse.Intent == "clarify" && model.Calls == calls &&
                    unsupportedDeviceReverse.Answer.Contains("Faro no tiene un identificador aprobado", StringComparison.Ordinal),
                    "The unsupported reverse device lookup must return its local explanation without SQL/Foundry.");
            });
            await Case("SPEC006 Chat68 directed-query regression cases use the synthetic SQL fixture", async () =>
            {
                var scenarios = new[]
                {
                    ("Los roles de SPEC005PQA Pantalla A.", "SCREEN_ROLE", "SPEC005PQA_ROLE_A"),
                    ("¿Qué roles dan acceso a SPEC005PQA_SCREEN_A en la aplicación SPEC005PQA_APP_A?", "SCREEN_ROLE", "SPEC005PQA_ROLE_A"),
                    ("¿Qué pantallas tiene la aplicación SPEC005PQA_APP_A?", "APPLICATION_SCREEN", "SPEC005PQA Pantalla A"),
                    ("¿A qué aplicación pertenece la pantalla SPEC005PQA_SCREEN_A?", "APPLICATION_SCREEN", "SPEC005PQA Aplicación A"),
                    ("¿Qué pantallas concede SPEC005PQA_ROLE_A en la aplicación SPEC005PQA_APP_A?", "SCREEN_ROLE", "SPEC005PQA Pantalla A"),
                    ("¿Qué usuarios están habilitados en SPEC005PQA_APP_A?", "APPLICATION_USER", "spec005pqa.vladimir.a"),
                    ("Dame los roles de spec005pqa.vladimir.a en la aplicación SPEC005PQA_APP_A", "ROLE_USER", "SPEC005PQA_ROLE_A")
                };
                var modelCalls = model.Calls;
                foreach (var (question, relation, expected) in scenarios)
                {
                    var result = await Ask(ctrl, question);
                    var visible = string.Join(" ", (result.Presentation?.Groups?.SelectMany(group =>
                        new[] { group.Heading, string.Join(" ", group.Items) }) ?? []).Concat(result.Presentation?.Items ?? []));
                    Check(result.Intent == relation && !result.ClarificationRequired && result.Presentation?.Kind == "results" &&
                        visible.Contains(expected, StringComparison.OrdinalIgnoreCase),
                        $"La consulta no respetó la relación/filtro sintético: '{question}'; intent={result.Intent}; respuesta={result.Answer}; presentation={System.Text.Json.JsonSerializer.Serialize(result.Presentation)}.");
                }
                var companyQuery = await Ask(ctrl, "Dame aplicaciones de la compañía SPEC005PQA_CO_A");
                var allFollowup = await Ask(ctrl, "Todas", companyQuery.ConversationId);
                Check(companyQuery.Intent == "COMPANY_APPLICATION" && allFollowup.Intent == "COMPANY_APPLICATION" &&
                    allFollowup.Presentation?.Kind == "results" && allFollowup.Answer.Contains("SPEC005PQA Aplicación A", StringComparison.Ordinal),
                    "El follow-up Todas debe conservar la compañía activa y devolver sus aplicaciones.");

                var homonym = await Ask(ctrl, "¿Qué roles tiene SPEC005PQA en SPEC005PQA_APP_A?");
                var userReferences = homonym.Presentation?.SelectableContent?.Items?.SelectMany(item => item)
                    .Where(fragment => fragment.Entity?.EntityType == RagChatEntityType.USER).ToArray() ?? [];
                Check(homonym.Intent == "clarify" && homonym.ClarificationRequired && userReferences.Length == 2 &&
                    userReferences.Select(reference => reference.Entity!.EntityId).Distinct().Count() == 2,
                    $"Los homónimos deben resolverse con dos referencias USER seleccionables; intent={homonym.Intent}; refs={userReferences.Length}; answer={homonym.Answer}; presentation={System.Text.Json.JsonSerializer.Serialize(homonym.Presentation)}.");
                var selectedUser = await Ask(ctrl, "spec005pqa.vladimir.a", homonym.ConversationId);
                Check(selectedUser.Intent == "ROLE_USER" && !selectedUser.ClarificationRequired &&
                    selectedUser.Answer.Contains("SPEC005PQA_ROLE_A", StringComparison.Ordinal),
                    "Seleccionar el username debe reabrir la consulta pendiente solo para esa cuenta.");
                Check(model.Calls == modelCalls, "Las consultas deterministas de regresión llamaron a Foundry.");
            });
            await Case("SPEC006 Q021 repeated migration never overwrites and rollback drops only catalog SP", async () =>
            {
                bool existsRejected=false;
                try { await Apply(db,Path.Combine(dir,"RAG-MarVirtual","009_SPEC006_GeneralCatalogs.sql"),name); }
                catch(SqlException ex) when(ex.Number==51951){existsRejected=true;}
                Check(existsRejected,"Migration did not reject an existing catalog object.");
                await Apply(db,Path.Combine(dir,"RAG-MarVirtual","009_SPEC006_GeneralCatalogs.rollback.sql"),name);
                using var commands=new SqlCommand("SELECT IIF(OBJECT_ID(N'MARVIRTUAL.Chat_ListEntities') IS NULL AND OBJECT_ID(N'MARVIRTUAL.Chat_ExploreAccess',N'P') IS NOT NULL,1,0)",db);
                Check((int)(await commands.ExecuteScalarAsync())! == 1,"Rollback altered an existing relational operation.");
            });
        }
        catch (Exception ex)
        {
            Console.WriteLine($"BLOCKED SPEC005 entorno SQL aislado: {ex.GetType().Name}: {ex.Message}");
            failures++;
        }
        finally
        {
            if (created)
            {
                try { await Exec(master, $"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]"); }
                catch (Exception ex) { Console.WriteLine($"FAIL SPEC005 limpieza de {name}: {ex.Message}"); failures++; }
            }
        }
        return failures == 0 ? 0 : 1;

        async Task Case(string title, Func<Task> check)
        {
            try { await check(); Console.WriteLine($"PASS {title}"); }
            catch (Exception ex) { Console.WriteLine($"FAIL {title}: {ex.Message}"); failures++; }
        }
    }

    private static async Task Apply(SqlConnection db, string file, string name)
    {
        var text = (await File.ReadAllTextAsync(file)).Replace("N'MarVirtualDb_Dev'", $"N'{name}'");
        foreach (var batch in Regex.Split(text, @"(?mi)^[ \t]*GO[ \t]*\r?$"))
            if (!string.IsNullOrWhiteSpace(batch)) await Exec(db, batch);
    }

    private static async Task Exec(SqlConnection db, string sql)
    {
        await using var command = new SqlCommand(sql, db);
        await command.ExecuteNonQueryAsync();
    }

    private static RagMarVirtualController Controller(RagMarVirtualRepository repo, StubClassifier classifier, Guid admin, Guid app)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(JwtRegisteredClaimNames.Sub, admin.ToString()),
            new Claim("applicationId", app.ToString()),
            new Claim(JwtRegisteredClaimNames.Exp, DateTimeOffset.UtcNow.AddMinutes(20).ToUnixTimeSeconds().ToString())
        ], "Spec005Fixture"));
        return new(repo, classifier, NullLogger<RagMarVirtualController>.Instance)
        {
            ControllerContext = new() { HttpContext = new DefaultHttpContext { User = principal } }
        };
    }

    private static async Task<RagChatResponse> AskRaw(RagMarVirtualController ctrl, string question = "Consulta sintética", Guid? id = null)
    {
        var response = await ctrl.Chat(new(question, id), CancellationToken.None);
        return response is OkObjectResult { Value: RagChatResponse result }
            ? result : throw new Exception($"Respuesta inesperada: {(response as ObjectResult)?.StatusCode}.");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private sealed class StubClassifier : IRagChatIntentClassifier
    {
        public bool IsConfigured => true;
        public int Calls { get; private set; }
        public string LastQuestion { get; private set; } = string.Empty;
        public RagChatIntent Intent { get; set; } = new("query", null, null, null);
        public Action? OnClassify { get; set; }
        public RagChatAgentResponse? Response { get; set; }
        public Task<RagChatAgentResponse> ClassifyAsync(string question, CancellationToken ct)
        {
            Calls++;
            OnClassify?.Invoke();
            LastQuestion = question;
            if (Response is not null) return Task.FromResult(Response);
            var intent = Intent;
            if (intent.Intent == "out_of_scope") return Task.FromResult(new RagChatAgentResponse("fuera_de_alcance", null, "Consulta fuera del alcance."));
            if (intent.NeedsClarification || intent.RelationCode == "NONE") return Task.FromResult(new RagChatAgentResponse("aclarar", null, intent.ClarificationText ?? "¿Qué entidad quieres consultar?"));
            string subject = intent.SubjectQuery ?? "";
            string app = intent.ApplicationQuery ?? "SPEC005PQA_APP_A";
            var forward = intent.DirectionCode == "LEFT_TO_RIGHT";
            string canonical = (intent.RelationCode, forward) switch
            {
                ("ROLE_USER", false) => $"Qué roles tiene {subject} en {app}",
                ("ROLE_USER", true) => $"Qué usuarios tienen el rol {subject}",
                ("APPLICATION_USER", true) => $"Dame los usuarios de la aplicación {app}",
                ("APPLICATION_USER", false) => $"Qué aplicaciones tiene acceso {subject}",
                ("APPLICATION_SCREEN", _) => $"Qué pantallas tiene {app}",
                ("SCREEN_ROLE", true) => $"A qué pantallas tiene acceso el rol {subject}",
                ("SCREEN_ROLE", false) => $"Qué roles tiene la pantalla {subject}",
                ("USER_DEVICE", true) => $"Qué dispositivos tiene registrados {subject}",
                ("USER_DEVICE", false) => $"A qué usuario corresponde el dispositivo {subject}",
                ("COMPANY_APPLICATION", _) => $"Dame las aplicaciones de la compañía {intent.CompanyQuery ?? "SPEC005PQA_CO_A"}",
                _ => "Consulta no catalogable"
            };
            return Task.FromResult(new RagChatAgentResponse("reintentar", canonical, intent.NoMatchText ?? "¿Puedes precisar la consulta?"));
        }
    }
}
