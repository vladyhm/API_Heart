using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Data.SqlClient;

/// <summary>Proveedor SQL007 real, exclusivamente en LocalDB propia. No lee secretos ni configura la API.</summary>
public static partial class Spec007FinalProviderTests
{
    const string Options="SET ANSI_NULLS ON; SET QUOTED_IDENTIFIER ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET ARITHABORT ON; SET CONCAT_NULL_YIELDS_NULL ON; SET NUMERIC_ROUNDABORT OFF;";
    static readonly Guid User=Guid.NewGuid(),App=Guid.Parse("B412433E-F36B-1410-89C1-007ABD9C3A9B"),DeniedUser=Guid.NewGuid(),OtherUser=Guid.NewGuid(),Role=Guid.NewGuid();
    sealed record Case(string Id,string Status,string? Error=null);
    sealed record Snapshot(Guid ConversationId,Guid ViewId,Guid OperationId,int Revision,string? State,string? Code,string? Name,string? CodeError,string? NameError,Guid? CompanyId,bool Replayed,bool Current);
    public static async Task<int> RunAsync(string apiRoot,string evidencePath,string? snapshotPath=null,bool httpOnly=false,bool finalChecksOnly=false,bool chatOnly=false,bool chatFixOnly=false,bool ownershipRollbackOnly=false)
    {
        var database="FaroSpec007_"+Guid.NewGuid().ToString("N");var marker=Guid.NewGuid();var cases=new List<Case>();var observations=new Dictionary<string,object>();
        var migration=snapshotPath??Path.Combine(apiRoot,"DataBase/RAG-MarVirtual/SPEC007/001_CompanyRegistration.sql");
        var source=await File.ReadAllTextAsync(migration);var sha=Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(migration)));
        if(File.Exists(evidencePath))throw new InvalidOperationException("Evidencia ya existe.");
        bool created=false,dropped=false,migrated=false;int? failedBatch=null;string? setupError=null;
        await using var master=Connection("master");
        try
        {
            await master.OpenAsync();Require(await Scalar(master,"SELECT CONVERT(int,SERVERPROPERTY('IsLocalDB'));")==1,"LOCALDB_REQUIRED");
            await Exec(master,$"CREATE DATABASE [{database}] COLLATE SQL_Latin1_General_CP1_CI_AS;");created=true;
            await using var db=Connection(database);await db.OpenAsync();await Exec(db,Options);
            await Exec(db,"EXEC sys.sp_addextendedproperty @name=N'SPEC007_FinalRunId',@value=@value;",("@value",marker.ToString()));
            await Bootstrap(db,apiRoot);
            var batches=Regex.Split(source,@"^\s*GO\s*(?:--[^\r\n]*)?$",RegexOptions.Multiline|RegexOptions.IgnoreCase);
            for(var i=0;i<batches.Length;i++)if(!string.IsNullOrWhiteSpace(batches[i])){failedBatch=i+1;await Exec(db,batches[i]);}
            migrated=true;failedBatch=null;cases.Add(new("P001-MIGRATION-COMPILES","PASS"));
            await Check("P002-MIGRATION-IDEMPOTENT",async()=>{foreach(var b in batches)if(!string.IsNullOrWhiteSpace(b))await Exec(db,b);});
            await Check("P003-AUTHORITY",async()=>{await ExpectSql(()=>Call(db,"BEGIN",user:DeniedUser,nonce:Guid.NewGuid(),request:Guid.NewGuid()),51601);Require(await Scalar(db,"SELECT COUNT(*) FROM MARVIRTUAL.CompanyRegistrationOperations;")==0,"DENIED_OPERATION_WRITTEN");});
            await Check("P004-BEGIN-REPLAY",async()=>{var n=Guid.NewGuid();var r=Guid.NewGuid();var first=await Begin(db,n,r);var retry=await Begin(db,n,r);Require(first.OperationId==retry.OperationId&&first.ViewId==retry.ViewId&&first.ConversationId==retry.ConversationId&&retry.Replayed,"BEGIN_NOT_IDEMPOTENT");});
            await Check("P005-PARTIAL-AND-UTF16",async()=>{
                var s=await Begin(db);var code="P005_"+Guid.NewGuid().ToString("N");s=await Update(db,s,true,code,true,"");
                Require(s.State=="CAPTURING"&&s.Code==code&&s.NameError=="FIELD_REQUIRED","PARTIAL_FIELD_NOT_PRESERVED");
                s=await Update(db,s,false,null,true,new string('n',101));Require(s.Code==code&&s.NameError=="FIELD_TOO_LONG","NAME_LENGTH_NOT_CHECKED");
                s=await Update(db,s,false,null,true,new string('n',98)+"🚀");Require(s.State=="READY","UTF16_VALID_BOUNDARY_REJECTED");
                s=await Update(db,s,true,new string('c',49)+"🚀",false,null);Require(s.State=="CAPTURING"&&s.CodeError=="FIELD_TOO_LONG"&&s.Name is not null,"UTF16_TOO_LONG_NOT_REJECTED");
            });
            await Check("P006-DUPLICATE-CODE-AND-NAME-INACTIVE",async()=>{
                var tag=Guid.NewGuid().ToString("N");await Exec(db,"INSERT security.GeneralCompanies(Code,Name,IsActive) VALUES(@c,@n,0);",("@c","DUP_"+tag),("@n","Nombre Ámbito "+tag));
                var s=await Begin(db);s=await Update(db,s,true," dup_"+tag+" ",true,"Nuevo "+tag);Require(s.CodeError=="CODE_EXISTS"&&s.Name=="Nuevo "+tag,"DUPLICATE_CODE_NOT_DETECTED");
                s=await Update(db,s,true,"FREE_"+tag,true," nombre ámbito "+tag+" ");Require(s.NameError=="NAME_EXISTS"&&s.Code=="FREE_"+tag,"DUPLICATE_NAME_NOT_DETECTED");
                s=await Update(db,s,false,null,true,"Nombre Ambito "+tag);Require(s.State=="READY","ACCENT_DISTINCTION_LOST");
            });
            await Check("P007-REVISION-CANCEL",async()=>{
                var s=await Ready(db);var old=s;s=await Update(db,s,false,null,true,"Changed "+Guid.NewGuid());
                await ExpectSql(()=>Call(db,"CONFIRM",old),51707);s=await Call(db,"REJECT",s);Require(s.State=="CANCELLED","REJECT_NOT_CANCELLED");
                var replay=await Call(db,"REJECT",s);Require(replay.State=="CANCELLED"&&replay.Replayed,"REJECT_NOT_IDEMPOTENT");
                Require(await Scalar(db,"SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@c;",("@c",old.Code!))==0,"REJECT_CREATED_COMPANY");
            });
            await Check("P008-VIEW-REPLACEMENT-AND-OLD-NONCE",async()=>{
                var s=await Ready(db);var nonce=Guid.NewGuid();var newer=await Call(db,"OPEN_VIEW",s,nonce:nonce);var replay=await Call(db,"OPEN_VIEW",s,nonce:nonce);
                Require(newer.ViewId==replay.ViewId&&replay.Replayed,"OPEN_VIEW_NOT_IDEMPOTENT");
                await ExpectSql(()=>Call(db,"CONFIRM",s),51706);var expired=await Call(db,"STATUS",s);Require(expired.State=="EXPIRED"||!expired.Current,"OLD_VIEW_STILL_CURRENT");
            });
            await Check("P009-COMMIT-REPLAY-NO-ASSIGNMENTS",async()=>{
                var s=await Ready(db);var accepted=await Call(db,"CONFIRM",s);Require(accepted.State=="COMMITTED"&&accepted.CompanyId.HasValue,"COMMIT_NOT_DURABLE");
                var replay=await Call(db,"CONFIRM",s);Require(replay.Replayed&&replay.CompanyId==accepted.CompanyId,"POSTCOMMIT_RETRY_DUPLICATED");
                await ExpectSql(()=>Call(db,"REJECT",accepted),51708);var reject=await Call(db,"STATUS",accepted);Require(reject.State=="COMMITTED"&&reject.CompanyId==accepted.CompanyId,"REJECT_AFTER_COMMIT_LIED");
                Require(await Scalar(db,"SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@c;",("@c",s.Code!))==1,"COMPANY_NOT_SINGLE");
                Require(await Scalar(db,"SELECT COUNT(*) FROM security.CompanyApplications WHERE GeneralCompanyId=@id;",("@id",accepted.CompanyId!.Value))==0,"UNEXPECTED_ASSIGNMENT");
                await Exec(db,"UPDATE MARVIRTUAL.CompanyRegistrationOperations SET ExpiresAtUtc=DATEADD(day,-1,SYSUTCDATETIME()) WHERE OperationId=@id;",("@id",accepted.OperationId));
                Require((await Call(db,"STATUS",accepted)).State=="COMMITTED","COMMITTED_EXPIRED");
            });
            await Check("P010-EXPIRATION-AND-REVOKED-AUTH",async()=>{
                var s=await Ready(db);await Exec(db,"UPDATE MARVIRTUAL.CompanyRegistrationOperations SET ExpiresAtUtc=DATEADD(second,-1,SYSUTCDATETIME()) WHERE OperationId=@id;",("@id",s.OperationId));
                await ExpectExpired(()=>Call(db,"CONFIRM",s));Require(await Scalar(db,"SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@code;",("@code",s.Code!))==0,"EXPIRED_COMPANY_WRITTEN");
                s=await Ready(db);await Exec(db,"UPDATE security.ApplicationUsers SET IsActive=0 WHERE UserId=@id;",("@id",User));
                try{await ExpectSql(()=>Call(db,"CONFIRM",s),51601);}finally{await Exec(db,"UPDATE security.ApplicationUsers SET IsActive=1 WHERE UserId=@id;",("@id",User));}
            });
            await Check("P011-PRECOMMIT-FAILURE-ROLLBACK",async()=>{
                var s=await Ready(db);await Exec(db,"CREATE OR ALTER TRIGGER security.Spec007FailAfterInsert ON security.GeneralCompanies AFTER INSERT AS BEGIN SET NOCOUNT ON; THROW 51990,'TEST_ONLY_PRECOMMIT_FAILURE',1; END;");
                try{await ExpectSql(()=>Call(db,"CONFIRM",s),51990);}finally{await Exec(db,"DROP TRIGGER security.Spec007FailAfterInsert;");}
                Require(await Scalar(db,"SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@code;",("@code",s.Code!))==0,"PRECOMMIT_COMPANY_SURVIVED");
                Require((await Call(db,"STATUS",s)).State=="READY","PRECOMMIT_OPERATION_COMMITTED");
            });
            await Check("P012-CONCURRENT-SAME-OPERATION",async()=>{
                var s=await Ready(db);await using var a=Connection(database);await using var b=Connection(database);await a.OpenAsync();await b.OpenAsync();await Exec(a,Options);await Exec(b,Options);
                var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                async Task<Snapshot> Work(SqlConnection c){await gate.Task;return await Call(c,"CONFIRM",s);}
                var one=Work(a);var two=Work(b);gate.SetResult();var result=await Task.WhenAll(one,two);
                Require(result.All(x=>x.State=="COMMITTED")&&result[0].CompanyId==result[1].CompanyId,"CONCURRENT_RETRY_NOT_SINGLE");
                Require(await Scalar(db,"SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@code;",("@code",s.Code!))==1,"CONCURRENT_COMPANY_DUPLICATED");
            });
            await Check("P013-HISTORY-PRUNE-COMMIT-RETRIEVAL",async()=>{
                var s=await Ready(db);var committed=await Call(db,"CONFIRM",s);
                for(var i=0;i<4;i++)await Begin(db);
                Require(await Scalar(db,"SELECT COUNT(*) FROM MARVIRTUAL.ChatConversations WHERE ConversationId=@id;",("@id",s.ConversationId))==0,"HISTORY_NOT_PRUNED");
                var status=await Call(db,"STATUS",committed);Require(status.State=="COMMITTED"&&status.CompanyId==committed.CompanyId,"PRUNE_LOST_DURABLE_RESULT");
            });
            await Check("P014-POSTCOMMIT-RESPONSE-SUPPRESSED",async()=>{
                var s=await Ready(db);bool suppressed=false;
                async Task SuppressAfterActualCommit(){var result=await Call(db,"CONFIRM",s);Require(result.State=="COMMITTED"&&await Scalar(db,"SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@code;",("@code",s.Code!))==1,"COMMIT_NOT_ACREDITED_BEFORE_LOSS");throw new IOException("TEST_ONLY_RESPONSE_SUPPRESSED_AFTER_COMMIT");}
                try{await SuppressAfterActualCommit();}catch(IOException){suppressed=true;}
                var recovered=await Call(db,"CONFIRM",s);Require(suppressed&&recovered.State=="COMMITTED"&&recovered.Replayed,"LOST_RESPONSE_NOT_RECOVERED");
                Require(await Scalar(db,"SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@code;",("@code",s.Code!))==1,"LOST_RESPONSE_DUPLICATED");
            });
            await Check("P015-CONCURRENT-DISTINCT-OPERATIONS-UNIQUE-FIELDS",async()=>{
                foreach(bool collideName in new[]{false,true}){
                    var tag=Guid.NewGuid().ToString("N");var aState=await Begin(db);aState=await Update(db,aState,true,"U_"+tag,true,"Unique "+tag);
                    var bState=await Begin(db);bState=await Update(db,bState,true,collideName?"V_"+tag:"U_"+tag,true,collideName?"Unique "+tag:"Other "+tag);
                    Require(aState.State=="READY"&&bState.State=="READY","CONCURRENT_INPUT_NOT_READY");
                    await using var a=Connection(database);await using var b=Connection(database);await a.OpenAsync();await b.OpenAsync();await Exec(a,Options);await Exec(b,Options);
                    var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    async Task<Snapshot> Work(SqlConnection c,Snapshot s){await gate.Task;return await Call(c,"CONFIRM",s);}
                    var first=Work(a,aState);var second=Work(b,bState);gate.SetResult();var result=await Task.WhenAll(first,second);
                    Require(result.Count(x=>x.State=="COMMITTED")==1,"UNIQUE_RACE_NOT_SINGLE_COMMIT");
                    Require(result.Any(x=>collideName?x.NameError=="NAME_EXISTS":x.CodeError=="CODE_EXISTS"),"UNIQUE_RACE_FIELD_ERROR_MISSING");
                }
            });
            await Check("P016-FIXTURE-FINAL-SCHEMA-COMPATIBILITY",async()=>{
                var workspace=Path.GetFullPath(Path.Combine(apiRoot,"../MarVirtualPlatform"));
                var fixture=Path.Combine(workspace,"specs/007-alta-compania-chat/tests/Invoke-Spec007Fixture.ps1");
                var manifest="handoffs/007-alta-compania-chat/evidence/DEV-provider-draft-tests/fixture-"+database+".json";
                foreach(var mode in new[]{"Load","Verify","Reset"}){
                    var start=new ProcessStartInfo("powershell.exe"){WorkingDirectory=workspace,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                    foreach(var arg in new[]{"-NoProfile","-File",fixture,"-Mode",mode,"-Database",database,"-ManifestPath",manifest})start.ArgumentList.Add(arg);
                    using var process=Process.Start(start)??throw new InvalidOperationException("FIXTURE_PROCESS_NOT_STARTED");
                    var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();await process.WaitForExitAsync();await stdout;await stderr;
                    Require(process.ExitCode==0,"FIXTURE_FINAL_SCHEMA_"+mode.ToUpperInvariant()+"_FAILED");
                }
            });
            await Check("P017-REAL-KEYS-SP-AND-PRE-RPC-SET",async()=>{
                var keys=new List<object>();
                await using(var q=new SqlCommand("SELECT name,is_persisted,COLUMNPROPERTY(object_id,name,'IsDeterministic'),COLUMNPROPERTY(object_id,name,'IsPrecise'),COLUMNPROPERTY(object_id,name,'IsIndexable') FROM sys.computed_columns WHERE object_id=OBJECT_ID(N'security.GeneralCompanies') AND name IN(N'FaroCodeKey',N'FaroNameKey') ORDER BY name;",db))
                await using(var r=await q.ExecuteReaderAsync()){while(await r.ReadAsync()){var persisted=r.GetBoolean(1);var deterministic=r.GetInt32(2);var precise=r.GetInt32(3);var indexable=r.GetInt32(4);Require(persisted&&deterministic==1&&precise==1&&indexable==1,"FINAL_KEY_NOT_INDEXABLE");keys.Add(new{Name=r.GetString(0),IsPersisted=persisted,IsDeterministic=deterministic,IsPrecise=precise,IsIndexable=indexable});}}
                Require(keys.Count==2,"FINAL_KEYS_MISSING");observations["FinalComputedKeys"]=keys;
                Require(await Scalar(db,"SELECT CONVERT(int,uses_ansi_nulls)+CONVERT(int,uses_quoted_identifier) FROM sys.sql_modules WHERE object_id=OBJECT_ID(N'MARVIRTUAL.Chat_CompanyRegistration');")==2,"FINAL_SP_CAPTURED_OPTIONS_INVALID");
                observations["FinalSpCapturedOptions"]=new{AnsiNulls=1,QuotedIdentifier=1};
                await Exec(db,"SET NUMERIC_ROUNDABORT ON;SET ANSI_WARNINGS OFF;SET ARITHABORT OFF;");observations["CallerBeforeInitialization"]=await SessionOptions(db);
                await Exec(db,Options);var actual=await SessionOptions(db);observations["SameConnectionBeforeRpc"]=actual;
                Require(actual.All(x=>x.Value==(x.Key=="NUMERIC_ROUNDABORT"?0:1)),"PRE_RPC_OPTIONS_INCOMPATIBLE");
                var s=await Ready(db);Require((await Call(db,"CONFIRM",s)).State=="COMMITTED","CORRECTED_CALLER_COULD_NOT_COMMIT");
                observations["SameConnectionAfterRpc"]=await SessionOptions(db);
            });
            await Check("P018-DUPLICATE-CODE-PREFLIGHT-NO-PARTIAL-DDL",()=>MigrationRejection(master,batches,51710,"INSERT security.GeneralCompanies(Code,Name) VALUES(N'DUP',N'One'),(N' DUP',N'Two');",observations,"DuplicateCode"));
            await Check("P019-DUPLICATE-NAME-PREFLIGHT-NO-PARTIAL-DDL",()=>MigrationRejection(master,batches,51711,"INSERT security.GeneralCompanies(Code,Name) VALUES(N'A',N'Duplicate'),(N'B',N' duplicate ');",observations,"DuplicateName"));
            await Check("P020-COMPUTED-DRIFT-REFUSED-NO-PARTIAL-DDL",()=>MigrationRejection(master,batches,51712,"ALTER TABLE security.GeneralCompanies ADD FaroCodeKey AS(Code) PERSISTED;INSERT security.GeneralCompanies(Code,Name) VALUES(N'A',N'Existing');",observations,"ComputedDrift"));
            await Check("P021-VERSION-DRIFT-REFUSED-ATOMICALLY",()=>MigrationRejection(master,batches,51712,"CREATE SCHEMA MARVIRTUAL;CREATE TABLE MARVIRTUAL.CompanyRegistrationSchemaVersion(VersionKey nvarchar(16) NOT NULL PRIMARY KEY,Signature nvarchar(64) NOT NULL);INSERT MARVIRTUAL.CompanyRegistrationSchemaVersion VALUES(N'v1',N'TEST-INCOMPATIBLE');INSERT security.GeneralCompanies(Code,Name) VALUES(N'A',N'Existing');",observations,"VersionDrift"));
            await Check("P022-HTTP-CONTRACT-REAL-POLICY-AND-REPOSITORY",()=>HttpContract(db,database,observations));
            await Check("P023-CONFIRM-REJECT-CONCURRENT-SINGLE-RESULT",async()=>{
                var s=await Ready(db);await using var a=Connection(database);await using var b=Connection(database);await a.OpenAsync();await b.OpenAsync();await Exec(a,Options);await Exec(b,Options);
                var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                async Task Work(SqlConnection c,string action){await gate.Task;try{await Call(c,action,s);}catch(SqlException ex)when(ex.Number is 51702 or 51708){}}
                var accept=Work(a,"CONFIRM");var reject=Work(b,"REJECT");gate.SetResult();await Task.WhenAll(accept,reject);
                var status=await Call(db,"STATUS",s);Require(status.State is "COMMITTED" or "CANCELLED","RACE_RESULT_NOT_TERMINAL");
                var count=await Scalar(db,"SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@code;",("@code",s.Code!));
                Require(count==(status.State=="COMMITTED"?1:0),"RACE_CANCEL_COMMIT_FALSE_RESULT");
                observations["ConfirmRejectRace"]=new{FinalState=status.State,CompanyRows=count};
            });
            await Check("P024-CHAT-CAPTURE-GRAMMAR-AND-ROUTING",()=>ChatHttpContract(db,database,apiRoot,observations,chatFixOnly));
            await Check("P025-ROLLBACK-EMPTY-AND-COMMITTED-RETENTION",()=>RollbackContract(master,batches,apiRoot,evidencePath,observations));
            await Check("P026-HTTP-AUTHORIZED-OTHER-ACTOR-OWNERSHIP",()=>OwnershipHttpContract(db,database,observations));
            async Task Check(string id,Func<Task> work){if(ownershipRollbackOnly&&id is not("P025-ROLLBACK-EMPTY-AND-COMMITTED-RETENTION" or "P026-HTTP-AUTHORIZED-OTHER-ACTOR-OWNERSHIP"))return;if(chatOnly&&id!="P024-CHAT-CAPTURE-GRAMMAR-AND-ROUTING")return;if(httpOnly&&id!="P022-HTTP-CONTRACT-REAL-POLICY-AND-REPOSITORY")return;if(finalChecksOnly&&id is not("P022-HTTP-CONTRACT-REAL-POLICY-AND-REPOSITORY" or "P023-CONFIRM-REJECT-CONCURRENT-SINGLE-RESULT"))return;try{await work();cases.Add(new(id,"PASS"));Console.WriteLine(id+": PASS");}catch(Exception ex){cases.Add(new(id,"FAIL",Safe(ex)));Console.WriteLine(id+": FAIL "+Safe(ex));}}
        }
        catch(Exception ex){setupError=Safe(ex);cases.Add(new("P001-SETUP","FAIL",setupError));Console.WriteLine("SETUP: "+setupError+" batch="+failedBatch);}
        finally
        {
            if(created){try{await using(var guard=Connection(database)){await guard.OpenAsync();Require(await Scalar(guard,"SELECT COUNT(*) FROM sys.extended_properties WHERE class=0 AND name=N'SPEC007_FinalRunId' AND CONVERT(nvarchar(36),value)=@id;",("@id",marker.ToString()))==1,"CLEANUP_MARKER_MISMATCH");}await Exec(master,$"DROP DATABASE [{database}];");dropped=true;}catch(Exception ex){cases.Add(new("CLEANUP","FAIL",Safe(ex)));}}
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(evidencePath))!);
            await File.WriteAllTextAsync(evidencePath,JsonSerializer.Serialize(new{Spec="007",Tasks=ownershipRollbackOnly?new[]{"T008","T010","T019"}:httpOnly||chatOnly?new[]{"T008"}:new[]{"T005","T008","T023"},Producer="Developer",Mode=ownershipRollbackOnly?"ROLLBACK_OWNERSHIP_FOCAL_LOCALDB":chatOnly?"CHAT_FOCAL_LOCALDB":finalChecksOnly?"FINAL_FOCAL_LOCALDB":httpOnly?"REAL_HTTP_LOCALDB":"REAL_SQL_LOCALDB",RecordedAt=TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,TimeZoneInfo.FindSystemTimeZoneById("Central Standard Time (Mexico)")),TimeZone="America/Mexico_City",Database=database,DatabaseDropped=dropped,MigrationSha256=sha,ApiAssemblySha256=Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(typeof(RagMarVirtualController).Assembly.Location))),MigrationExecuted=migrated,FailedBatch=failedBatch,SetupError=setupError,Cases=cases,Observations=observations,Limitation="SQL and typed HTTP provider real in isolated loopback testhost; synthetic authentication is confined to test assembly and normal policy plus real SQL assertion are exercised. Not Google, QA identities, browser or shared DEV migration."},new JsonSerializerOptions{WriteIndented=true}));
        }
        return cases.Any(x=>x.Status=="FAIL")||!dropped?1:0;
    }
    static async Task Bootstrap(SqlConnection db,string root)
    {
        await Exec(db,"CREATE SCHEMA security;");
        await Exec(db,"""
            CREATE TABLE security.Users(Id uniqueidentifier NOT NULL PRIMARY KEY,IsActive bit NOT NULL,IsDeleted bit NOT NULL,IsBlocked bit NOT NULL,EmailActivated bit NOT NULL,SalesActivationStatus bit NOT NULL);
            CREATE TABLE security.Applications(Id uniqueidentifier NOT NULL PRIMARY KEY,Code nvarchar(50) NOT NULL,IsActive bit NOT NULL);
            CREATE TABLE security.ApplicationUsers(UserId uniqueidentifier NOT NULL,ApplicationId uniqueidentifier NOT NULL,IsActive bit NOT NULL,PRIMARY KEY(UserId,ApplicationId));
            CREATE TABLE security.Roles(Id uniqueidentifier NOT NULL PRIMARY KEY,ApplicationId uniqueidentifier NOT NULL,Name nvarchar(100) NOT NULL);
            CREATE TABLE security.UserRoles(UserId uniqueidentifier NOT NULL,ApplicationId uniqueidentifier NOT NULL,RoleId uniqueidentifier NOT NULL,PRIMARY KEY(UserId,ApplicationId,RoleId));
            CREATE TABLE security.GeneralCompanies(Id uniqueidentifier NOT NULL CONSTRAINT DF_GeneralCompanies_Id DEFAULT NEWSEQUENTIALID(),Code nvarchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,Name nvarchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,IsActive bit NOT NULL CONSTRAINT DF_GeneralCompanies_IsActive DEFAULT(1),CreatedAt datetime2(7) NOT NULL CONSTRAINT DF_GeneralCompanies_CreatedAt DEFAULT SYSUTCDATETIME(),CONSTRAINT PK_GeneralCompanies PRIMARY KEY CLUSTERED(Id),CONSTRAINT UQ_GeneralCompanies_Code UNIQUE NONCLUSTERED(Code));
            CREATE TABLE security.CompanyApplications(GeneralCompanyId uniqueidentifier NOT NULL REFERENCES security.GeneralCompanies(Id),ApplicationId uniqueidentifier NOT NULL REFERENCES security.Applications(Id),IsActive bit NOT NULL DEFAULT(1),PRIMARY KEY(GeneralCompanyId,ApplicationId));
            """);
        await Exec(db,"INSERT security.Users VALUES(@u,1,0,0,1,1),(@d,1,0,0,1,1); INSERT security.Applications VALUES(@a,N'ELFARO',1);INSERT security.ApplicationUsers VALUES(@u,@a,1),(@d,@a,1);INSERT security.Roles VALUES(@r,@a,N'FARO_ADMIN');INSERT security.UserRoles VALUES(@u,@a,@r);",("@u",User),("@d",DeniedUser),("@a",App),("@r",Role));
        var scripts=Path.Combine(root,"DataBase/RAG-MarVirtual");
        foreach(var batch in Batches(await File.ReadAllTextAsync(Path.Combine(scripts,"001_RAGMarVirtual_ChatTables.sql"))).Skip(1))if(!string.IsNullOrWhiteSpace(batch))await Exec(db,batch);
        var procBatches=Batches(await File.ReadAllTextAsync(Path.Combine(scripts,"002_RAGMarVirtual_ChatProcedures.sql")));
        foreach(var name in new[]{"Chat_AssertFaroAdmin","Chat_SaveConversationTurn"})await Exec(db,procBatches.Single(x=>x.Contains("CREATE OR ALTER PROCEDURE MARVIRTUAL."+name,StringComparison.Ordinal)));
        await Exec(db,"ALTER TABLE MARVIRTUAL.ChatMessages ADD PresentationJson nvarchar(max) NULL;");
        var presentation=await File.ReadAllTextAsync(Path.Combine(scripts,"006_SPEC005_Presentation.sql"));
        var match=Regex.Match(presentation,@"EXEC sys\.sp_executesql N'(?<body>ALTER PROCEDURE MARVIRTUAL\.Chat_SaveConversationTurn(?:[^']|'')*)';");
        Require(match.Success,"OFFICIAL_SAVE_PROCEDURE_NOT_FOUND");await Exec(db,match.Groups["body"].Value.Replace("''","'"));
    }
    static string[] Batches(string s)=>Regex.Split(s,@"^\s*GO\s*(?:--[^\r\n]*)?$",RegexOptions.Multiline|RegexOptions.IgnoreCase);
    static Task<Snapshot> Begin(SqlConnection c,Guid? nonce=null,Guid? request=null)=>Call(c,"BEGIN",nonce:nonce??Guid.NewGuid(),request:request??Guid.NewGuid());
    static async Task<Snapshot> Ready(SqlConnection c){var s=await Begin(c);var tag=Guid.NewGuid().ToString("N");return await Update(c,s,true,"C_"+tag,true,"Company "+tag);}
    static Task<Snapshot> Update(SqlConnection c,Snapshot s,bool hasCode,string? code,bool hasName,string? name)=>Call(c,"UPDATE",s,hasCode:hasCode,code:code,hasName:hasName,name:name);
    static async Task<Snapshot> Call(SqlConnection c,string action,Snapshot? s=null,Guid? user=null,Guid? nonce=null,Guid? request=null,bool hasCode=false,string? code=null,bool hasName=false,string? name=null)
    {
        await using var cmd=new SqlCommand("MARVIRTUAL.Chat_CompanyRegistration",c){CommandType=CommandType.StoredProcedure,CommandTimeout=20};
        void P(string name,object? value)=>cmd.Parameters.AddWithValue(name,value??DBNull.Value);
        P("@Action",action);P("@OperatorUserId",user??User);P("@OperatorApplicationId",App);P("@ConversationId",s?.ConversationId);P("@ClientViewNonce",nonce);P("@ClientRequestId",request);P("@ViewId",action=="OPEN_VIEW"?null:s?.ViewId);P("@OperationId",action=="OPEN_VIEW"?null:s?.OperationId);P("@Revision",action=="OPEN_VIEW"?null:s?.Revision);P("@HasCode",hasCode);P("@Code",code);P("@HasName",hasName);P("@Name",name);P("@Question",action=="BEGIN"?"Dar de alta una compañía":null);P("@Answer",action=="BEGIN"?"Código y nombre.":null);P("@Intent",action=="BEGIN"?"company_registration":null);
        await using var r=await cmd.ExecuteReaderAsync();Require(await r.ReadAsync(),"SNAPSHOT_MISSING");
        object? V(string n)=>r[n] is DBNull?null:r[n];
        return new((Guid)(V("ConversationId")??Guid.Empty),(Guid)(V("ViewId")??Guid.Empty),(Guid)(V("OperationId")??Guid.Empty),Convert.ToInt32(V("Revision")??0),Convert.ToString(V("State")),V("Code") as string,V("Name") as string,V("CodeErrorCode") as string,V("NameErrorCode") as string,V("CompanyId") as Guid?,Convert.ToBoolean(V("Replayed")??false),Convert.ToBoolean(V("IsCurrent")??false));
    }
    static async Task ExpectSql(Func<Task<Snapshot>> work,params int[] numbers){try{await work();}catch(SqlException ex)when(numbers.Contains(ex.Number)){return;}throw new InvalidOperationException("EXPECTED_SQL_REJECTION_"+string.Join('_',numbers));}
    static async Task ExpectExpired(Func<Task<Snapshot>> work){try{var result=await work();Require(result.State=="EXPIRED","EXPIRED_SUMMARY_ACCEPTED");}catch(SqlException ex)when(ex.Number==51706){}}
    static async Task<Dictionary<string,int>> SessionOptions(SqlConnection c){var names=new[]{"ANSI_NULLS","QUOTED_IDENTIFIER","ANSI_PADDING","ANSI_WARNINGS","ARITHABORT","CONCAT_NULL_YIELDS_NULL","NUMERIC_ROUNDABORT"};await using var q=new SqlCommand("SELECT "+string.Join(',',names.Select(x=>"CONVERT(int,SESSIONPROPERTY('"+x+"'))")),c);await using var r=await q.ExecuteReaderAsync();Require(await r.ReadAsync(),"SESSION_OPTIONS_UNOBSERVABLE");return names.Select((n,i)=>(n,v:r.GetInt32(i))).ToDictionary(x=>x.n,x=>x.v);}
    static async Task MigrationRejection(SqlConnection master,string[] batches,int expected,string seed,Dictionary<string,object> observations,string key)
    {
        var database="FaroSpec007_"+Guid.NewGuid().ToString("N");var marker=Guid.NewGuid();bool dropped=false;int? observed=null;
        await Exec(master,$"CREATE DATABASE [{database}] COLLATE SQL_Latin1_General_CP1_CI_AS;");
        try{
            await using var db=Connection(database);await db.OpenAsync();await Exec(db,Options);await Exec(db,"EXEC sys.sp_addextendedproperty @name=N'SPEC007_FinalRunId',@value=@id;",("@id",marker.ToString()));
            await Exec(db,"CREATE SCHEMA security;");
            await Exec(db,"CREATE TABLE security.GeneralCompanies(Id uniqueidentifier NOT NULL DEFAULT NEWSEQUENTIALID() PRIMARY KEY,Code nvarchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL UNIQUE,Name nvarchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,IsActive bit NOT NULL DEFAULT(1),CreatedAt datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME());");
            // CREATE SCHEMA must be a separate batch; the remainder is test-owned setup.
            if(seed.StartsWith("CREATE SCHEMA MARVIRTUAL;",StringComparison.Ordinal)){await Exec(db,"CREATE SCHEMA MARVIRTUAL;");seed=seed["CREATE SCHEMA MARVIRTUAL;".Length..];}
            await Exec(db,seed);var beforeColumns=await Scalar(db,"SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'security.GeneralCompanies');");var beforeObjects=await Scalar(db,"SELECT COUNT(*) FROM sys.objects WHERE schema_id=SCHEMA_ID(N'MARVIRTUAL') AND type IN('U','P');");var beforeHash=await CompanyHash(db);
            try{foreach(var b in batches)if(!string.IsNullOrWhiteSpace(b))await Exec(db,b);}catch(SqlException ex){observed=ex.Number;}
            if(await Scalar(db,"SELECT @@TRANCOUNT;")>0)await Exec(db,"ROLLBACK TRANSACTION;");
            Require(observed==expected,"PREFLIGHT_EXPECTED_"+expected+"_ACTUAL_"+observed);
            Require(await Scalar(db,"SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'security.GeneralCompanies');")==beforeColumns,"FAILED_PREFLIGHT_LEFT_COLUMNS");
            Require(await Scalar(db,"SELECT COUNT(*) FROM sys.objects WHERE schema_id=SCHEMA_ID(N'MARVIRTUAL') AND type IN('U','P');")==beforeObjects,"FAILED_PREFLIGHT_LEFT_OBJECTS");
            Require(await CompanyHash(db)==beforeHash,"FAILED_PREFLIGHT_CHANGED_ROWS");
        }finally{
            await using(var check=Connection(database)){await check.OpenAsync();Require(await Scalar(check,"SELECT COUNT(*) FROM sys.extended_properties WHERE class=0 AND name=N'SPEC007_FinalRunId' AND CONVERT(nvarchar(36),value)=@id;",("@id",marker.ToString()))==1,"AUX_CLEANUP_MARKER_INVALID");}
            await Exec(master,$"DROP DATABASE [{database}];");dropped=true;observations[key]=new{Database=database,ObservedSqlError=observed,DatabaseDropped=dropped};
        }
    }
    static async Task<string> CompanyHash(SqlConnection db){await using var q=new SqlCommand("DECLARE @j nvarchar(max)=(SELECT Id,Code,Name,IsActive,CreatedAt FROM security.GeneralCompanies ORDER BY Id FOR JSON PATH,INCLUDE_NULL_VALUES);SELECT CONVERT(varchar(64),HASHBYTES('SHA2_256',COALESCE(@j,N'[]')),2);",db);return (string)(await q.ExecuteScalarAsync())!;}
    static async Task HttpContract(SqlConnection db,string database,Dictionary<string,object> observations)
    {
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{EnvironmentName="Testing",ContentRootPath=Path.GetTempPath()});
        builder.Configuration.Sources.Clear();builder.Configuration.AddInMemoryCollection(new Dictionary<string,string?>{{"Sql:ConnectionString",Connection(database).ConnectionString}});
        builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(RagMarVirtualController).Assembly);
        builder.Services.AddScoped<RagMarVirtualRepository>();builder.Services.AddSingleton<IRagChatIntentClassifier>(new NoClassifier());
        builder.Services.AddAuthentication("Spec007Isolated").AddScheme<AuthenticationSchemeOptions,IsolatedAuthentication>("Spec007Isolated",_=>{});
        builder.Services.AddAuthorization(RagMarVirtualAccessPolicy.Configure);
        await using var app=builder.Build();app.UseAuthentication();app.UseAuthorization();app.MapControllers();await app.StartAsync();
        var statuses=new List<object>();var errors=new List<string>();observations["HttpContract"]=statuses;
        try{
            var address=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            Require(address.StartsWith("http://127.0.0.1:",StringComparison.Ordinal),"HTTP_TESTHOST_NOT_LOOPBACK");
            using var client=new HttpClient{BaseAddress=new Uri(address),Timeout=TimeSpan.FromSeconds(20)};
            var pending=await Ready(db);object Body(Snapshot s,int? revision=null)=>new{conversationId=s.ConversationId,viewId=s.ViewId,operationId=s.OperationId,revision=revision??s.Revision};
            async Task<JsonElement> Send(string id,string route,string? alias,object body,HttpStatusCode expected,string? expectedCode=null){
                using var request=new HttpRequestMessage(HttpMethod.Post,"/api/RAG-MarVirtual/company-registration/v1/"+route){Content=JsonContent.Create(body)};
                if(alias is not null)request.Headers.Add("X-Spec007-Alias",alias);
                using var response=await client.SendAsync(request);var content=await response.Content.ReadAsStringAsync();
                JsonElement result=default;if(!string.IsNullOrWhiteSpace(content)){using var parsed=JsonDocument.Parse(content);result=parsed.RootElement.Clone();}
                string? code=result.ValueKind==JsonValueKind.Object&&result.TryGetProperty("code",out var c)?c.GetString():null;
                statuses.Add(new{Id=id,Status=(int)response.StatusCode,Code=response.IsSuccessStatusCode?null:code,Expected=(int)expected});
                if(response.StatusCode!=expected)errors.Add("HTTP_"+id+"_EXPECTED_"+(int)expected+"_ACTUAL_"+(int)response.StatusCode);
                if(expectedCode is not null&&code!=expectedCode)errors.Add("HTTP_"+id+"_ERROR_CODE_MISMATCH");return result;
            }
            await Send("H001","confirm",null,Body(pending),HttpStatusCode.Unauthorized);
            await Send("H002","confirm","A-SIN-CHAT",Body(pending),HttpStatusCode.Forbidden);
            await Send("H003","confirm","DATABASE-DENIED",Body(pending),HttpStatusCode.Forbidden,"CHAT_ACCESS_DENIED");
            await Send("H004","confirm","A-CHAT",new{conversationId=pending.ConversationId,viewId=pending.ViewId,operationId=pending.OperationId,revision=pending.Revision,code="INJECTED",isActive=true},HttpStatusCode.BadRequest,"INVALID_REQUEST");
            await Send("H005","confirm","A-CHAT",Body(pending,pending.Revision+1),HttpStatusCode.Conflict,"SUMMARY_STALE");
            var expired=await Ready(db);await Exec(db,"UPDATE MARVIRTUAL.CompanyRegistrationOperations SET ExpiresAtUtc=DATEADD(second,-1,SYSUTCDATETIME()) WHERE OperationId=@id;",("@id",expired.OperationId));
            await Send("H006","confirm","A-CHAT",Body(expired),HttpStatusCode.Conflict,"VIEW_EXPIRED");
            var expiredStatus=await Send("H006S","status","A-CHAT",new{conversationId=expired.ConversationId,viewId=expired.ViewId,operationId=expired.OperationId},HttpStatusCode.OK);
            if(!expiredStatus.TryGetProperty("state",out var expiry)||expiry.GetString()!="EXPIRED")errors.Add("HTTP_STATUS_EXPIRY_MISSING");
            if(!expiredStatus.TryGetProperty("expiresAtUtc",out var expiration)||expiration.ValueKind!=JsonValueKind.String||expiration.GetDateTimeOffset().Offset!=TimeSpan.Zero)errors.Add("HTTP_EXPIRY_NOT_UTC");
            await Send("H006R","reject","A-CHAT",Body(expired),HttpStatusCode.Conflict,"VIEW_EXPIRED");
            Require(await Scalar(db,"SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@c;",("@c",pending.Code!))==0,"HTTP_DENIAL_CREATED_COMPANY");
            var ready=await Ready(db);var committed=await Send("H007","confirm","A-CHAT",Body(ready),HttpStatusCode.OK);
            if(!committed.TryGetProperty("state",out var committedState)||committedState.GetString()!="COMMITTED")errors.Add("HTTP_SUCCESS_NOT_COMMITTED");
            await Send("H008","confirm","A-CHAT",Body(ready),HttpStatusCode.OK);
            await Send("H009","reject","A-CHAT",Body(ready),HttpStatusCode.Conflict,"ALREADY_COMMITTED");
            Require(await Scalar(db,"SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@c;",("@c",ready.Code!))==1,"HTTP_RETRY_DUPLICATED_COMPANY");
            Require(await Scalar(db,"SELECT COUNT(*) FROM security.CompanyApplications ca JOIN security.GeneralCompanies g ON ca.GeneralCompanyId=g.Id WHERE g.Code=@c;",("@c",ready.Code!))==0,"HTTP_ASSIGNED_ACCESS");
            var codeCollision=await Ready(db);await Exec(db,"INSERT security.GeneralCompanies(Code,Name) VALUES(@code,@name);",("@code",codeCollision.Code!),("@name","Concurrent "+Guid.NewGuid()));
            var codeError=await Send("H010","confirm","A-CHAT",Body(codeCollision),HttpStatusCode.Conflict,"CODE_EXISTS");
            if(!codeError.TryGetProperty("snapshot",out var codeSnapshot)||!codeSnapshot.TryGetProperty("name",out var validName)||validName.GetString()!=codeCollision.Name)errors.Add("HTTP_CODE_COLLISION_LOST_VALID_NAME");
            var nameCollision=await Ready(db);await Exec(db,"INSERT security.GeneralCompanies(Code,Name) VALUES(@code,@name);",("@code","RACE_"+Guid.NewGuid().ToString("N")),("@name",nameCollision.Name!));
            var nameError=await Send("H011","confirm","A-CHAT",Body(nameCollision),HttpStatusCode.Conflict,"NAME_EXISTS");
            if(!nameError.TryGetProperty("snapshot",out var nameSnapshot)||!nameSnapshot.TryGetProperty("code",out var validCode)||validCode.GetString()!=nameCollision.Code)errors.Add("HTTP_NAME_COLLISION_LOST_VALID_CODE");
            var history=await Ready(db);await Exec(db,"CREATE OR ALTER TRIGGER MARVIRTUAL.Spec007FailHistory ON MARVIRTUAL.ChatMessages AFTER INSERT AS BEGIN SET NOCOUNT ON; IF EXISTS(SELECT 1 FROM inserted WHERE Role='assistant' AND Intent='company_registration') THROW 51991,'TEST_ONLY_POSTCOMMIT_HISTORY_FAILURE',1;END;");
            try{
                var historyResult=await Send("H012","confirm","A-CHAT",Body(history),HttpStatusCode.OK);
                if(!historyResult.TryGetProperty("state",out var state)||state.GetString()!="COMMITTED")errors.Add("HTTP_HISTORY_FAILURE_MASKED_DURABLE_COMMIT");
                Require(await Scalar(db,"SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@code;",("@code",history.Code!))==1,"HTTP_HISTORY_FAILURE_COMPANY_NOT_COMMITTED");
            }finally{await Exec(db,"DROP TRIGGER MARVIRTUAL.Spec007FailHistory;");}
            var failure=await Ready(db);await Exec(db,"CREATE OR ALTER TRIGGER security.Spec007HttpFailInsert ON security.GeneralCompanies AFTER INSERT AS BEGIN SET NOCOUNT ON; THROW 51992,'TEST_ONLY_HTTP_PRECOMMIT_FAILURE',1;END;");
            try{
                await Send("H013","confirm","A-CHAT",Body(failure),HttpStatusCode.ServiceUnavailable,"PERSISTENCE_UNAVAILABLE");
                Require(await Scalar(db,"SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@code;",("@code",failure.Code!))==0,"HTTP_FAILURE_SAVED_COMPANY");
                Require((await Call(db,"STATUS",failure)).State=="READY","HTTP_FAILURE_LOST_SUMMARY_IDENTITY");
            }finally{await Exec(db,"DROP TRIGGER security.Spec007HttpFailInsert;");}
            Require(errors.Count==0,string.Join(';',errors));
        }finally{await app.StopAsync();}
    }
    sealed class NoClassifier:IRagChatIntentClassifier{public bool IsConfigured=>false;public Task<RagChatAgentResponse> ClassifyAsync(string question,CancellationToken token)=>throw new InvalidOperationException("CLASSIFIER_MUST_NOT_RUN_FOR_TYPED_ACTIONS");}
    sealed class IsolatedAuthentication:AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public IsolatedAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder):base(options,logger,encoder){}
        protected override Task<AuthenticateResult> HandleAuthenticateAsync(){
            var alias=Request.Headers["X-Spec007-Alias"].ToString();if(string.IsNullOrEmpty(alias))return Task.FromResult(AuthenticateResult.NoResult());
            if(alias is not("A-CHAT" or "A-SIN-CHAT" or "DATABASE-DENIED" or "OTHER-CHAT"))return Task.FromResult(AuthenticateResult.Fail("TEST_ALIAS_DENIED"));
            var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,(alias=="OTHER-CHAT"?OtherUser:alias=="A-CHAT"?User:DeniedUser).ToString()),new("applicationId",App.ToString()),new("applicationCode","ELFARO")};
            if(alias!="A-SIN-CHAT")claims.Add(new(ClaimTypes.Role,"FARO_ADMIN"));
            var principal=new ClaimsPrincipal(new ClaimsIdentity(claims,Scheme.Name));return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal,Scheme.Name)));
        }
    }
    static SqlConnection Connection(string db){Require(db=="master"||Regex.IsMatch(db,"^FaroSpec007_[0-9a-f]{32}$"),"TARGET_DENIED");return new(new SqlConnectionStringBuilder{DataSource=@"(localdb)\MSSQLLocalDB",InitialCatalog=db,IntegratedSecurity=true,TrustServerCertificate=true,Pooling=false,ConnectTimeout=10}.ConnectionString);}
    static async Task Exec(SqlConnection c,string sql,params(string,object)[] values){await using var q=new SqlCommand(sql,c){CommandTimeout=30};foreach(var(v,x)in values)q.Parameters.AddWithValue(v,x);await q.ExecuteNonQueryAsync();}
    static async Task<int> Scalar(SqlConnection c,string sql,params(string,object)[] values){await using var q=new SqlCommand(sql,c){CommandTimeout=30};foreach(var(v,x)in values)q.Parameters.AddWithValue(v,x);return Convert.ToInt32(await q.ExecuteScalarAsync());}
    static void Require(bool value,string msg){if(!value)throw new InvalidOperationException(msg);}
    static string Safe(Exception ex)=>ex is SqlException s?$"SQL_{s.Number}_LINE_{s.LineNumber}_PROC_{s.Procedure}":ex is InvalidOperationException?ex.Message:ex.GetType().Name;
}
