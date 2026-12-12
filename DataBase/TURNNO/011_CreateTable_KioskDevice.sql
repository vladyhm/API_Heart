/****** Object: Table [TURNNO].[KioskDevice] — SPEC 008 ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF OBJECT_ID(N'[TURNNO].[KioskDevice]', N'U') IS NULL
BEGIN
    CREATE TABLE [TURNNO].[KioskDevice]
    (
        [KioskDeviceId] BIGINT IDENTITY(1,1) NOT NULL,
        [AndroidId] NVARCHAR(100) NOT NULL,
        [DeviceKeyId] NVARCHAR(128) NOT NULL,
        [PublicKey] VARBINARY(512) NOT NULL,
        [KeyFingerprint] CHAR(64) NOT NULL,
        [DisplayName] NVARCHAR(120) NOT NULL,
        [DeviceAttendanceType] NVARCHAR(10) NOT NULL,
        [Status] NVARCHAR(10) NOT NULL,
        [RegisteredAtUtc] DATETIME2(7) NOT NULL
            CONSTRAINT [DF_TURNNO_KioskDevice_RegisteredAtUtc] DEFAULT (SYSUTCDATETIME()),
        [RegisteredBySubject] NVARCHAR(200) NULL,
        [LastSeenAtUtc] DATETIME2(7) NULL,
        [RevokedAtUtc] DATETIME2(7) NULL,
        CONSTRAINT [PK_TURNNO_KioskDevice] PRIMARY KEY CLUSTERED ([KioskDeviceId]),
        CONSTRAINT [UQ_TURNNO_KioskDevice_AndroidId] UNIQUE ([AndroidId]),
        CONSTRAINT [UQ_TURNNO_KioskDevice_DeviceKeyId] UNIQUE ([DeviceKeyId]),
        CONSTRAINT [CK_TURNNO_KioskDevice_AndroidId]
            CHECK (LEN([AndroidId]) = 16 AND [AndroidId] NOT LIKE '%[^0-9A-Fa-f]%'),
        CONSTRAINT [CK_TURNNO_KioskDevice_KeyFingerprint]
            CHECK ([KeyFingerprint] NOT LIKE '%[^0-9A-Fa-f]%'),
        CONSTRAINT [CK_TURNNO_KioskDevice_AttendanceType]
            CHECK ([DeviceAttendanceType] IN (N'ENTRY', N'EXIT')),
        CONSTRAINT [CK_TURNNO_KioskDevice_Status]
            CHECK ([Status] IN (N'ACTIVE', N'DISABLED', N'REVOKED')),
        CONSTRAINT [CK_TURNNO_KioskDevice_Revocation]
            CHECK (([Status] = N'REVOKED' AND [RevokedAtUtc] IS NOT NULL) OR
                   ([Status] <> N'REVOKED' AND [RevokedAtUtc] IS NULL))
    );
END
GO
