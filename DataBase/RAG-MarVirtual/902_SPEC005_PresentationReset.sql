SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'MarVirtualDb_Dev' THROW 51942, N'Fixture solo DEV.', 1;
BEGIN TRY
 BEGIN TRANSACTION;
 DECLARE @AppA UNIQUEIDENTIFIER='D5070000-0000-4000-8000-000000000001',
         @AppB UNIQUEIDENTIFIER='D5070000-0000-4000-8000-000000000002',
         @CoA UNIQUEIDENTIFIER='D5070000-0000-4000-8000-000000000011',
         @CoB UNIQUEIDENTIFIER='D5070000-0000-4000-8000-000000000012',
         @UserA UNIQUEIDENTIFIER='D5070000-0000-4000-8000-000000000021',
         @UserB UNIQUEIDENTIFIER='D5070000-0000-4000-8000-000000000022',
         @UserInactive UNIQUEIDENTIFIER='D5070000-0000-4000-8000-000000000023';
 IF EXISTS (SELECT 1 FROM security.Applications WHERE Id IN (@AppA,@AppB) AND Code NOT IN (N'SPEC005PQA_APP_A',N'SPEC005PQA_APP_B'))
    OR EXISTS (SELECT 1 FROM security.GeneralCompanies WHERE Id IN (@CoA,@CoB) AND Code NOT IN (N'SPEC005PQA_CO_A',N'SPEC005PQA_CO_B'))
    OR EXISTS (SELECT 1 FROM security.Users WHERE Id IN (@UserA,@UserB,@UserInactive) AND UserName NOT LIKE 'spec005pqa.%')
   THROW 51943, N'El fixture entró en conflicto con datos existentes.', 1;

 DELETE FROM security.DeviceRegistrations WHERE UserId IN (@UserA,@UserB,@UserInactive) AND InstallationId IN (N'SPEC005PQA_INSTALL_A',N'SPEC005PQA_INSTALL_INACTIVE');
 DELETE FROM security.UserRoles WHERE UserId IN (@UserA,@UserB,@UserInactive) AND ApplicationId IN (@AppA,@AppB);
 DELETE rs FROM security.RoleScreens rs JOIN security.Roles r ON r.Id=rs.RoleId WHERE r.ApplicationId IN (@AppA,@AppB);
 DELETE FROM security.ApplicationUsers WHERE UserId IN (@UserA,@UserB,@UserInactive) AND ApplicationId IN (@AppA,@AppB);
 DELETE FROM security.CompanyApplications WHERE GeneralCompanyId IN (@CoA,@CoB) AND ApplicationId IN (@AppA,@AppB);
 DELETE FROM security.Roles WHERE ApplicationId IN (@AppA,@AppB);
 DELETE FROM security.Screens WHERE ApplicationId IN (@AppA,@AppB);
 DELETE FROM security.GeneralCompanies WHERE Id IN (@CoA,@CoB);
 DELETE FROM security.Applications WHERE Id IN (@AppA,@AppB);
 DELETE FROM security.Users WHERE Id IN (@UserA,@UserB,@UserInactive);
 COMMIT;
END TRY
BEGIN CATCH
 IF XACT_STATE() <> 0 ROLLBACK;
 THROW;
END CATCH;