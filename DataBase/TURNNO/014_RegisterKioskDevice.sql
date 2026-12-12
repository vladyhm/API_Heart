/****** Provisioning manual de kiosko — SPEC 008; requires 011 ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

CREATE OR ALTER PROCEDURE [TURNNO].[RegisterKioskDevice]
    @AndroidId NVARCHAR(100),
    @DeviceKeyId NVARCHAR(128),
    @PublicKey VARBINARY(512),
    @DisplayName NVARCHAR(120),
    @DeviceAttendanceType NVARCHAR(10),
    @RegisteredBySubject NVARCHAR(200) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @CanonicalAndroidId NVARCHAR(100) = LOWER(LTRIM(RTRIM(@AndroidId)));
    DECLARE @CanonicalDeviceKeyId NVARCHAR(128) = LTRIM(RTRIM(@DeviceKeyId));
    DECLARE @CanonicalDisplayName NVARCHAR(120) = LTRIM(RTRIM(@DisplayName));
    DECLARE @CanonicalAttendanceType NVARCHAR(10) = UPPER(LTRIM(RTRIM(@DeviceAttendanceType)));
    DECLARE @KeyFingerprint CHAR(64) = CONVERT(CHAR(64), HASHBYTES('SHA2_256', @PublicKey), 2);

    IF LEN(@CanonicalAndroidId) <> 16 OR @CanonicalAndroidId LIKE '%[^0-9a-f]%'
       OR @CanonicalDeviceKeyId = N'' OR @CanonicalDisplayName = N''
       OR @PublicKey IS NULL OR DATALENGTH(@PublicKey) = 0
       OR @CanonicalAttendanceType NOT IN (N'ENTRY', N'EXIT')
    BEGIN
        THROW 51015, 'Kiosk device registration arguments are invalid.', 1;
    END

    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM [TURNNO].[KioskDevice] WITH (UPDLOCK, HOLDLOCK)
               WHERE [AndroidId] = @CanonicalAndroidId OR [DeviceKeyId] = @CanonicalDeviceKeyId)
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51016, 'AndroidId or DeviceKeyId is already registered.', 1;
    END

    INSERT INTO [TURNNO].[KioskDevice]
    (
        [AndroidId], [DeviceKeyId], [PublicKey], [KeyFingerprint], [DisplayName],
        [DeviceAttendanceType], [Status], [RegisteredAtUtc], [RegisteredBySubject]
    )
    VALUES
    (
        @CanonicalAndroidId, @CanonicalDeviceKeyId, @PublicKey, @KeyFingerprint, @CanonicalDisplayName,
        @CanonicalAttendanceType, N'ACTIVE', SYSUTCDATETIME(), NULLIF(LTRIM(RTRIM(@RegisteredBySubject)), N'')
    );
    COMMIT TRANSACTION;

    SELECT [KioskDeviceId], [AndroidId], [DeviceKeyId], [KeyFingerprint], [DisplayName],
           [DeviceAttendanceType], [Status], [RegisteredAtUtc]
    FROM [TURNNO].[KioskDevice]
    WHERE [AndroidId] = @CanonicalAndroidId;
END
GO

CREATE OR ALTER PROCEDURE [TURNNO].[GetActiveKioskDeviceByKeyId]
    @DeviceKeyId NVARCHAR(128)
AS
BEGIN
    SET NOCOUNT ON;

    SELECT [KioskDeviceId], [AndroidId], [DeviceKeyId], [PublicKey], [KeyFingerprint],
           [DisplayName], [DeviceAttendanceType], [Status], [RegisteredAtUtc],
           [LastSeenAtUtc], [RevokedAtUtc]
    FROM [TURNNO].[KioskDevice]
    WHERE [DeviceKeyId] = NULLIF(LTRIM(RTRIM(@DeviceKeyId)), N'')
      AND [Status] = N'ACTIVE';
END
GO
