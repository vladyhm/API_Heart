/* Creates the account used by POST /api/Auth/login with empty credentials.
   Change @ApplicationId when Auth:ApplicationId is different in the target environment. */
SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @ApplicationId UNIQUEIDENTIFIER = 'BF3272BB-B4FF-F011-8330-000D3A6CF769';
DECLARE @GuestUserName NVARCHAR(100) = N'guest';
DECLARE @GuestEmail NVARCHAR(256) = N'guest@tprefacciones.local';
DECLARE @GuestUserId UNIQUEIDENTIFIER;
DECLARE @GuestRoleId INT;

IF NOT EXISTS (SELECT 1 FROM [security].[Applications] WHERE Id = @ApplicationId AND IsActive = 1)
    THROW 50000, 'The configured application does not exist or is inactive.', 1;

IF NOT EXISTS (SELECT 1 FROM [security].[Roles] WHERE ApplicationId = @ApplicationId AND Name = N'GUEST')
    INSERT INTO [security].[Roles] (Name, Description, ApplicationId)
    VALUES (N'GUEST', N'Guest access limited to part search.', @ApplicationId);

SELECT @GuestRoleId = Id FROM [security].[Roles]
WHERE ApplicationId = @ApplicationId AND Name = N'GUEST';

SELECT @GuestUserId = Id FROM [security].[Users] WHERE UserName = @GuestUserName;

IF @GuestUserId IS NULL
BEGIN
    SET @GuestUserId = NEWID();
    INSERT INTO [security].[Users]
        (Id, UserName, Email, PasswordHash, PasswordSalt, IsActive, MustChangePass,
         CreatedAt, SalesActivationStatus, EmailActivated, IsBlocked, IsDeleted)
    VALUES
        (@GuestUserId, @GuestUserName, @GuestEmail, 0x00, 0x00, 1, 0,
         SYSUTCDATETIME(), 1, 1, 0, 0);
END;

IF NOT EXISTS (SELECT 1 FROM [security].[ApplicationUsers] WHERE ApplicationId = @ApplicationId AND UserId = @GuestUserId)
    INSERT INTO [security].[ApplicationUsers] (ApplicationId, UserId, IsActive, JoinedAt)
    VALUES (@ApplicationId, @GuestUserId, 1, SYSUTCDATETIME());
ELSE
    UPDATE [security].[ApplicationUsers] SET IsActive = 1
    WHERE ApplicationId = @ApplicationId AND UserId = @GuestUserId;

UPDATE [security].[Users]
SET IsActive = 1, SalesActivationStatus = 1, EmailActivated = 1, IsBlocked = 0, IsDeleted = 0
WHERE Id = @GuestUserId;

IF NOT EXISTS (SELECT 1 FROM [security].[UserRoles] WHERE ApplicationId = @ApplicationId AND UserId = @GuestUserId AND RoleId = @GuestRoleId)
    INSERT INTO [security].[UserRoles] (ApplicationId, UserId, RoleId, AssignedAt)
    VALUES (@ApplicationId, @GuestUserId, @GuestRoleId, SYSUTCDATETIME());

COMMIT TRANSACTION;
