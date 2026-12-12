-- SPEC 03 DEV only. @ExpectedDatabase is bound by the caller from SECRET.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF @ExpectedDatabase IS NULL OR @ExpectedDatabase <> DB_NAME() OR DB_NAME() NOT LIKE N'%[_]Dev'
    THROW 51930, N'La operación requiere la base DEV autorizada.', 1;

IF OBJECT_ID(N'security.Auth_Google_StoreChallenge', N'P') IS NULL
    OR OBJECT_ID(N'security.Auth_Google_CreateInvitation', N'P') IS NULL
    OR OBJECT_ID(N'security.Auth_Google_GetEligibleSessionUser', N'P') IS NULL
    OR OBJECT_ID(N'security.Auth_Google_CompleteLogin', N'P') IS NULL
    THROW 51931, N'Faltan los procedimientos Google existentes.', 1;

BEGIN TRY
    BEGIN TRANSACTION;
    EXEC sys.sp_executesql N'ALTER PROCEDURE security.Auth_Google_StoreChallenge
    @ApplicationId UNIQUEIDENTIFIER,
    @ChallengeHash VARBINARY(32)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF DATALENGTH(@ChallengeHash)<>32
        THROW 51410, N''SPEC003: challenge hash inválido.'', 1;
    IF NOT EXISTS (SELECT 1 FROM security.Applications WHERE Id=@ApplicationId AND Code IN (N''ELFARO'',N''RUTTO'') AND IsActive=1)
        THROW 51411, N''SPEC003: aplicación Google inactiva o inválida.'', 1;

    DECLARE @Now DATETIME2(7)=SYSUTCDATETIME();
    DELETE FROM security.GoogleLoginChallenges WHERE ApplicationId=@ApplicationId AND ExpiresAt < DATEADD(DAY,-1,@Now);
    INSERT INTO security.GoogleLoginChallenges (ChallengeHash,ApplicationId,CreatedAt,ExpiresAt)
        VALUES (@ChallengeHash,@ApplicationId,@Now,DATEADD(MINUTE,5,@Now));
    SELECT DATEADD(MINUTE,5,@Now) AS ExpiresAt;
END;';

    EXEC sys.sp_executesql N'ALTER PROCEDURE security.Auth_Google_CreateInvitation
    @ApplicationId UNIQUEIDENTIFIER,
    @OperatorEmail NVARCHAR(512),
    @CodeHash VARBINARY(32),
    @ReturnRecipient BIT=1
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF DATALENGTH(@CodeHash)<>32
        THROW 51420, N''SPEC003: hash de invitación inválido.'', 1;
    IF NOT EXISTS (SELECT 1 FROM security.Applications WHERE Id=@ApplicationId AND Code IN (N''ELFARO'',N''RUTTO'') AND IsActive=1)
        THROW 51421, N''SPEC003: aplicación Google inactiva o inválida.'', 1;

    DECLARE @UserId UNIQUEIDENTIFIER, @Email NVARCHAR(512), @Name NVARCHAR(300), @Now DATETIME2(7)=SYSUTCDATETIME();
    SELECT @UserId=u.Id,@Email=u.Email,@Name=u.Name
    FROM security.Users u
    INNER JOIN security.ApplicationUsers au ON au.UserId=u.Id AND au.ApplicationId=@ApplicationId AND au.IsActive=1
    WHERE u.Email=@OperatorEmail AND u.IsActive=1 AND u.IsDeleted=0 AND u.IsBlocked=0
      AND u.EmailActivated=1 AND u.SalesActivationStatus=1;
    IF @UserId IS NULL
        THROW 51422, N''SPEC003: el destinatario no cumple la elegibilidad de la aplicación.'', 1;
    IF EXISTS (SELECT 1 FROM security.Applications WHERE Id=@ApplicationId AND Code=N''RUTTO'')
       AND NOT EXISTS (
           SELECT 1 FROM security.UserRoles ur
           JOIN security.Roles r ON r.Id=ur.RoleId AND r.ApplicationId=ur.ApplicationId
           WHERE ur.UserId=@UserId AND ur.ApplicationId=@ApplicationId
             AND r.Name IN (N''Administrador'',N''Operador'')
       )
        THROW 51422, N''SPEC003: el destinatario no cumple la elegibilidad de la aplicación.'', 1;
    IF EXISTS (SELECT 1 FROM security.UserExternalIdentities WHERE Provider=N''Google'' AND UserId=@UserId)
        THROW 51423, N''SPEC003: el operador ya tiene una identidad vinculada.'', 1;
    IF EXISTS (SELECT 1 FROM security.GoogleLoginInvitations WHERE ApplicationId=@ApplicationId AND UserId=@UserId AND ConsumedAt IS NULL AND ExpiresAt>@Now)
        THROW 51424, N''SPEC003: ya existe una invitación vigente.'', 1;

    INSERT INTO security.GoogleLoginInvitations (ApplicationId,UserId,CodeHash,CreatedAt,ExpiresAt)
        VALUES (@ApplicationId,@UserId,@CodeHash,@Now,DATEADD(MINUTE,15,@Now));
    IF @ReturnRecipient=1
        SELECT @UserId AS UserId,@Email AS Email,@Name AS Name,DATEADD(MINUTE,15,@Now) AS ExpiresAt;
    ELSE
        SELECT N''CREATED'' AS Result;
END;';

    EXEC sys.sp_executesql N'ALTER PROCEDURE security.Auth_Google_GetEligibleSessionUser
    @UserId UNIQUEIDENTIFIER,
    @ApplicationId UNIQUEIDENTIFIER,
    @CompanyId UNIQUEIDENTIFIER=NULL
