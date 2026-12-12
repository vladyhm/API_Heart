SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'MarVirtualDb_Dev' THROW 51900, 'Harness SPEC005 sólo permitido en MarVirtualDb_Dev.', 1;
IF OBJECT_ID(N'MARVIRTUAL.Chat_ExploreAccess',N'P') IS NULL THROW 51901, 'Falta el SP del Explorador.', 1;

DECLARE @OperatorUserId UNIQUEIDENTIFIER, @OperatorApplicationId UNIQUEIDENTIFIER;
SELECT TOP (1) @OperatorUserId=OwnerUserId, @OperatorApplicationId=OwnerApplicationId
FROM MARVIRTUAL.ChatConversationContext ORDER BY UpdatedAtUtc DESC;
IF @OperatorUserId IS NULL OR @OperatorApplicationId IS NULL THROW 51902, 'Se requiere un contexto Faro autorizado reciente.', 1;

BEGIN TRY
 BEGIN TRANSACTION;
 DECLARE @AppA UNIQUEIDENTIFIER='D5000000-0000-4000-8000-000000000001',
         @AppB UNIQUEIDENTIFIER='D5000000-0000-4000-8000-000000000002',
         @CoA UNIQUEIDENTIFIER='D5000000-0000-4000-8000-000000000011',
         @CoB UNIQUEIDENTIFIER='D5000000-0000-4000-8000-000000000012',
         @UserA UNIQUEIDENTIFIER='D5000000-0000-4000-8000-000000000021',
         @UserB UNIQUEIDENTIFIER='D5000000-0000-4000-8000-000000000022',
         @UserInactive UNIQUEIDENTIFIER='D5000000-0000-4000-8000-000000000023';

 INSERT security.Applications(Id,Code,Name,IsActive,CreatedAt)
 VALUES(@AppA,N'SPEC005QA_APP_A',N'SPEC005QA Aplicación A',1,SYSUTCDATETIME()),
       (@AppB,N'SPEC005QA_APP_B',N'SPEC005QA Aplicación B',1,SYSUTCDATETIME());
 INSERT security.GeneralCompanies(Id,Code,Name,IsActive,CreatedAt)
 VALUES(@CoA,N'SPEC005QA_CO_A',N'SPEC005QA Compañía A',1,SYSUTCDATETIME()),
       (@CoB,N'SPEC005QA_CO_B',N'SPEC005QA Compañía B',1,SYSUTCDATETIME());
 INSERT security.CompanyApplications(GeneralCompanyId,ApplicationId,IsActive,EnabledAt)
 VALUES(@CoA,@AppA,1,SYSUTCDATETIME()),(@CoA,@AppB,1,SYSUTCDATETIME()),(@CoB,@AppB,1,SYSUTCDATETIME()),(@CoB,@AppA,0,SYSUTCDATETIME());

 DECLARE @ScreenA TABLE(Id INT); DECLARE @ScreenAInactive TABLE(Id INT); DECLARE @ScreenB TABLE(Id INT);
 INSERT security.Screens(ApplicationId,Code,Route,Title,IsActive,SortOrder,CreatedAt)
 OUTPUT inserted.Id INTO @ScreenA VALUES(@AppA,N'SPEC005QA_SCREEN_A',N'/spec005qa/a',N'SPEC005QA Pantalla A',1,1,SYSUTCDATETIME());
 INSERT security.Screens(ApplicationId,Code,Route,Title,IsActive,SortOrder,CreatedAt)
 OUTPUT inserted.Id INTO @ScreenAInactive VALUES(@AppA,N'SPEC005QA_SCREEN_A_INACTIVE',N'/spec005qa/a-inactive',N'SPEC005QA Pantalla inactiva',0,2,SYSUTCDATETIME());
 INSERT security.Screens(ApplicationId,Code,Route,Title,IsActive,SortOrder,CreatedAt)
 OUTPUT inserted.Id INTO @ScreenB VALUES(@AppB,N'SPEC005QA_SCREEN_B',N'/spec005qa/b',N'SPEC005QA Pantalla B',1,1,SYSUTCDATETIME());

 INSERT security.Users(Id,UserName,Email,PasswordHash,PasswordSalt,IsActive,MustChangePass,CreatedAt,Name,SalesActivationStatus,EmailActivated,IsBlocked,IsDeleted)
 VALUES(@UserA,N'spec005qa.vladimir.a',N'spec005qa.vladimir.a@invalid.test',0x01020304,0x05060708,1,1,SYSUTCDATETIME(),N'SPEC005QA Homónimo',1,1,0,0),
       (@UserB,N'spec005qa.vladimir.b',N'spec005qa.vladimir.b@invalid.test',0x01020304,0x05060708,1,1,SYSUTCDATETIME(),N'SPEC005QA Homónimo',1,1,0,0),
       (@UserInactive,N'spec005qa.inactive',N'spec005qa.inactive@invalid.test',0x01020304,0x05060708,0,1,SYSUTCDATETIME(),N'SPEC005QA Inactivo',1,1,0,0);
 INSERT security.ApplicationUsers(ApplicationId,UserId,IsActive,JoinedAt)
 VALUES(@AppA,@UserA,1,SYSUTCDATETIME()),(@AppB,@UserA,1,SYSUTCDATETIME()),(@AppA,@UserB,1,SYSUTCDATETIME()),
       (@AppA,@UserInactive,1,SYSUTCDATETIME()),(@AppB,@UserB,0,SYSUTCDATETIME());

 DECLARE @RoleA TABLE(Id INT); DECLARE @RoleA2 TABLE(Id INT); DECLARE @RoleB TABLE(Id INT);
 INSERT security.Roles(Name,Description,ApplicationId) OUTPUT inserted.Id INTO @RoleA VALUES(N'SPEC005QA_ROLE_A',N'Rol sintético A',@AppA);
 INSERT security.Roles(Name,Description,ApplicationId) OUTPUT inserted.Id INTO @RoleA2 VALUES(N'SPEC005QA_ROLE_SECOND',N'Segundo rol sintético A',@AppA);
 INSERT security.Roles(Name,Description,ApplicationId) OUTPUT inserted.Id INTO @RoleB VALUES(N'SPEC005QA_ROLE_B',N'Rol sintético B',@AppB);
 DECLARE @RoleAId INT=(SELECT Id FROM @RoleA), @RoleA2Id INT=(SELECT Id FROM @RoleA2), @RoleBId INT=(SELECT Id FROM @RoleB);
 DECLARE @ScreenAId INT=(SELECT Id FROM @ScreenA), @ScreenAInactiveId INT=(SELECT Id FROM @ScreenAInactive), @ScreenBId INT=(SELECT Id FROM @ScreenB);
 INSERT security.RoleScreens(RoleId,ScreenId,GrantedAt)
 VALUES(@RoleAId,@ScreenAId,SYSUTCDATETIME()),(@RoleA2Id,@ScreenAId,SYSUTCDATETIME()),(@RoleAId,@ScreenAInactiveId,SYSUTCDATETIME()),(@RoleBId,@ScreenBId,SYSUTCDATETIME());
 INSERT security.UserRoles(UserId,RoleId,AssignedAt,ApplicationId)
 VALUES(@UserA,@RoleAId,SYSUTCDATETIME(),@AppA),(@UserA,@RoleA2Id,SYSUTCDATETIME(),@AppA),(@UserA,@RoleBId,SYSUTCDATETIME(),@AppB),(@UserB,@RoleAId,SYSUTCDATETIME(),@AppA),(@UserInactive,@RoleAId,SYSUTCDATETIME(),@AppA);

 INSERT security.DeviceRegistrations(UserId,InstallationId,PushToken,Platform,IsActive,LastSeen,AppVersion,CreatedAt)
 VALUES(@UserA,N'SPEC005QA_INSTALL_A',N'SPEC005QA_SYNTHETIC_TOKEN',N'Web',1,SYSUTCDATETIME(),N'5.0.0-test',SYSUTCDATETIME()),
       (@UserA,N'SPEC005QA_INSTALL_INACTIVE',N'SPEC005QA_SYNTHETIC_TOKEN_INACTIVE',N'Web',0,SYSUTCDATETIME(),N'4.0.0-test',SYSUTCDATETIME());

 CREATE TABLE #Actual(LeftName NVARCHAR(200),LeftCode NVARCHAR(100),RightName NVARCHAR(200),RightCode NVARCHAR(100),LeftStatus NVARCHAR(32),RightStatus NVARCHAR(32),Detail NVARCHAR(300),LastSeen DATETIME2(7) NULL);
 DECLARE @Count INT;

 INSERT #Actual EXEC MARVIRTUAL.Chat_ExploreAccess @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,@RelationCode='COMPANY_APPLICATION',@DirectionCode='LEFT_TO_RIGHT',@CompanyQuery=N'SPEC005QA_CO_A';
 SET @Count=(SELECT COUNT(*) FROM #Actual); IF @Count<>2 THROW 51910, 'T005-01 company to application failed.', 1; PRINT 'PASS T005-01 company -> applications; inactive link excluded.';
 DELETE #Actual;
 INSERT #Actual EXEC MARVIRTUAL.Chat_ExploreAccess @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,@RelationCode='COMPANY_APPLICATION',@DirectionCode='RIGHT_TO_LEFT',@ApplicationQuery=N'SPEC005QA_APP_B';
 SET @Count=(SELECT COUNT(*) FROM #Actual); IF @Count<>2 THROW 51911, 'T005-01 application to company failed.', 1; PRINT 'PASS T005-01 application -> companies.';

 DELETE #Actual;
 INSERT #Actual EXEC MARVIRTUAL.Chat_ExploreAccess @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,@RelationCode='APPLICATION_SCREEN',@DirectionCode='LEFT_TO_RIGHT',@ApplicationQuery=N'SPEC005QA_APP_A';
 SET @Count=(SELECT COUNT(*) FROM #Actual); IF @Count<>1 THROW 51912, 'T005-02 application to screen failed.', 1; PRINT 'PASS T005-02 application -> screens; inactive screen excluded.';
 DELETE #Actual;
 INSERT #Actual EXEC MARVIRTUAL.Chat_ExploreAccess @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,@RelationCode='APPLICATION_SCREEN',@DirectionCode='RIGHT_TO_LEFT',@SubjectQuery=N'SPEC005QA_SCREEN_A';
 SET @Count=(SELECT COUNT(*) FROM #Actual); IF @Count<>1 THROW 51913, 'T005-02 screen to application failed.', 1; PRINT 'PASS T005-02 screen -> application.';

 DELETE #Actual;
 INSERT #Actual EXEC MARVIRTUAL.Chat_ExploreAccess @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,@RelationCode='SCREEN_ROLE',@DirectionCode='LEFT_TO_RIGHT',@SubjectQuery=N'SPEC005QA_SCREEN_A';
 SET @Count=(SELECT COUNT(*) FROM #Actual); IF @Count<>2 THROW 51914, 'T005-03 screen to roles failed.', 1; PRINT 'PASS T005-03 screen -> roles.';
 DELETE #Actual;
 INSERT #Actual EXEC MARVIRTUAL.Chat_ExploreAccess @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,@RelationCode='SCREEN_ROLE',@DirectionCode='RIGHT_TO_LEFT',@SubjectQuery=N'SPEC005QA_ROLE_A';
 SET @Count=(SELECT COUNT(*) FROM #Actual); IF @Count<>1 THROW 51915, 'T005-03 role to screens failed.', 1; PRINT 'PASS T005-03 role -> screens.';

 DELETE #Actual;
 INSERT #Actual EXEC MARVIRTUAL.Chat_ExploreAccess @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,@RelationCode='ROLE_USER',@DirectionCode='LEFT_TO_RIGHT',@SubjectQuery=N'SPEC005QA_ROLE_A';
 SET @Count=(SELECT COUNT(*) FROM #Actual); IF @Count<>2 THROW 51916, 'T005-04 role to users failed.', 1; PRINT 'PASS T005-04 role -> users; inactive user excluded.';
 DELETE #Actual;
 INSERT #Actual EXEC MARVIRTUAL.Chat_ExploreAccess @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,@RelationCode='ROLE_USER',@DirectionCode='RIGHT_TO_LEFT',@SubjectQuery=N'spec005qa.vladimir.a';
 SET @Count=(SELECT COUNT(*) FROM #Actual); IF @Count<>3 THROW 51917, 'T005-04 user to roles failed.', 1; PRINT 'PASS T005-04 user -> roles across applications.';

 DELETE #Actual;
 INSERT #Actual EXEC MARVIRTUAL.Chat_ExploreAccess @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,@RelationCode='APPLICATION_USER',@DirectionCode='LEFT_TO_RIGHT',@ApplicationQuery=N'SPEC005QA_APP_A';
 SET @Count=(SELECT COUNT(*) FROM #Actual); IF @Count<>2 THROW 51918, 'T005-05 app to users failed.', 1; PRINT 'PASS T005-05 application -> users; inactive account excluded.';
 DELETE #Actual;
 INSERT #Actual EXEC MARVIRTUAL.Chat_ExploreAccess @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,@RelationCode='APPLICATION_USER',@DirectionCode='RIGHT_TO_LEFT',@SubjectQuery=N'spec005qa.vladimir.a';
 SET @Count=(SELECT COUNT(*) FROM #Actual); IF @Count<>2 THROW 51919, 'T005-05 user to applications failed.', 1; PRINT 'PASS T005-05 user -> applications; inactive membership excluded.';

 DELETE #Actual;
 INSERT #Actual EXEC MARVIRTUAL.Chat_ExploreAccess @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,@RelationCode='USER_DEVICE',@DirectionCode='LEFT_TO_RIGHT',@SubjectQuery=N'spec005qa.vladimir.a';
 SET @Count=(SELECT COUNT(*) FROM #Actual); IF @Count<>1 THROW 51920, 'T005-06 user to devices failed.', 1;
 IF EXISTS(SELECT 1 FROM #Actual WHERE Detail LIKE N'%SPEC005QA_SYNTHETIC_TOKEN%' OR LeftCode LIKE N'%INSTALL%' OR RightCode LIKE N'%INSTALL%') THROW 51921, 'T005-06 device payload exposed synthetic secret/installation.', 1;
 PRINT 'PASS T005-06 user -> device record; inactive excluded and token/installation absent.';
 DELETE #Actual;
 INSERT #Actual EXEC MARVIRTUAL.Chat_ExploreAccess @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,@RelationCode='USER_DEVICE',@DirectionCode='RIGHT_TO_LEFT',@SubjectQuery=N'5.0.0-test';
 SET @Count=(SELECT COUNT(*) FROM #Actual); IF @Count<>1 THROW 51922, 'T005-06 device to user failed.', 1; PRINT 'PASS T005-06 device -> user.';

 DELETE #Actual;
 INSERT #Actual EXEC MARVIRTUAL.Chat_ExploreAccess @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,@RelationCode='USER_VISIBLE_SCREENS',@DirectionCode='LEFT_TO_RIGHT',@SubjectQuery=N'spec005qa.vladimir.a',@ApplicationQuery=N'SPEC005QA_APP_A';
 SET @Count=(SELECT COUNT(*) FROM #Actual); IF @Count<>1 THROW 51923, 'T005-13 effective screen deduplication failed.', 1; PRINT 'PASS T005-13 effective visible screens deduplicated across two roles.';
 ROLLBACK TRANSACTION;
 PRINT 'PASS SPEC005 synthetic integration harness rolled back; no fixtures retained.';
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
 THROW;
END CATCH;

