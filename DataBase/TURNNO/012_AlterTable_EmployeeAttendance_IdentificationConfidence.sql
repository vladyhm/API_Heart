/****** Object: EmployeeAttendance metadata — SPEC 008; requires 011 ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF COL_LENGTH(N'[TURNNO].[EmployeeAttendance]', N'IdentificationConfidence') IS NULL
BEGIN
    ALTER TABLE [TURNNO].[EmployeeAttendance]
        ADD [IdentificationConfidence] DECIMAL(5,4) NULL;
END
GO

IF NOT EXISTS
(
    SELECT 1 FROM sys.check_constraints
    WHERE [name] = N'CK_TURNNO_EmployeeAttendance_IdentificationConfidence'
      AND [parent_object_id] = OBJECT_ID(N'[TURNNO].[EmployeeAttendance]')
)
BEGIN
    ALTER TABLE [TURNNO].[EmployeeAttendance] WITH CHECK
        ADD CONSTRAINT [CK_TURNNO_EmployeeAttendance_IdentificationConfidence]
        CHECK ([IdentificationConfidence] IS NULL OR
               ([IdentificationConfidence] >= CONVERT(DECIMAL(5,4), 0)
                AND [IdentificationConfidence] <= CONVERT(DECIMAL(5,4), 1)));
END
GO

IF NOT EXISTS
(
    SELECT 1 FROM sys.foreign_keys
    WHERE [name] = N'FK_TURNNO_EmployeeAttendance_KioskDevice'
      AND [parent_object_id] = OBJECT_ID(N'[TURNNO].[EmployeeAttendance]')
)
BEGIN
    ALTER TABLE [TURNNO].[EmployeeAttendance] WITH CHECK
        ADD CONSTRAINT [FK_TURNNO_EmployeeAttendance_KioskDevice]
        FOREIGN KEY ([DeviceId]) REFERENCES [TURNNO].[KioskDevice]([AndroidId]);
END
GO
