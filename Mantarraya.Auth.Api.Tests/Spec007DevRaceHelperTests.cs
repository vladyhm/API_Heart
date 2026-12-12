using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Diagnostics;
using Microsoft.Data.SqlClient;

public static partial class Spec007FinalProviderTests
{
 public static async Task<int> RunDevRaceHelperAsync(string apiRoot,string evidencePath)
 {
  if(File.Exists(evidencePath))throw new InvalidOperationException("EVIDENCE_EXISTS");
  var database="FaroSpec007_"+Guid.NewGuid().ToString("N");var marker=Guid.NewGuid();bool created=false,dropped=false;int exit=1;string? error=null;
  var folder=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(evidencePath))!,Path.GetFileNameWithoutExtension(evidencePath)+"-artifacts");
  var source=Path.Combine(apiRoot,"DataBase/RAG-MarVirtual/SPEC007/001_CompanyRegistration.sql");
  var key=RandomNumberGenerator.GetBytes(64);await using var master=Connection("master");
  try{
   await master.OpenAsync();Require(await Scalar(master,"SELECT CONVERT(int,SERVERPROPERTY('IsLocalDB'));")==1,"LOCALDB_REQUIRED");await Exec(master,$"CREATE DATABASE [{database}] COLLATE SQL_Latin1_General_CP1_CI_AS;");created=true;
   await using(var db=Connection(database)){await db.OpenAsync();await Exec(db,Options);await Exec(db,"EXEC sys.sp_addextendedproperty @name=N'SPEC007_RaceRunId',@value=@id;",("@id",marker.ToString()));await BootstrapRace(db,apiRoot);foreach(var batch in Batches(await File.ReadAllTextAsync(source)))if(!string.IsNullOrWhiteSpace(batch))await Exec(db,batch);}
   var host=await StartSecurityHost(Connection(database).ConnectionString,key);await using var app=host.App;using var client=host.Client;
   try{
    var workspace=Path.GetFullPath(Path.Combine(apiRoot,"../MarVirtualPlatform"));var driver=Path.Combine(workspace,"specs/007-alta-compania-chat/tests/Test-Spec007DevRaceLocal.ps1");
    Directory.CreateDirectory(folder);var start=new ProcessStartInfo("powershell.exe"){WorkingDirectory=workspace,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var arg in new[]{"-NoProfile","-File",driver})start.ArgumentList.Add(arg);
    using var process=Process.Start(start)??throw new InvalidOperationException("LOCAL_DRIVER_NOT_STARTED");
    await process.StandardInput.WriteAsync(JsonSerializer.Serialize(new{Database=database,Url=client.BaseAddress!.ToString(),Actor=User,Application=App,Token=SecurityToken(key,User),EvidenceDirectory=folder}));process.StandardInput.Close();
    var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();await process.WaitForExitAsync();var output=await stdout;await stderr;
    // Only allowlisted case/status lines are exposed, never raw process errors or stdin.
    foreach(var line in output.Split('\n').Select(x=>x.Trim()).Where(x=>Regex.IsMatch(x,@"^(R[0-9]{3}-[A-Z0-9-]+: PASS|FAIL (SPEC007_RACE_[A-Z0-9_]+|LOCAL_[A-Za-z0-9_]+))$")))Console.WriteLine(line);
    exit=process.ExitCode;if(exit!=0)error="LOCAL_DRIVER_FAILED";
   }finally{await app.StopAsync();}
  }catch(Exception ex){error=Safe(ex);exit=1;}
  finally{
   if(created){await using(var check=Connection(database)){await check.OpenAsync();Require(await Scalar(check,"SELECT COUNT(*) FROM sys.extended_properties WHERE class=0 AND name=N'SPEC007_RaceRunId' AND CONVERT(nvarchar(36),value)=@id;",("@id",marker.ToString()))==1,"CLEANUP_MARKER");}await Exec(master,$"DROP DATABASE [{database}];");dropped=true;Require(await Scalar(master,"SELECT COUNT(*) FROM sys.databases WHERE name=@name;",("@name",database))==0,"DATABASE_REMAINS");}
   CryptographicOperations.ZeroMemory(key);Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(evidencePath))!);
   await File.WriteAllTextAsync(evidencePath,JsonSerializer.Serialize(new{Spec="007",Producer="Developer",Mode="DEV_RACE_HELPER_ISOLATED",RecordedAt=TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,TimeZoneInfo.FindSystemTimeZoneById("Central Standard Time (Mexico)")),TimeZone="America/Mexico_City",Database=database,DatabaseDropped=dropped,Result=exit==0&&dropped?"PASS":"FAIL",FailureCode=error,MigrationSha256=Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(source))),ApiAssemblySha256=Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(typeof(Mantarraya.Auth.Api.Controllers.Rag.RagMarVirtualController).Assembly.Location))),DetailsFolder=Path.GetRelativePath(Path.GetDirectoryName(evidencePath)!,folder),SecretRead=false,DevConnected=false,Limitation="JWT efimero de prueba y esquema sintetico representativo; API/repositorio/SP y funciones race/reset reales; no login ni DEV compartido."},new JsonSerializerOptions{WriteIndented=true}));
  }
  return exit==0&&dropped?0:1;
 }
 static async Task BootstrapRace(SqlConnection db,string root)
 {
  await Exec(db,"CREATE SCHEMA security;");
  await Exec(db,"""
CREATE TABLE security.Users(Id uniqueidentifier PRIMARY KEY,UserName nvarchar(100),IsActive bit NOT NULL,IsDeleted bit NOT NULL,IsBlocked bit NOT NULL,EmailActivated bit NOT NULL,SalesActivationStatus bit NOT NULL,CompanyId int NULL);
CREATE TABLE security.Applications(Id uniqueidentifier PRIMARY KEY,Code nvarchar(50),Name nvarchar(100),IsActive bit NOT NULL,CreatedAt datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME());
CREATE TABLE security.ApplicationUsers(ApplicationId uniqueidentifier,UserId uniqueidentifier,IsActive bit,JoinedAt datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME(),LastAccessAt datetime2(7) NULL,PRIMARY KEY(ApplicationId,UserId));
CREATE TABLE security.Roles(Id int PRIMARY KEY,ApplicationId uniqueidentifier,Name nvarchar(50),Description nvarchar(200));
CREATE TABLE security.UserRoles(ApplicationId uniqueidentifier,UserId uniqueidentifier,RoleId int,AssignedAt datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME(),PRIMARY KEY(ApplicationId,UserId,RoleId));
CREATE TABLE security.Screens(Id int PRIMARY KEY,ApplicationId uniqueidentifier,Code nvarchar(80),Route nvarchar(200),Title nvarchar(120),IsActive bit,SortOrder int,CreatedAt datetime2(7));
CREATE TABLE security.RoleScreens(RoleId int,ScreenId int,GrantedAt datetime2(7),PRIMARY KEY(RoleId,ScreenId));
CREATE TABLE security.GeneralCompanies(Id uniqueidentifier NOT NULL CONSTRAINT DF_GeneralCompanies_Id DEFAULT NEWSEQUENTIALID(),Code nvarchar(50) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,Name nvarchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,IsActive bit NOT NULL CONSTRAINT DF_GeneralCompanies_IsActive DEFAULT(1),CreatedAt datetime2(7) NOT NULL CONSTRAINT DF_GeneralCompanies_CreatedAt DEFAULT SYSUTCDATETIME(),CONSTRAINT PK_GeneralCompanies PRIMARY KEY CLUSTERED(Id),CONSTRAINT UQ_GeneralCompanies_Code UNIQUE NONCLUSTERED(Code));
CREATE TABLE security.CompanyApplications(GeneralCompanyId uniqueidentifier REFERENCES security.GeneralCompanies(Id),ApplicationId uniqueidentifier REFERENCES security.Applications(Id),IsActive bit NOT NULL DEFAULT(1),PRIMARY KEY(GeneralCompanyId,ApplicationId));
""");
  await Exec(db,"INSERT security.Users VALUES(@u,N'SPEC007_RACE_LOCAL',1,0,0,1,1,NULL);INSERT security.Applications(Id,Code,Name,IsActive) VALUES(@a,N'ELFARO',N'Synthetic Faro',1),(NEWID(),N'SYNTHETIC_OTHER',N'Synthetic other',1);INSERT security.ApplicationUsers(ApplicationId,UserId,IsActive) VALUES(@a,@u,1);INSERT security.Roles VALUES(1,@a,N'FARO_ADMIN',N'Synthetic local role');INSERT security.UserRoles(ApplicationId,UserId,RoleId) VALUES(@a,@u,1);",("@u",User),("@a",App));
  foreach(var row in new[]{("MarV01","HINEBA Soluciones H y N"),("SPEC005PQA_CO_A","SPEC005PQA Compañía A"),("SPEC005PQA_CO_B","SPEC005PQA Compañía B"),("SPEC006CHAT68QA_COMPANY","SPEC006CHAT68QA Company"),("MarV02","TPRefacciones Refa")})await Exec(db,"INSERT security.GeneralCompanies(Code,Name) VALUES(@c,@n);",("@c",row.Item1),("@n",row.Item2));
  await Exec(db,"INSERT security.CompanyApplications(GeneralCompanyId,ApplicationId) SELECT g.Id,a.Id FROM security.GeneralCompanies g CROSS JOIN security.Applications a;");
  var scripts=Path.Combine(root,"DataBase/RAG-MarVirtual");foreach(var batch in Batches(await File.ReadAllTextAsync(Path.Combine(scripts,"001_RAGMarVirtual_ChatTables.sql"))).Skip(1))if(!string.IsNullOrWhiteSpace(batch))await Exec(db,batch);
  var procedures=Batches(await File.ReadAllTextAsync(Path.Combine(scripts,"002_RAGMarVirtual_ChatProcedures.sql")));foreach(var name in new[]{"Chat_AssertFaroAdmin","Chat_SaveConversationTurn"})await Exec(db,procedures.Single(x=>x.Contains("CREATE OR ALTER PROCEDURE MARVIRTUAL."+name,StringComparison.Ordinal)));
  await Exec(db,"ALTER TABLE MARVIRTUAL.ChatMessages ADD PresentationJson nvarchar(max) NULL;");var presentation=await File.ReadAllTextAsync(Path.Combine(scripts,"006_SPEC005_Presentation.sql"));var match=Regex.Match(presentation,@"EXEC sys\.sp_executesql N'(?<body>ALTER PROCEDURE MARVIRTUAL\.Chat_SaveConversationTurn(?:[^']|'')*)';");Require(match.Success,"SAVE_PROCEDURE_MISSING");await Exec(db,match.Groups["body"].Value.Replace("''","'"));
 }
}
