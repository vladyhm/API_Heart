/****** Object:  StoredProcedure [TURNNO].[GetEmployeeBiometric] ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

CREATE OR ALTER PROCEDURE [TURNNO].[GetEmployeeBiometric]
    @EmployeeId BIGINT
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        E.[EmployeeId],
        B.[AzurePersonId],
        B.[PersonGroupId],
        B.[EnrollmentStatus],
        B.[EnrollmentDate]
    FROM [TURNNO].[Employees] AS E
    LEFT JOIN [TURNNO].[EmployeeBiometrics] AS B
        ON B.[EmployeeId] = E.[EmployeeId]
    WHERE E.[EmployeeId] = @EmployeeId;
END
GO
