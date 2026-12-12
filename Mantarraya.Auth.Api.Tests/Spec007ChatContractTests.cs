using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mantarraya.Auth.Api.Controllers.Rag;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.RagMarVirtual;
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
    static async Task ChatHttpContract(SqlConnection db,string database,string apiRoot,Dictionary<string,object> observations,bool rootFixOnly=false)
    {
        // Ordinary query routing uses unchanged source procedures as well, not a fake repository.
        var scripts=Path.Combine(apiRoot,"DataBase/RAG-MarVirtual");
        var source002=Batches(await File.ReadAllTextAsync(Path.Combine(scripts,"002_RAGMarVirtual_ChatProcedures.sql")));
        await Exec(db,source002.Single(x=>x.Contains("CREATE OR ALTER PROCEDURE MARVIRTUAL.Chat_GetConversation",StringComparison.Ordinal)));
        var presentation=await File.ReadAllTextAsync(Path.Combine(scripts,"006_SPEC005_Presentation.sql"));
        var getConversation=Regex.Match(presentation,@"EXEC sys\.sp_executesql N'(?<body>ALTER PROCEDURE MARVIRTUAL\.Chat_GetConversation(?:[^']|'')*)';");
        Require(getConversation.Success,"OFFICIAL_GET_CONVERSATION_NOT_FOUND");await Exec(db,getConversation.Groups["body"].Value.Replace("''","'"));
        var source003=Batches(await File.ReadAllTextAsync(Path.Combine(scripts,"003_RAGMarVirtual_Explorer.sql")));
        await Exec(db,source003.Single(x=>x.Contains("CREATE TABLE MARVIRTUAL.ChatConversationContext",StringComparison.Ordinal)));
        await Exec(db,source003.Single(x=>x.Contains("CREATE OR ALTER PROCEDURE MARVIRTUAL.Chat_ContextGet",StringComparison.Ordinal)));
        var spy=new RoutingClassifier();var trace=new List<object>();var errors=new List<string>();observations["ChatHttpContract"]=trace;
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{EnvironmentName="Testing",ContentRootPath=Path.GetTempPath()});
        builder.Configuration.Sources.Clear();builder.Configuration.AddInMemoryCollection(new Dictionary<string,string?>{{"Sql:ConnectionString",Connection(database).ConnectionString}});
        builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(RagMarVirtualController).Assembly);
        builder.Services.AddScoped<RagMarVirtualRepository>();builder.Services.AddSingleton<IRagChatIntentClassifier>(spy);
        builder.Services.AddAuthentication("Spec007Isolated").AddScheme<AuthenticationSchemeOptions,IsolatedAuthentication>("Spec007Isolated",_=>{});
        builder.Services.AddAuthorization(RagMarVirtualAccessPolicy.Configure);
        await using var app=builder.Build();app.UseAuthentication();app.UseAuthorization();app.MapControllers();await app.StartAsync();
        try{
            using var client=new HttpClient{BaseAddress=new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()),Timeout=TimeSpan.FromSeconds(20)};
            client.DefaultRequestHeaders.Add("X-Spec007-Alias","A-CHAT");
            var nonce=Guid.NewGuid();Snapshot? current=null;var tag=Guid.NewGuid().ToString("N")[..8];
            void Check(bool condition,string error){if(!condition)errors.Add(error);}
            object Metadata(Snapshot? s,int version=1)=>new{version,clientViewNonce=nonce,clientRequestId=Guid.NewGuid(),viewId=s?.ViewId,operationId=s?.OperationId,revision=s?.Revision};
            async Task<JsonElement> Send(string id,object body,HttpStatusCode[] expected,string? errorCode=null){
                using var response=await client.PostAsJsonAsync("/api/RAG-MarVirtual/chat",body);var text=await response.Content.ReadAsStringAsync();using var json=JsonDocument.Parse(text);var root=json.RootElement.Clone();
                var code=root.TryGetProperty("code",out var e)?e.GetString():null;
                bool status=expected.Contains(response.StatusCode),codeMatches=errorCode is null||code==errorCode;
                trace.Add(new{Id=id,Status=(int)response.StatusCode,Code=response.IsSuccessStatusCode?null:code,Expected=expected.Select(x=>(int)x).ToArray(),StatusPass=status,CodePass=codeMatches});
                Check(status,"CHAT_"+id+"_HTTP_"+(int)response.StatusCode);Check(codeMatches,"CHAT_"+id+"_ERROR_CODE");return root;
            }
            JsonElement SnapshotOf(JsonElement root)=>root.TryGetProperty("snapshot",out var snapshot)?snapshot:root.GetProperty("presentation").GetProperty("companyRegistration");
            async Task<JsonElement> Capture(string id,string question,HttpStatusCode expected,string? error=null){var r=await Send(id,new{question,conversationId=current!.ConversationId,companyRegistration=Metadata(current)},[expected],error);current=await Call(db,"STATUS",current);return r;}
            async Task Preserve(string id,string question){var before=current!;await Send(id,new{question,conversationId=before.ConversationId,companyRegistration=Metadata(before)},[HttpStatusCode.OK,HttpStatusCode.UnprocessableEntity,HttpStatusCode.BadRequest]);current=await Call(db,"STATUS",before);Check(current.Code==before.Code&&current.Name==before.Name&&current.Revision==before.Revision,"CHAT_"+id+"_MUTATED_VALID_FIELDS");}

            var start=await Send("C001",new{question="Dar de alta una compañía",conversationId=(Guid?)null,companyRegistration=Metadata(null)},[HttpStatusCode.OK]);
            var first=SnapshotOf(start);current=new(first.GetProperty("conversationId").GetGuid(),first.GetProperty("viewId").GetGuid(),first.GetProperty("operationId").GetGuid(),first.GetProperty("revision").GetInt32(),first.GetProperty("state").GetString(),null,null,null,null,null,false,true);
            Check(current.State=="CAPTURING"&&spy.Calls==0,"CHAT_BEGIN_CALLED_CLASSIFIER");
            await Capture("C002","Código: C_"+tag+" | Nombre: Company "+tag,HttpStatusCode.OK);Check(current!.State=="READY"&&current.Code=="C_"+tag&&current.Name=="Company "+tag,"CHAT_COMBINED_FIELDS");
            if(!rootFixOnly){
            await Preserve("C003","Código: FIRST | Código: SECOND");
            await Preserve("C004","Nombre: \"unterminated");
            await Capture("C005","Nombre:",HttpStatusCode.UnprocessableEntity,"FIELD_REQUIRED");Check(current!.Code=="C_"+tag&&current.Name is null,"CHAT_MISSING_LOST_OTHER_FIELD");
            await Capture("C006","Nombre: Separate "+tag,HttpStatusCode.OK);Check(current!.Code=="C_"+tag&&current.Name=="Separate "+tag,"CHAT_SEPARATE_NAME");
            await Capture("C007","Código: "+new string('x',51),HttpStatusCode.UnprocessableEntity,"FIELD_TOO_LONG");Check(current!.Code is null&&current.Name=="Separate "+tag,"CHAT_CODE_LONG_LOST_NAME");
            await Capture("C008","Código: C_"+tag,HttpStatusCode.OK);Check(current!.State=="READY","CHAT_CODE_REPAIR");
            await Capture("C009","Nombre: "+new string('x',101),HttpStatusCode.UnprocessableEntity,"FIELD_TOO_LONG");Check(current!.Code=="C_"+tag&&current.Name is null,"CHAT_NAME_LONG_LOST_CODE");
            await Capture("C010","Código:   C_"+tag+"  | Nombre:   Trim "+tag+"   ",HttpStatusCode.OK);Check(current!.Code=="C_"+tag&&current.Name=="Trim "+tag,"CHAT_SPACE_TRIM");
            await Exec(db,"INSERT security.GeneralCompanies(Code,Name,IsActive) VALUES(@c,@n,0);",("@c","DUP_"+tag),("@n","Duplicate "+tag));
            var duplicateCode=await Capture("C011","Código:  dup_"+tag+" ",HttpStatusCode.Conflict,"CODE_EXISTS");Check(current!.Code is null&&current.Name=="Trim "+tag&&SnapshotOf(duplicateCode).GetProperty("name").GetString()=="Trim "+tag,"CHAT_DUP_CODE_SNAPSHOT");
            await Capture("C011R","Código: C_"+tag,HttpStatusCode.OK);
            var duplicateName=await Capture("C012","Nombre: duplicate "+tag,HttpStatusCode.Conflict,"NAME_EXISTS");Check(current!.Name is null&&current.Code=="C_"+tag&&SnapshotOf(duplicateName).GetProperty("code").GetString()=="C_"+tag,"CHAT_DUP_NAME_SNAPSHOT");
            await Capture("C012R","Nombre: Restored "+tag,HttpStatusCode.OK);
            var quotedCode="Q_"+tag+"| Nombre: \"x\"";var quotedName="Company "+tag+" | Código: \"quoted\"";
            await Capture("C013","Código: "+JsonSerializer.Serialize(quotedCode)+" | Nombre: "+JsonSerializer.Serialize(quotedName),HttpStatusCode.OK);Check(current!.Code==quotedCode&&current.Name==quotedName,"CHAT_QUOTED_VALUES_LOST");
            var tabCode="\tT_"+tag+"\t";var tabName="\tTabbed "+tag+"\t";
            await Capture("C014","Código: "+tabCode+" | Nombre: "+tabName,HttpStatusCode.OK);Check(current!.Code==tabCode&&current.Name==tabName,"CHAT_NON_U0020_TRIMMED");
            }
            var beforeInvalid=current!;var count=await Scalar(db,"SELECT COUNT(*) FROM MARVIRTUAL.CompanyRegistrationOperations;");
            if(!rootFixOnly){
            await Send("C015",new{question="Dar de alta una compañía",conversationId=(Guid?)null,companyRegistration=Metadata(null,2)},[HttpStatusCode.BadRequest],"UNSUPPORTED_VERSION");
            await Send("C016",new{question="Dar de alta una compañía",conversationId=(Guid?)null,companyRegistration=new{version=1,clientViewNonce=Guid.NewGuid(),clientRequestId=Guid.NewGuid(),unexpected=true}},[HttpStatusCode.BadRequest],"INVALID_REQUEST");
            }
            await Send("C017",new{question="Dar de alta una compañía",conversationId=(Guid?)null,companyRegistration=Metadata(null),actor="injected",isActive=true},[HttpStatusCode.BadRequest],"INVALID_REQUEST");
            Check(await Scalar(db,"SELECT COUNT(*) FROM MARVIRTUAL.CompanyRegistrationOperations;")==count,"CHAT_INVALID_METADATA_MUTATED_OPERATIONS");
            current=await Call(db,"STATUS",beforeInvalid);Check(current.Code==beforeInvalid.Code&&current.Name==beforeInvalid.Name&&current.Revision==beforeInvalid.Revision,"CHAT_INVALID_METADATA_MUTATED_FIELDS");
            var captureClassifierCalls=spy.Calls;Check(captureClassifierCalls==0,"CHAT_CAPTURE_USED_CLASSIFIER");
            var ordinaryBefore=current;await Send("C018",new{question="Consulta funcional de referencia ALFA_"+Guid.NewGuid().ToString("N"),conversationId=current.ConversationId},[HttpStatusCode.ServiceUnavailable]);
            Check(spy.Calls==1,"CHAT_ORDINARY_QUERY_NOT_ROUTED_TO_CLASSIFIER");current=await Call(db,"STATUS",ordinaryBefore);
            Check(current.Code==ordinaryBefore.Code&&current.Name==ordinaryBefore.Name&&current.Revision==ordinaryBefore.Revision,"CHAT_ORDINARY_QUERY_MUTATED_CAPTURE");
            observations["CaptureClassifierCallsBeforeOrdinary"]=captureClassifierCalls;observations["OrdinaryRoutingSpyCalls"]=spy.Calls;
            Require(errors.Count==0,string.Join(';',errors));
        }finally{await app.StopAsync();}
    }
    sealed class RoutingClassifier:IRagChatIntentClassifier
    {
        public int Calls{get;private set;}public bool IsConfigured=>true;
        public Task<RagChatAgentResponse> ClassifyAsync(string question,CancellationToken token){Calls++;throw new RagChatProviderException(503,"FOUNDRY_UNAVAILABLE");}
    }
}
