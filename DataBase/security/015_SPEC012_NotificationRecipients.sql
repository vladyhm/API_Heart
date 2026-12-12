SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE OR ALTER PROCEDURE security.KioskAdministration_GetNotificationRecipients
 @ApplicationId uniqueidentifier
AS
BEGIN
 SET NOCOUNT ON;
 SELECT DISTINCT u.Id AS UserId,d.Id AS DeviceRegistrationId,d.PushToken
 FROM security.Users u
 JOIN security.ApplicationUsers au ON au.UserId=u.Id AND au.ApplicationId=@ApplicationId AND au.IsActive=1
 JOIN security.Applications a ON a.Id=au.ApplicationId AND a.Code=N'TURNNO' AND a.IsActive=1
 JOIN security.UserRoles ur ON ur.UserId=u.Id AND ur.ApplicationId=a.Id
 JOIN security.Roles r ON r.Id=ur.RoleId AND r.ApplicationId=a.Id AND r.Name COLLATE Latin1_General_100_BIN2=N'SysAdmin'
 JOIN security.DeviceRegistrations d ON d.UserId=u.Id AND d.IsActive=1 AND LOWER(d.Platform)=N'fcm' AND LEN(TRIM(d.PushToken))>0
 WHERE u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0;
END;
GO
