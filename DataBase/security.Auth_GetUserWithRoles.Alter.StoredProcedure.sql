/****** Object:  StoredProcedure [security].[Auth_GetUserWithRoles] ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE OR ALTER PROCEDURE [security].[Auth_GetUserWithRoles]
    @UserName NVARCHAR(100),
    @ApplicationId UNIQUEIDENTIFIER
AS
BEGIN
    SET NOCOUNT ON;

    ;WITH UserData AS (
        SELECT
            u.Id,
            u.UserName,
            u.Email,
            u.PasswordHash,
            u.PasswordSalt,
            u.IsActive,
            u.SalesActivationStatus,
            u.EmailActivated,
            u.IsBlocked,
            u.IsDeleted,
            u.MustChangePass,
            u.CreatedAt,
            u.LastLoginAt
        FROM [security].[Users] u
        INNER JOIN [security].[ApplicationUsers] au
            ON au.UserId = u.Id
            AND au.ApplicationId = @ApplicationId
            AND au.IsActive = 1
        WHERE u.UserName = @UserName
    )
    SELECT
        ud.Id,
        ud.UserName,
        ud.Email,
        ud.PasswordHash,
        ud.PasswordSalt,
        ud.IsActive,
        ud.SalesActivationStatus,
        ud.EmailActivated,
        ud.IsBlocked,
        ud.IsDeleted,
        ud.MustChangePass,
        ud.CreatedAt,
        ud.LastLoginAt,
        r.Name AS RoleName
    FROM UserData ud
    LEFT JOIN [security].[UserRoles] ur
        ON ur.UserId = ud.Id AND ur.ApplicationId = @ApplicationId
    LEFT JOIN [security].[Roles] r
        ON r.Id = ur.RoleId AND r.ApplicationId = @ApplicationId;
END;
GO
