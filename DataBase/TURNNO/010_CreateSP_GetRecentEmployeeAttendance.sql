/****** Object: StoredProcedure [TURNNO].[GetRecentEmployeeAttendance] ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

CREATE OR ALTER PROCEDURE [TURNNO].[GetRecentEmployeeAttendance]
    @EmployeeId BIGINT,
    @ReferenceAtUtc DATETIME2(7) = NULL
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @EffectiveReferenceAtUtc DATETIME2(7) = COALESCE(@ReferenceAtUtc, SYSUTCDATETIME());

    SELECT TOP (1)
        [AttendanceId],
        [EmployeeId],
        [AttendanceType],
        [AttendanceAtUtc],
        [CreatedAt],
        [DeviceId],
        CONVERT(BIT, CASE
            WHEN [AttendanceAtUtc] > DATEADD(MINUTE, -3, @EffectiveReferenceAtUtc) THEN 1
            ELSE 0
        END) AS [IsWithinCooldown]
    FROM [TURNNO].[EmployeeAttendance]
    WHERE [EmployeeId] = @EmployeeId
    ORDER BY [AttendanceAtUtc] DESC, [AttendanceId] DESC;
END
GO
