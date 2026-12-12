/****** Object:  StoredProcedure [TURNNO].[UpsertEmployeeBiometric] ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

CREATE OR ALTER PROCEDURE [TURNNO].[UpsertEmployeeBiometric]
    @EmployeeId BIGINT,
    @AzurePersonId NVARCHAR(128) = NULL,
    @PersonGroupId NVARCHAR(128) = NULL,
    @EnrollmentStatus NVARCHAR(20),
    @EnrollmentDate DATETIME2 = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;

    BEGIN TRANSACTION;

    IF NOT EXISTS
    (
        SELECT 1
        FROM [TURNNO].[Employees]
        WHERE [EmployeeId] = @EmployeeId
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51003, 'EmployeeId does not exist.', 1;
    END

    UPDATE [TURNNO].[EmployeeBiometrics]
    SET
        [AzurePersonId] = COALESCE(@AzurePersonId, [AzurePersonId]),
        [PersonGroupId] = COALESCE(@PersonGroupId, [PersonGroupId]),
        [EnrollmentStatus] = @EnrollmentStatus,
        [EnrollmentDate] = @EnrollmentDate
    WHERE [EmployeeId] = @EmployeeId;

    IF @@ROWCOUNT = 0
    BEGIN
        INSERT INTO [TURNNO].[EmployeeBiometrics]
        (
            [EmployeeId],
            [AzurePersonId],
            [PersonGroupId],
            [EnrollmentStatus],
            [EnrollmentDate]
        )
        VALUES
        (
            @EmployeeId,
            @AzurePersonId,
            @PersonGroupId,
            @EnrollmentStatus,
            @EnrollmentDate
        );
    END

    COMMIT TRANSACTION;

    EXEC [TURNNO].[GetEmployeeBiometric] @EmployeeId = @EmployeeId;
END
GO
