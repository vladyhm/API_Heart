using System.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Dapper;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;

// Operación explícita AUTH-012-014. No se ejecuta en suites ni contiene contraseña.
internal static class Spec012ManualTestAccount
{
    internal static async Task<int> RunAsync(string configuration)
    {
        var created=false;
        try
        {
            var password=Console.ReadLine();
            if(string.IsNullOrWhiteSpace(password))throw new InvalidOperationException("PASSWORD_INPUT_REQUIRED");
            using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(90));var ct=budget.Token;
            using var client=new HttpClient{BaseAddress=new("https://mantarraya-auth-api-test-h0h3aqepcjfpg5gv.canadacentral-01.azurewebsites.net"),Timeout=TimeSpan.FromSeconds(25)};
            static StringContent Json(object value)=>new(JsonSerializer.Serialize(value),Encoding.UTF8,"application/json");
            using(var guard=await client.PostAsync("/api/Auth/register",Json(new{UserName="spec012-guard-probe",Email="spec012-guard-probe@example.invalid",Password="synthetic-not-a-user",RoleName=" SysAdmin ",ApplicationCode="SPEC012_GUARD_PROBE_DO_NOT_CREATE"}),ct))
                if(guard.StatusCode!=HttpStatusCode.Forbidden||!(await guard.Content.ReadAsStringAsync(ct)).Contains("ROLE_NOT_PUBLICLY_ASSIGNABLE"))throw new InvalidOperationException("PUBLIC_GUARD_NOT_CONFIRMED");
            Console.WriteLine("SPEC012_MANUAL_ADMIN_GUARD_CONFIRMED");
            Guid subject;
            await using(var connection=Spec012SqlValidation.Connection(configuration))
            {
                await connection.OpenAsync(ct);await using var transaction=(SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable,ct);
                var collision=await connection.QuerySingleAsync<int>("SELECT COUNT(*) FROM security.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserName=@name OR Email=@email",new{name="sysadmin",email="sysadmin@sysadmin.com"},transaction,commandTimeout:15);
                if(collision!=0)throw new InvalidOperationException("EXISTING_ACCOUNT_COLLISION_NO_CHANGES");
                var app=await connection.QuerySingleAsync<Guid>("SELECT Id FROM security.Applications WHERE Code=N'TURNNO' AND IsActive=1",transaction:transaction,commandTimeout:15);
                var role=await connection.QuerySingleAsync<int>("SELECT COUNT(*) FROM security.Roles WHERE Name=N'SysAdmin' AND ApplicationId=@app",new{app},transaction,commandTimeout:15);
                if(role!=1)throw new InvalidOperationException("APPROVED_SYSADMIN_ROLE_NOT_FOUND");
                var(hash,salt)=new PasswordHasher().HashPassword(password);
                await connection.ExecuteAsync("security.User_Create",new{UserName="sysadmin",Email="sysadmin@sysadmin.com",Name="SysAdmin pruebas TURNNO",Phone=(string?)null,CompanyId=(int?)null,PasswordHash=hash,PasswordSalt=salt,ApplicationId=app},transaction,commandTimeout:15,commandType:CommandType.StoredProcedure);
                subject=await connection.QuerySingleAsync<Guid>("SELECT Id FROM security.Users WHERE UserName=@name AND Email=@email",new{name="sysadmin",email="sysadmin@sysadmin.com"},transaction,commandTimeout:15);
                await connection.ExecuteAsync("UPDATE security.Users SET EmailActivated=1,EmailActivatedAt=SYSUTCDATETIME(),SalesActivationStatus=1,SalesActivatedAt=SYSUTCDATETIME() WHERE Id=@id",new{id=subject},transaction,commandTimeout:15);
                await connection.ExecuteAsync("security.User_AssignRole",new{UserName="sysadmin",RoleName="SysAdmin",ApplicationId=app},transaction,commandTimeout:15,commandType:CommandType.StoredProcedure);
                await transaction.CommitAsync(ct);created=true;
            }
            Console.WriteLine("SPEC012_MANUAL_ADMIN_CREATED user=sysadmin email=sysadmin@sysadmin.com role=SysAdmin application=TURNNO active=true retained-for-PO-tests");
            using var login=await client.PostAsync("/api/Auth/login",Json(new{UserName="sysadmin",Password=password,ApplicationCode="TURNNO"}),ct);
            if(login.StatusCode!=HttpStatusCode.OK)throw new InvalidOperationException("LOGIN_HTTP_"+(int)login.StatusCode);
            using var logged=JsonDocument.Parse(await login.Content.ReadAsStringAsync(ct));
            using var request=new HttpRequestMessage(HttpMethod.Get,"/api/turnno/kiosk-devices/preregistrations?page=1&pageSize=1");
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",logged.RootElement.GetProperty("accessToken").GetString());
            using var pending=await client.SendAsync(request,ct);
            if(pending.StatusCode!=HttpStatusCode.OK)throw new InvalidOperationException("SYSADMIN_ACCESS_HTTP_"+(int)pending.StatusCode);
            Console.WriteLine("SPEC012_MANUAL_ADMIN_VERIFIED login=200 SysAdmin-pending-list=200 account-left-active no-existing-accounts-modified no-email-push");return 0;
        }
        catch(Exception ex)
        {
            Console.WriteLine("SPEC012_MANUAL_ADMIN_FAILED account-created="+created+" type="+ex.GetType().Name+(ex is InvalidOperationException?" reason="+ex.Message:"")+" no-password-token-output");return 2;
        }
    }
}