AS
BEGIN
    SET NOCOUNT ON;

    SELECT u.Id AS UserId, u.UserName, u.Email, r.Name AS RoleName
    FROM security.Users u
    INNER JOIN security.ApplicationUsers au
        ON au.UserId=u.Id AND au.ApplicationId=@ApplicationId AND au.IsActive=1
    LEFT JOIN security.UserRoles ur
        ON ur.UserId=u.Id AND ur.ApplicationId=@ApplicationId
    LEFT JOIN security.Roles r
        ON r.Id=ur.RoleId AND r.ApplicationId=@ApplicationId
    WHERE u.Id=@UserId
      AND u.IsActive=1
      AND u.IsDeleted=0
      AND u.IsBlocked=0
      AND u.EmailActivated=1
      AND u.SalesActivationStatus=1
      AND EXISTS (
          SELECT 1 FROM security.Applications a
          WHERE a.Id=@ApplicationId AND a.IsActive=1 AND (
              a.Code=N''ELFARO''
              OR (
                  a.Code=N''RUTTO'' AND EXISTS (
                      SELECT 1 FROM security.CompanyApplications ca
                      JOIN security.GeneralCompanies c ON c.Id=ca.GeneralCompanyId
                      WHERE ca.ApplicationId=a.Id AND ca.GeneralCompanyId=@CompanyId
                        AND ca.IsActive=1 AND c.IsActive=1
                  )
                  AND (
                      r.Name=N''Administrador''
                      OR (r.Name=N''Operador'' AND EXISTS (
                          SELECT 1 FROM RUTTO.Operador o
                          WHERE o.UserId=u.Id AND o.CompanyId=@CompanyId AND o.Activo=1
                      ))
                  )
              )
          )
      );
END;';

    EXEC sys.sp_executesql N'ALTER PROCEDURE security.Auth_Google_CompleteLogin
    @ApplicationId UNIQUEIDENTIFIER,
    @ProviderSubject NVARCHAR(255),
    @ChallengeHash VARBINARY(32),
    @InvitationCodeHash VARBINARY(32)=NULL,
    @ReturnSessionData BIT=1,
    @CompanyId UNIQUEIDENTIFIER=NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF NULLIF(@ProviderSubject,N'''') IS NULL OR DATALENGTH(@ProviderSubject)>510 OR DATALENGTH(@ChallengeHash)<>32
        THROW 51430, N''SPEC003: credencial de vínculo inválida.'', 1;
    IF @InvitationCodeHash IS NOT NULL AND DATALENGTH(@InvitationCodeHash)<>32
        THROW 51431, N''SPEC003: código de invitación inválido.'', 1;

    DECLARE @Now DATETIME2(7)=SYSUTCDATETIME(), @UserId UNIQUEIDENTIFIER, @InvitationId UNIQUEIDENTIFIER;
    CREATE TABLE #FaroUser (UserId UNIQUEIDENTIFIER NOT NULL, UserName NVARCHAR(200) NOT NULL, Email NVARCHAR(512) NOT NULL, RoleName NVARCHAR(100) NULL);

    BEGIN TRY
        BEGIN TRANSACTION;
        UPDATE security.GoogleLoginChallenges WITH (UPDLOCK,ROWLOCK)
        SET ConsumedAt=@Now
        WHERE ChallengeHash=@ChallengeHash AND ApplicationId=@ApplicationId AND ConsumedAt IS NULL AND ExpiresAt>@Now;
        IF @@ROWCOUNT<>1
        BEGIN
            COMMIT TRANSACTION;
            RETURN;
        END;

        SELECT @UserId=UserId
        FROM security.UserExternalIdentities WITH (UPDLOCK,HOLDLOCK)
        WHERE Provider=N''Google'' AND ProviderSubject=@ProviderSubject;

        IF @UserId IS NULL AND @InvitationCodeHash IS NOT NULL
        BEGIN
            SELECT @InvitationId=InvitationId,@UserId=UserId
            FROM security.GoogleLoginInvitations WITH (UPDLOCK,HOLDLOCK)
            WHERE CodeHash=@InvitationCodeHash AND ApplicationId=@ApplicationId
              AND ConsumedAt IS NULL AND ExpiresAt>@Now;
        END;

        IF @UserId IS NULL
        BEGIN
            COMMIT TRANSACTION;
            RETURN;
        END;

        INSERT INTO #FaroUser (UserId,UserName,Email,RoleName)
            EXEC security.Auth_Google_GetEligibleSessionUser @UserId=@UserId,@ApplicationId=@ApplicationId,@CompanyId=@CompanyId;
        IF NOT EXISTS (SELECT 1 FROM #FaroUser)
        BEGIN
            COMMIT TRANSACTION;
            RETURN;
        END;

        IF @InvitationId IS NOT NULL
        BEGIN
            UPDATE security.GoogleLoginInvitations SET ConsumedAt=@Now
            WHERE InvitationId=@InvitationId AND ApplicationId=@ApplicationId AND ConsumedAt IS NULL AND ExpiresAt>@Now;
            IF @@ROWCOUNT<>1
                THROW 51432, N''SPEC003: no fue posible consumir la invitación.'', 1;
            INSERT INTO security.UserExternalIdentities (UserId,Provider,ProviderSubject,CreatedAt)
                VALUES (@UserId,N''Google'',@ProviderSubject,@Now);
        END;

        COMMIT TRANSACTION;
        IF @ReturnSessionData=1
            SELECT UserId,UserName,Email,RoleName FROM #FaroUser;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;';

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;
