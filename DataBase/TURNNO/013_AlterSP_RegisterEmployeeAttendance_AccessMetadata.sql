/****** Object: StoredProcedure [TURNNO].[RegisterEmployeeAttendance] — SPEC 008 ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

CREATE OR ALTER PROCEDURE [TURNNO].[RegisterEmployeeAttendance]
    @EmployeeId BIGINT,
    @AttendanceAtUtc DATETIME2(7) = NULL,
    @DeviceId NVARCHAR(100) = NULL,
    @IdentificationConfidence DECIMAL(5,4) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;

    DECLARE @EffectiveAttendanceAtUtc DATETIME2(7) = COALESCE(@AttendanceAtUtc, SYSUTCDATETIME());
    DECLARE @EffectiveDeviceId NVARCHAR(100) = NULLIF(LTRIM(RTRIM(@DeviceId)), N'');
    DECLARE @DerivedAttendanceType NVARCHAR(10) = NULL;

    IF @IdentificationConfidence IS NOT NULL
       AND (@IdentificationConfidence < CONVERT(DECIMAL(5,4), 0)
            OR @IdentificationConfidence > CONVERT(DECIMAL(5,4), 1))
    BEGIN
        THROW 51014, 'IdentificationConfidence must be between zero and one.', 1;
    END

    IF (@EffectiveDeviceId IS NULL AND @IdentificationConfidence IS NOT NULL)
       OR (@EffectiveDeviceId IS NOT NULL AND @IdentificationConfidence IS NULL)
    BEGIN
        THROW 51013, 'Device metadata must be supplied together.', 1;
    END

    BEGIN TRANSACTION;

    IF NOT EXISTS
    (
        SELECT 1 FROM [TURNNO].[Employees] WITH (UPDLOCK, HOLDLOCK)
        WHERE [EmployeeId] = @EmployeeId AND [IsActive] = 1
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51010, 'EmployeeId does not exist or is inactive.', 1;
    END

    IF @EffectiveDeviceId IS NOT NULL
    BEGIN
        SELECT @DerivedAttendanceType = [DeviceAttendanceType]
        FROM [TURNNO].[KioskDevice] WITH (UPDLOCK, HOLDLOCK)
        WHERE [AndroidId] = @EffectiveDeviceId AND [Status] = N'ACTIVE';

        IF @DerivedAttendanceType IS NULL
        BEGIN
            ROLLBACK TRANSACTION;
            THROW 51012, 'Kiosk device does not exist or is not active.', 1;
        END

        UPDATE [TURNNO].[KioskDevice]
        SET [LastSeenAtUtc] = SYSUTCDATETIME()
        WHERE [AndroidId] = @EffectiveDeviceId;
    END

    IF EXISTS
    (
        SELECT 1 FROM [TURNNO].[EmployeeAttendance] WITH (UPDLOCK, HOLDLOCK)
        WHERE [EmployeeId] = @EmployeeId
          AND [AttendanceAtUtc] > DATEADD(MINUTE, -3, @EffectiveAttendanceAtUtc)
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51011, 'Employee attendance is within the cooldown period.', 1;
    END

    INSERT INTO [TURNNO].[EmployeeAttendance]
    (
        [EmployeeId], [AttendanceType], [AttendanceAtUtc], [CreatedAt], [DeviceId], [IdentificationConfidence]
    )
    VALUES
    (
        @EmployeeId, @DerivedAttendanceType, @EffectiveAttendanceAtUtc, SYSUTCDATETIME(),
        @EffectiveDeviceId, @IdentificationConfidence
    );

    DECLARE @AttendanceId BIGINT = CONVERT(BIGINT, SCOPE_IDENTITY());
    COMMIT TRANSACTION;

    SELECT [AttendanceId], [EmployeeId], [AttendanceType], [AttendanceAtUtc], [CreatedAt],
           [DeviceId], [IdentificationConfidence]
    FROM [TURNNO].[EmployeeAttendance]
    WHERE [AttendanceId] = @AttendanceId;
END
GO
