/****** Object:  StoredProcedure [TURNNO].[UpdateEnrollmentStatus] ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

CREATE OR ALTER PROCEDURE [TURNNO].[UpdateEnrollmentStatus]
    @EmployeeId BIGINT,
    @EnrollmentStatus NVARCHAR(20),
    @EnrollmentDate DATETIME2 = NULL
AS
BEGIN
    SET NOCOUNT ON;

    UPDATE [TURNNO].[EmployeeBiometrics]
    SET
        [EnrollmentStatus] = @EnrollmentStatus,
        [EnrollmentDate] = CASE
            WHEN @EnrollmentStatus = N'ENROLLED' THEN COALESCE(@EnrollmentDate, SYSUTCDATETIME())
            ELSE NULL
        END
    WHERE [EmployeeId] = @EmployeeId;

    IF @@ROWCOUNT = 0
    BEGIN
        THROW 51004, 'Employee biometric relation does not exist.', 1;
    END

    EXEC [TURNNO].[GetEmployeeBiometric] @EmployeeId = @EmployeeId;
END
GO
