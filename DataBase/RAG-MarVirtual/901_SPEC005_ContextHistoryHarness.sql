SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'MarVirtualDb_Dev' THROW 51940, 'Harness SPEC005 sólo permitido en MarVirtualDb_Dev.', 1;
IF OBJECT_ID(N'MARVIRTUAL.Chat_ListConversations',N'P') IS NULL OR OBJECT_ID(N'MARVIRTUAL.Chat_ContextGet',N'P') IS NULL OR OBJECT_ID(N'MARVIRTUAL.Chat_ContextSave',N'P') IS NULL OR OBJECT_ID(N'MARVIRTUAL.Chat_ContextClear',N'P') IS NULL THROW 51941, 'Faltan SP de historial o contexto.', 1;

BEGIN TRY
 BEGIN TRANSACTION;
 CREATE TABLE #Pass(CaseName NVARCHAR(180) NOT NULL);
 DECLARE @AppId UNIQUEIDENTIFIER=(SELECT TOP(1) Id FROM security.Applications WHERE Code=N'ELFARO' AND IsActive=1),
         @AdminA UNIQUEIDENTIFIER='D5010000-0000-4000-8000-000000000001',
         @AdminB UNIQUEIDENTIFIER='D5010000-0000-4000-8000-000000000002',
         @RoleA INT,@RoleB INT,
         @A1 UNIQUEIDENTIFIER='D5010000-0000-4000-8000-000000000101',
         @A2 UNIQUEIDENTIFIER='D5010000-0000-4000-8000-000000000102',
         @A3 UNIQUEIDENTIFIER='D5010000-0000-4000-8000-000000000103',
         @A4 UNIQUEIDENTIFIER='D5010000-0000-4000-8000-000000000104',
         @B1 UNIQUEIDENTIFIER='D5010000-0000-4000-8000-000000000201',
         @B2 UNIQUEIDENTIFIER='D5010000-0000-4000-8000-000000000202',
         @B3 UNIQUEIDENTIFIER='D5010000-0000-4000-8000-000000000203',
         @B4 UNIQUEIDENTIFIER='D5010000-0000-4000-8000-000000000204';
 IF @AppId IS NULL THROW 51942, 'No existe ELFARO activo en el catálogo.', 1;
 IF EXISTS(SELECT 1 FROM security.Users WHERE Id IN(@AdminA,@AdminB)) OR EXISTS(SELECT 1 FROM MARVIRTUAL.ChatConversations WHERE ConversationId IN(@A1,@A2,@A3,@A4,@B1,@B2,@B3,@B4)) THROW 51943, 'Colisionó un identificador sintético; no se modifica ningún dato.', 1;

 INSERT security.Users(Id,UserName,Email,PasswordHash,PasswordSalt,IsActive,MustChangePass,CreatedAt,Name,SalesActivationStatus,EmailActivated,IsBlocked,IsDeleted)
 VALUES(@AdminA,N'spec005qa.admin.a',N'spec005qa.admin.a@invalid.test',0x01020304,0x05060708,1,1,SYSUTCDATETIME(),N'SPEC005 Administrador sintético A',1,1,0,0),
       (@AdminB,N'spec005qa.admin.b',N'spec005qa.admin.b@invalid.test',0x01020304,0x05060708,1,1,SYSUTCDATETIME(),N'SPEC005 Administrador sintético B',1,1,0,0);
 INSERT security.ApplicationUsers(ApplicationId,UserId,IsActive,JoinedAt) VALUES(@AppId,@AdminA,1,SYSUTCDATETIME()),(@AppId,@AdminB,1,SYSUTCDATETIME());
 SELECT TOP(1) @RoleA=Id FROM security.Roles WHERE ApplicationId=@AppId AND Name=N'FARO_ADMIN';
 IF @RoleA IS NULL THROW 51959, 'No existe FARO_ADMIN para preparar operadores sintéticos.', 1;
 INSERT security.UserRoles(UserId,RoleId,AssignedAt,ApplicationId) VALUES(@AdminA,@RoleA,SYSUTCDATETIME(),@AppId),(@AdminB,@RoleA,SYSUTCDATETIME(),@AppId);

 CREATE TABLE #Listed(ConversationId UNIQUEIDENTIFIER,Title NVARCHAR(120),UpdatedAt DATETIME2(7));
 INSERT #Listed EXEC MARVIRTUAL.Chat_ListConversations @AdminA,@AppId; IF (SELECT COUNT(*) FROM #Listed)<>0 THROW 51944,'T005-19 admin A empty history failed.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-19 admin A history 0.');
 DELETE #Listed; INSERT #Listed EXEC MARVIRTUAL.Chat_ListConversations @AdminB,@AppId; IF (SELECT COUNT(*) FROM #Listed)<>0 THROW 51945,'T005-19 admin B empty history failed.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-19 admin B history 0.');

 INSERT MARVIRTUAL.ChatConversations(ConversationId,OwnerUserId,OwnerApplicationId,Title,CreatedAt,UpdatedAt) VALUES(@A1,@AdminA,@AppId,N'SPEC005QA A1',SYSUTCDATETIME(),CONVERT(DATETIME2(7),'2099-01-01T00:00:01'));
 DELETE #Listed; INSERT #Listed EXEC MARVIRTUAL.Chat_ListConversations @AdminA,@AppId; IF (SELECT COUNT(*) FROM #Listed)<>1 THROW 51946,'T005-19 admin A history 1 failed.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-19 admin A history 1.');
 DELETE #Listed; INSERT #Listed EXEC MARVIRTUAL.Chat_ListConversations @AdminB,@AppId; IF (SELECT COUNT(*) FROM #Listed)<>0 THROW 51947,'T005-19 operator history isolation failed.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-19 histories isolated by operator.');

 INSERT MARVIRTUAL.ChatConversations(ConversationId,OwnerUserId,OwnerApplicationId,Title,CreatedAt,UpdatedAt) VALUES
 (@A2,@AdminA,@AppId,N'SPEC005QA A2',SYSUTCDATETIME(),CONVERT(DATETIME2(7),'2099-01-01T00:00:02')),
 (@A3,@AdminA,@AppId,N'SPEC005QA A3',SYSUTCDATETIME(),CONVERT(DATETIME2(7),'2099-01-01T00:00:03'));
 DELETE #Listed; INSERT #Listed EXEC MARVIRTUAL.Chat_ListConversations @AdminA,@AppId; IF (SELECT COUNT(*) FROM #Listed)<>3 THROW 51948,'T005-19 admin A history 3 failed.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-19 admin A history 3.');

 INSERT MARVIRTUAL.ChatConversations(ConversationId,OwnerUserId,OwnerApplicationId,Title,CreatedAt,UpdatedAt) VALUES(@A4,@AdminA,@AppId,N'SPEC005QA A4',SYSUTCDATETIME(),CONVERT(DATETIME2(7),'2099-01-01T00:00:04'));
 DELETE #Listed; INSERT #Listed EXEC MARVIRTUAL.Chat_ListConversations @AdminA,@AppId; IF (SELECT COUNT(*) FROM #Listed)<>3 OR EXISTS(SELECT 1 FROM #Listed WHERE ConversationId=@A1) OR NOT EXISTS(SELECT 1 FROM #Listed WHERE ConversationId=@A4) THROW 51949,'T005-19 admin A history max 3/order failed.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-19 admin A history 4 retains latest 3.');

 INSERT MARVIRTUAL.ChatConversations(ConversationId,OwnerUserId,OwnerApplicationId,Title,CreatedAt,UpdatedAt) VALUES(@B1,@AdminB,@AppId,N'SPEC005QA B1',SYSUTCDATETIME(),CONVERT(DATETIME2(7),'2099-01-01T00:00:01'));
 DELETE #Listed; INSERT #Listed EXEC MARVIRTUAL.Chat_ListConversations @AdminB,@AppId; IF (SELECT COUNT(*) FROM #Listed)<>1 THROW 51950,'T005-19 admin B history 1 failed.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-19 admin B history 1.');
 INSERT MARVIRTUAL.ChatConversations(ConversationId,OwnerUserId,OwnerApplicationId,Title,CreatedAt,UpdatedAt) VALUES
 (@B2,@AdminB,@AppId,N'SPEC005QA B2',SYSUTCDATETIME(),CONVERT(DATETIME2(7),'2099-01-01T00:00:02')),
 (@B3,@AdminB,@AppId,N'SPEC005QA B3',SYSUTCDATETIME(),CONVERT(DATETIME2(7),'2099-01-01T00:00:03'));
 DELETE #Listed; INSERT #Listed EXEC MARVIRTUAL.Chat_ListConversations @AdminB,@AppId; IF (SELECT COUNT(*) FROM #Listed)<>3 THROW 51951,'T005-19 admin B history 3 failed.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-19 admin B history 3.');
 INSERT MARVIRTUAL.ChatConversations(ConversationId,OwnerUserId,OwnerApplicationId,Title,CreatedAt,UpdatedAt) VALUES(@B4,@AdminB,@AppId,N'SPEC005QA B4',SYSUTCDATETIME(),CONVERT(DATETIME2(7),'2099-01-01T00:00:04'));
 DELETE #Listed; INSERT #Listed EXEC MARVIRTUAL.Chat_ListConversations @AdminB,@AppId; IF (SELECT COUNT(*) FROM #Listed)<>3 OR EXISTS(SELECT 1 FROM #Listed WHERE ConversationId=@B1) OR NOT EXISTS(SELECT 1 FROM #Listed WHERE ConversationId=@B4) THROW 51952,'T005-19 admin B history max 3/order failed.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-19 admin B history 4 retains latest 3.');

 DECLARE @FutureExpiry DATETIME2(7)=DATEADD(MINUTE,10,SYSUTCDATETIME()), @PastExpiry DATETIME2(7)=DATEADD(MINUTE,-1,SYSUTCDATETIME());
 EXEC MARVIRTUAL.Chat_ContextSave @AdminA,@AppId,@A1,'ROLE_USER','RIGHT_TO_LEFT',N'Vladimir',NULL,NULL,0,@FutureExpiry;
 EXEC MARVIRTUAL.Chat_ContextSave @AdminA,@AppId,@A1,'ROLE_USER','RIGHT_TO_LEFT',N'Ana',NULL,NULL,0,@FutureExpiry;
 EXEC MARVIRTUAL.Chat_ContextSave @AdminB,@AppId,@B1,'ROLE_USER','RIGHT_TO_LEFT',N'Bruno',NULL,NULL,0,@FutureExpiry;
 CREATE TABLE #Context(RelationCode VARCHAR(32),DirectionCode VARCHAR(32),SubjectQuery NVARCHAR(100),CompanyQuery NVARCHAR(100),ApplicationQuery NVARCHAR(100),ListEntityOnly BIT,ExpiresAtUtc DATETIME2(7));
 INSERT #Context EXEC MARVIRTUAL.Chat_ContextGet @AdminA,@AppId,@A1; IF (SELECT TOP(1) SubjectQuery FROM #Context)<>N'Ana' THROW 51953,'T005-25 latest valid selection did not replace previous context.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-25 latest selection replaces previous context.');
 DELETE #Context; INSERT #Context EXEC MARVIRTUAL.Chat_ContextGet @AdminB,@AppId,@B1; IF (SELECT TOP(1) SubjectQuery FROM #Context)<>N'Bruno' THROW 51954,'T005-19 context leaked between operators.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-19 context isolated per operator/conversation.');
 DELETE #Context; INSERT #Context EXEC MARVIRTUAL.Chat_ContextGet @AdminB,@AppId,@A1; IF (SELECT COUNT(*) FROM #Context)<>0 THROW 51955,'T005-19 context was readable cross-operator.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-19 cross-operator context lookup returns no row.');
 EXEC MARVIRTUAL.Chat_ContextSave @AdminA,@AppId,@A2,'ROLE_USER','RIGHT_TO_LEFT',N'Expirada',NULL,NULL,0,@PastExpiry;
 DELETE #Context; INSERT #Context EXEC MARVIRTUAL.Chat_ContextGet @AdminA,@AppId,@A2; IF (SELECT COUNT(*) FROM #Context)<>0 THROW 51956,'T005-24 expired context remained readable.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-24 expired context is not returned.');
 EXEC MARVIRTUAL.Chat_ContextClear @AdminA,@AppId;
 DELETE #Context; INSERT #Context EXEC MARVIRTUAL.Chat_ContextGet @AdminA,@AppId,@A1; IF (SELECT COUNT(*) FROM #Context)<>0 THROW 51957,'T005-24 context clear did not remove administrator contexts.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-24 logout/context clear removes selected operator contexts.');
 DELETE #Context; INSERT #Context EXEC MARVIRTUAL.Chat_ContextGet @AdminB,@AppId,@B1; IF (SELECT TOP(1) SubjectQuery FROM #Context)<>N'Bruno' THROW 51958,'T005-24 context clear crossed operator boundary.',1; INSERT #Pass(CaseName) VALUES(N'PASS T005-24 clearing A preserves B context.');

 SELECT CaseName FROM #Pass ORDER BY CaseName;
 ROLLBACK TRANSACTION;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
 THROW;
END CATCH;