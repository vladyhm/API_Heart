using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

public static partial class Spec007FinalProviderTests
{
    static async Task RollbackContract(SqlConnection master,string[] migration,string apiRoot,string evidencePath,Dictionary<string,object> observations)
    {
        var bytes=await File.ReadAllBytesAsync(Path.Combine(apiRoot,"DataBase/RAG-MarVirtual/SPEC007/002_CompanyRegistrationRollback.sql"));
        var sha=Convert.ToHexString(SHA256.HashData(bytes));var snapshot=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(evidencePath))!,"002_CompanyRegistrationRollback-"+sha[..12]+".sql");
        if(!File.Exists(snapshot))await File.WriteAllBytesAsync(snapshot,bytes);
        var rollback=Batches(System.Text.Encoding.UTF8.GetString(bytes));var database="FaroSpec007_"+Guid.NewGuid().ToString("N");var marker=Guid.NewGuid();bool dropped=false;
        var checks=new Dictionary<string,object>();observations["Rollback"]=checks;checks["Database"]=database;checks["RollbackSha256"]=sha;
        await Exec(master,$"CREATE DATABASE [{database}] COLLATE SQL_Latin1_General_CP1_CI_AS;");
        try{
            await using var db=Connection(database);await db.OpenAsync();await Exec(db,Options);
            await Exec(db,"EXEC sys.sp_addextendedproperty @name=N'SPEC007_RollbackRunId',@value=@id;",("@id",marker.ToString()));await Bootstrap(db,apiRoot);
            foreach(var b in migration)if(!string.IsNullOrWhiteSpace(b))await Exec(db,b);
            await Exec(db,"INSERT security.GeneralCompanies(Code,Name) VALUES(N'ROLLBACK_CONTROL',N'SPEC007 rollback retained company');");var before=await CompanyHash(db);
            foreach(var b in rollback)if(!string.IsNullOrWhiteSpace(b))await Exec(db,b);
            Require(await Scalar(db,"SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID(N'security.GeneralCompanies');")==5,"ROLLBACK_EMPTY_LEFT_COLUMNS");
            Require(await Scalar(db,"SELECT COUNT(*) FROM sys.objects WHERE object_id IN(OBJECT_ID(N'MARVIRTUAL.CompanyRegistrationOperations'),OBJECT_ID(N'MARVIRTUAL.CompanyRegistrationViews'),OBJECT_ID(N'MARVIRTUAL.Chat_CompanyRegistration'),OBJECT_ID(N'MARVIRTUAL.CompanyRegistrationSchemaVersion'));")==0,"ROLLBACK_EMPTY_LEFT_OPERATION_OBJECTS");
            Require(await Scalar(db,"SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID(N'security.GeneralCompanies') AND name IN(N'UX_GeneralCompanies_FaroCodeKey',N'UX_GeneralCompanies_FaroNameKey');")==0,"ROLLBACK_EMPTY_LEFT_INDEXES");
            Require(await Scalar(db,"SELECT COUNT(*) FROM sys.default_constraints WHERE parent_object_id=OBJECT_ID(N'security.GeneralCompanies');")==3,"ROLLBACK_CHANGED_DEFAULTS");
            Require(await Scalar(db,"SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID(N'security.GeneralCompanies') AND name=N'UQ_GeneralCompanies_Code' AND is_unique=1;")==1,"ROLLBACK_REMOVED_ORIGINAL_UNIQUENESS");
            Require(await CompanyHash(db)==before,"ROLLBACK_CHANGED_EXISTING_COMPANY");
            Require(await Scalar(db,"SELECT CASE WHEN OBJECT_ID(N'MARVIRTUAL.ChatMessages',N'U') IS NOT NULL AND OBJECT_ID(N'MARVIRTUAL.Chat_SaveConversationTurn',N'P') IS NOT NULL THEN 1 ELSE 0 END;")==1,"ROLLBACK_REMOVED_CHAT");
            checks["EmptyOperationsRollback"]=new{Result="PASS",ExistingCompanyPreserved=true,OriginalDefaults=3,OriginalCodeUniquenessPreserved=true,ChatPreserved=true};
            foreach(var b in migration)if(!string.IsNullOrWhiteSpace(b))await Exec(db,b);
            var pending=await Ready(db);var committed=await Call(db,"CONFIRM",pending);var committedHash=await CompanyHash(db);int? error=null;
            try{foreach(var b in rollback)if(!string.IsNullOrWhiteSpace(b))await Exec(db,b);}catch(SqlException ex){error=ex.Number;}
            var openTransactions=await Scalar(db,"SELECT @@TRANCOUNT;");if(openTransactions>0)await Exec(db,"ROLLBACK TRANSACTION;");
            Require(error==51801,"ROLLBACK_DID_NOT_BLOCK_COMMITTED");var retained=await Call(db,"STATUS",committed);
            Require(retained.State=="COMMITTED"&&retained.CompanyId==committed.CompanyId&&await CompanyHash(db)==committedHash,"ROLLBACK_LOST_COMMITTED_RESULT");
            Require(await Scalar(db,"SELECT COUNT(*) FROM MARVIRTUAL.CompanyRegistrationSchemaVersion WHERE VersionKey=N'v1';")==1,"ROLLBACK_LOST_VERSION_ON_REFUSAL");
            checks["CommittedRollbackRefusal"]=new{Result="PASS",ObservedSqlError=error,OpenTransactionsAfterError=openTransactions,CommittedResultPreserved=true,CompanyRowsUnchanged=true};
        }finally{
            await using(var verify=Connection(database)){await verify.OpenAsync();Require(await Scalar(verify,"SELECT COUNT(*) FROM sys.extended_properties WHERE class=0 AND name=N'SPEC007_RollbackRunId' AND CONVERT(nvarchar(36),value)=@id;",("@id",marker.ToString()))==1,"ROLLBACK_TEST_CLEANUP_MARKER_INVALID");}
            await Exec(master,$"DROP DATABASE [{database}];");dropped=true;checks["DatabaseDropped"]=dropped;
        }
    }
    static async Task OwnershipHttpContract(SqlConnection db,string database,Dictionary<string,object> observations)
    {
        await Exec(db,"INSERT security.Users VALUES(@u,1,0,0,1,1);INSERT security.ApplicationUsers VALUES(@u,@a,1);INSERT security.UserRoles VALUES(@u,@a,@r);",("@u",OtherUser),("@a",App),("@r",Role));
        var nonceA=Guid.NewGuid();var owned=await Begin(db,nonceA);owned=await Update(db,owned,true,"OWN_"+Guid.NewGuid().ToString("N"),true,"Ownership "+Guid.NewGuid());
        var other=await Call(db,"BEGIN",user:OtherUser,nonce:Guid.NewGuid(),request:Guid.NewGuid());var anotherOwned=await Begin(db);
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{EnvironmentName="Testing",ContentRootPath=Path.GetTempPath()});builder.Configuration.Sources.Clear();builder.Configuration.AddInMemoryCollection(new Dictionary<string,string?>{{"Sql:ConnectionString",Connection(database).ConnectionString}});
        builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");builder.Services.AddControllers().AddApplicationPart(typeof(RagMarVirtualController).Assembly);
        builder.Services.AddScoped<RagMarVirtualRepository>();builder.Services.AddSingleton<IRagChatIntentClassifier>(new NoClassifier());
        builder.Services.AddAuthentication("Spec007Isolated").AddScheme<AuthenticationSchemeOptions,IsolatedAuthentication>("Spec007Isolated",_=>{});builder.Services.AddAuthorization(RagMarVirtualAccessPolicy.Configure);
        await using var app=builder.Build();app.UseAuthentication();app.UseAuthorization();app.MapControllers();await app.StartAsync();
        var results=new List<object>();observations["OwnershipHttp"]=results;
        try{
            using var client=new HttpClient{BaseAddress=new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single())};
            async Task Check(string id,string route,string alias,object body,HttpStatusCode expected){
                using var request=new HttpRequestMessage(HttpMethod.Post,"/api/RAG-MarVirtual/company-registration/v1/"+route){Content=JsonContent.Create(body)};request.Headers.Add("X-Spec007-Alias",alias);
                using var response=await client.SendAsync(request);using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());var root=json.RootElement;
                var code=response.IsSuccessStatusCode?null:root.GetProperty("code").GetString();bool noLeak=expected!=HttpStatusCode.NotFound||(!root.TryGetProperty("snapshot",out var snapshot)||snapshot.ValueKind==JsonValueKind.Null);
                results.Add(new{Id=id,Status=(int)response.StatusCode,Expected=(int)expected,Code=code,NoSnapshotLeak=noLeak});
                Require(response.StatusCode==expected,"OWNERSHIP_"+id+"_STATUS_"+(int)response.StatusCode);if(expected==HttpStatusCode.NotFound)Require(code=="OPERATION_NOT_FOUND"&&noLeak,"OWNERSHIP_"+id+"_LEAKED_DATA");
            }
            await Check("O001-own-control","status","OTHER-CHAT",new{conversationId=other.ConversationId,viewId=other.ViewId,operationId=other.OperationId},HttpStatusCode.OK);
            await Check("O002-foreign-view","view","OTHER-CHAT",new{conversationId=owned.ConversationId,clientViewNonce=Guid.NewGuid()},HttpStatusCode.NotFound);
            await Check("O003-foreign-status","status","OTHER-CHAT",new{conversationId=owned.ConversationId,viewId=owned.ViewId,operationId=owned.OperationId},HttpStatusCode.NotFound);
            await Check("O004-foreign-confirm","confirm","OTHER-CHAT",new{conversationId=owned.ConversationId,viewId=owned.ViewId,operationId=owned.OperationId,revision=owned.Revision},HttpStatusCode.NotFound);
            await Check("O005-cross-conversation-nonce","view","A-CHAT",new{conversationId=anotherOwned.ConversationId,clientViewNonce=nonceA},HttpStatusCode.NotFound);
            var after=await Call(db,"STATUS",owned);Require(after.Code==owned.Code&&after.Name==owned.Name&&after.Revision==owned.Revision&&after.State=="READY"&&after.Current,"OWNERSHIP_DENIAL_MUTATED_ORIGINAL");
            Require(await Scalar(db,"SELECT COUNT(*) FROM security.GeneralCompanies WHERE Code=@c;",("@c",owned.Code!))==0,"OWNERSHIP_DENIAL_CREATED_COMPANY");
            observations["OwnershipOriginalPreserved"]=new{State=after.State,RevisionUnchanged=true,DataUnchanged=true,IsCurrent=after.Current,CompanyRows=0};
        }finally{await app.StopAsync();}
    }
}
