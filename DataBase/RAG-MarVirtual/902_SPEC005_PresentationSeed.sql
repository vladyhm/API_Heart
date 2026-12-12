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

 INSERT security.Applications(Id,Code,Name,IsActive,CreatedAt)
 VALUES(@AppA,N'SPEC005PQA_APP_A',N'SPEC005PQA Aplicación A',1,SYSUTCDATETIME()),
       (@AppB,N'SPEC005PQA_APP_B',N'SPEC005PQA Aplicación B',1,SYSUTCDATETIME());
 INSERT security.GeneralCompanies(Id,Code,Name,IsActive,CreatedAt)
 VALUES(@CoA,N'SPEC005PQA_CO_A',N'SPEC005PQA Compañía A',1,SYSUTCDATETIME()),
       (@CoB,N'SPEC005PQA_CO_B',N'SPEC005PQA Compañía B',1,SYSUTCDATETIME());
 INSERT security.CompanyApplications(GeneralCompanyId,ApplicationId,IsActive,EnabledAt)
 VALUES(@CoA,@AppA,1,SYSUTCDATETIME()),(@CoA,@AppB,1,SYSUTCDATETIME()),(@CoB,@AppB,1,SYSUTCDATETIME()),(@CoB,@AppA,0,SYSUTCDATETIME());

 DECLARE @ScreenA TABLE(Id INT); DECLARE @ScreenAInactive TABLE(Id INT); DECLARE @ScreenB TABLE(Id INT);
 INSERT security.Screens(ApplicationId,Code,Route,Title,IsActive,SortOrder,CreatedAt)
 OUTPUT inserted.Id INTO @ScreenA VALUES(@AppA,N'SPEC005PQA_SCREEN_A',N'/spec005pqa/a',N'SPEC005PQA Pantalla A',1,1,SYSUTCDATETIME());
 INSERT security.Screens(ApplicationId,Code,Route,Title,IsActive,SortOrder,CreatedAt)
 OUTPUT inserted.Id INTO @ScreenAInactive VALUES(@AppA,N'SPEC005PQA_SCREEN_A_INACTIVE',N'/spec005pqa/a-inactive',N'SPEC005PQA Pantalla inactiva',0,2,SYSUTCDATETIME());
 INSERT security.Screens(ApplicationId,Code,Route,Title,IsActive,SortOrder,CreatedAt)
 OUTPUT inserted.Id INTO @ScreenB VALUES(@AppB,N'SPEC005PQA_SCREEN_B',N'/spec005pqa/b',N'SPEC005PQA Pantalla B',1,1,SYSUTCDATETIME());

 INSERT security.Users(Id,UserName,Email,PasswordHash,PasswordSalt,IsActive,MustChangePass,CreatedAt,Name,SalesActivationStatus,EmailActivated,IsBlocked,IsDeleted)
 VALUES(@UserA,N'spec005pqa.vladimir.a',N'spec005pqa.vladimir.a@invalid.test',0x01020304,0x05060708,1,1,SYSUTCDATETIME(),N'SPEC005PQA Homónimo',1,1,0,0),
       (@UserB,N'spec005pqa.vladimir.b',N'spec005pqa.vladimir.b@invalid.test',0x01020304,0x05060708,1,1,SYSUTCDATETIME(),N'SPEC005PQA Homónimo',1,1,0,0),
       (@UserInactive,N'spec005pqa.inactive',N'spec005pqa.inactive@invalid.test',0x01020304,0x05060708,0,1,SYSUTCDATETIME(),N'SPEC005PQA Inactivo',1,1,0,0);
 INSERT security.ApplicationUsers(ApplicationId,UserId,IsActive,JoinedAt)
 VALUES(@AppA,@UserA,1,SYSUTCDATETIME()),(@AppB,@UserA,1,SYSUTCDATETIME()),(@AppA,@UserB,1,SYSUTCDATETIME()),
       (@AppA,@UserInactive,1,SYSUTCDATETIME()),(@AppB,@UserB,0,SYSUTCDATETIME());

 DECLARE @RoleA TABLE(Id INT); DECLARE @RoleA2 TABLE(Id INT); DECLARE @RoleB TABLE(Id INT);
 INSERT security.Roles(Name,Description,ApplicationId) OUTPUT inserted.Id INTO @RoleA VALUES(N'SPEC005PQA_ROLE_A',N'Rol sintético A',@AppA);
 INSERT security.Roles(Name,Description,ApplicationId) OUTPUT inserted.Id INTO @RoleA2 VALUES(N'SPEC005PQA_ROLE_SECOND',N'Segundo rol sintético A',@AppA);
 INSERT security.Roles(Name,Description,ApplicationId) OUTPUT inserted.Id INTO @RoleB VALUES(N'SPEC005PQA_ROLE_B',N'Rol sintético B',@AppB);
 DECLARE @RoleAId INT=(SELECT Id FROM @RoleA), @RoleA2Id INT=(SELECT Id FROM @RoleA2), @RoleBId INT=(SELECT Id FROM @RoleB);
 DECLARE @ScreenAId INT=(SELECT Id FROM @ScreenA), @ScreenAInactiveId INT=(SELECT Id FROM @ScreenAInactive), @ScreenBId INT=(SELECT Id FROM @ScreenB);
 INSERT security.RoleScreens(RoleId,ScreenId,GrantedAt)
 VALUES(@RoleAId,@ScreenAId,SYSUTCDATETIME()),(@RoleA2Id,@ScreenAId,SYSUTCDATETIME()),(@RoleAId,@ScreenAInactiveId,SYSUTCDATETIME()),(@RoleBId,@ScreenBId,SYSUTCDATETIME());
 INSERT security.UserRoles(UserId,RoleId,AssignedAt,ApplicationId)
 VALUES(@UserA,@RoleAId,SYSUTCDATETIME(),@AppA),(@UserA,@RoleA2Id,SYSUTCDATETIME(),@AppA),(@UserA,@RoleBId,SYSUTCDATETIME(),@AppB),(@UserB,@RoleAId,SYSUTCDATETIME(),@AppA),(@UserInactive,@RoleAId,SYSUTCDATETIME(),@AppA);

 INSERT security.DeviceRegistrations(UserId,InstallationId,PushToken,Platform,IsActive,LastSeen,AppVersion,CreatedAt)
 VALUES(@UserA,N'SPEC005PQA_INSTALL_A',N'SPEC005PQA_SYNTHETIC_TOKEN',N'Web',1,SYSUTCDATETIME(),N'5.0.0-test',SYSUTCDATETIME()),
       (@UserA,N'SPEC005PQA_INSTALL_INACTIVE',N'SPEC005PQA_SYNTHETIC_TOKEN_INACTIVE',N'Web',0,SYSUTCDATETIME(),N'4.0.0-test',SYSUTCDATETIME());


 COMMIT;
END TRY
BEGIN CATCH
 IF XACT_STATE() <> 0 ROLLBACK;
 THROW;
END CATCH;