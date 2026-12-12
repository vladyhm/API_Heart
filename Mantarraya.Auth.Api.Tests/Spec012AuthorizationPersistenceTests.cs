using Microsoft.Data.SqlClient;
using static Spec012TestFixtures;

// Comparte el esquema nuevo y el cleanup de la suite SQL; nunca modifica catálogo ni usuarios reales.
internal static partial class Spec012PreRegistrationPersistenceTests
{
    private static async Task CatalogEligibility()
    {
        await Sql($"""
            CREATE TABLE {Q("Users")}(Id uniqueidentifier PRIMARY KEY,IsActive bit NOT NULL,IsBlocked bit NOT NULL,IsDeleted bit NOT NULL);
            CREATE TABLE {Q("Applications")}(Id uniqueidentifier PRIMARY KEY,Code nvarchar(30),IsActive bit);
            CREATE TABLE {Q("ApplicationUsers")}(UserId uniqueidentifier,ApplicationId uniqueidentifier,IsActive bit);
            CREATE TABLE {Q("Roles")}(Id uniqueidentifier PRIMARY KEY,ApplicationId uniqueidentifier,Name nvarchar(30));
            CREATE TABLE {Q("UserRoles")}(UserId uniqueidentifier,ApplicationId uniqueidentifier,RoleId uniqueidentifier);
            CREATE TABLE {Q("DeviceRegistrations")}(Id int PRIMARY KEY,UserId uniqueidentifier,IsActive bit,Platform nvarchar(20),PushToken nvarchar(255));
            DECLARE @app uniqueidentifier='9CEDF724-D6FE-F011-832E-0022487BBE5D',@user uniqueidentifier='00000000-0000-0000-0000-000000000012',@role uniqueidentifier=NEWID();
            INSERT {Q("Users")} VALUES(@user,1,0,0);
            INSERT {Q("Applications")} VALUES(@app,N'TURNNO',1);
            INSERT {Q("ApplicationUsers")} VALUES(@user,@app,1);
            INSERT {Q("Roles")} VALUES(@role,@app,N'SysAdmin');
            INSERT {Q("UserRoles")} VALUES(@user,@app,@role);
            INSERT {Q("DeviceRegistrations")} VALUES(1,@user,1,N'fcm',N'synthetic-only'),(2,@user,0,N'fcm',N'inactive'),(3,@user,1,N'other',N'other'),(4,@user,1,N'fcm',N'');
            """);
        await Batches(File.ReadAllText("API/DataBase/security/015_SPEC012_KioskAdministration.sql"));
        await Batches(File.ReadAllText("API/DataBase/security/015_SPEC012_NotificationRecipients.sql"));
        var app=Guid.Parse("9CEDF724-D6FE-F011-832E-0022487BBE5D");var user=Guid.Parse("00000000-0000-0000-0000-000000000012");
        async Task<bool> Access()=>Convert.ToBoolean(await Sql($"EXEC {Q("KioskAdministration_CheckAccess")} @Subject=@s,@ApplicationId=@a",new SqlParameter("@s",user),new SqlParameter("@a",app)));
        Check(await Access(),"Eligible global SysAdmin denied");
        foreach(var column in new[]{"IsBlocked","IsDeleted","IsActive"})
        {
            var value=column=="IsActive"?0:1;await Sql($"UPDATE {Q("Users")} SET {column}={value}");
            Check(!await Access(),"Restricted catalog user accepted");await Sql($"UPDATE {Q("Users")} SET {column}={1-value}");
        }
        var count=Convert.ToInt32(await Sql($"DECLARE @r table(UserId uniqueidentifier,DeviceRegistrationId int,PushToken nvarchar(255));INSERT @r EXEC {Q("KioskAdministration_GetNotificationRecipients")} @ApplicationId=@a;SELECT COUNT(*) FROM @r WHERE DeviceRegistrationId=1",new SqlParameter("@a",app)));
        Check(count==1,"Eligible token selection");
        await Sql($"UPDATE {Q("Roles")} SET Name=N'ADMIN'");Check(!await Access(),"ADMIN inherited SysAdmin");
        count=Convert.ToInt32(await Sql($"DECLARE @r table(UserId uniqueidentifier,DeviceRegistrationId int,PushToken nvarchar(255));INSERT @r EXEC {Q("KioskAdministration_GetNotificationRecipients")} @ApplicationId=@a;SELECT COUNT(*) FROM @r",new SqlParameter("@a",app)));
        Check(count==0,"ADMIN received push");
        await Sql($"UPDATE {Q("Roles")} SET Name=N'SysAdmin',ApplicationId=NEWID()");Check(!await Access(),"Cross-application role accepted");
        Pass("catalogo-SysAdmin-global-vigente-FCM-sin-ADMIN-ni-otra-aplicacion");
    }
}
