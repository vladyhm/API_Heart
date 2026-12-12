SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

CREATE OR ALTER PROCEDURE [REFA].[UpdateInventoryFromJson]
(
    @payload_json NVARCHAR(MAX),
    @requested_by_user_id UNIQUEIDENTIFIER,
    @requested_by_email NVARCHAR(320)
)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF ISJSON(@payload_json) <> 1
        THROW 50001, 'payload_json must contain valid JSON.', 1;

    DECLARE @source_file NVARCHAR(260) = JSON_VALUE(@payload_json, '$.sourceFile');
    DECLARE @sheet_name NVARCHAR(128) = JSON_VALUE(@payload_json, '$.sheet');
    DECLARE @declared_total_records INT = TRY_CONVERT(INT, JSON_VALUE(@payload_json, '$.totalRecords'));
    DECLARE @received_total_records INT =
    (
        SELECT COUNT(*)
        FROM OPENJSON(@payload_json, '$.items')
    );
    DECLARE @inventory_import_id BIGINT;

    INSERT INTO [REFA].[InventoryImports]
    (
        [source_file],
        [sheet_name],
        [declared_total_records],
        [received_total_records],
        [requested_by_user_id],
        [requested_by_email],
        [payload_json]
    )
    VALUES
    (
        @source_file,
        @sheet_name,
        @declared_total_records,
        @received_total_records,
        @requested_by_user_id,
        @requested_by_email,
        @payload_json
    );

    SET @inventory_import_id = SCOPE_IDENTITY();

    BEGIN TRY
        BEGIN TRANSACTION;

        DECLARE @items TABLE
        (
            [source_row] INT NOT NULL,
            [part_number] NVARCHAR(100) NULL,
            [stock_qty] INT NULL,
            [price] DECIMAL(18,2) NULL,
            PRIMARY KEY ([source_row])
        );

        INSERT INTO @items ([source_row], [part_number], [stock_qty], [price])
        SELECT
            TRY_CONVERT(INT, J.[key]) + 1,
            LTRIM(RTRIM(I.[part_number])),
            I.[stock_qty],
            I.[price]
        FROM OPENJSON(@payload_json, '$.items') J
        CROSS APPLY OPENJSON(J.[value])
        WITH
        (
            [part_number] NVARCHAR(100) '$.CLAVE2',
            [stock_qty] INT '$.EXISTENCIA',
            [price] DECIMAL(18,2) '$.PRECIOP'
        ) I;

        IF EXISTS
        (
            SELECT 1
            FROM @items
            WHERE NULLIF([part_number], N'') IS NULL
               OR [stock_qty] IS NULL
               OR [price] IS NULL
        )
            THROW 50001, 'Every item must contain valid CLAVE2, EXISTENCIA and PRECIOP values.', 1;

        IF EXISTS
        (
            SELECT [part_number]
            FROM @items
            GROUP BY [part_number]
            HAVING COUNT(*) > 1
        )
            THROW 50001, 'The request contains duplicate CLAVE2 values.', 1;

        DECLARE @matched TABLE
        (
            [source_row] INT NOT NULL,
            [refa_part_id] INT NOT NULL,
            [previous_stock_qty] INT NOT NULL,
            [new_stock_qty] INT NOT NULL,
            [previous_price] DECIMAL(18,2) NOT NULL,
            [new_price] DECIMAL(18,2) NOT NULL,
            [stock_changed] BIT NOT NULL,
            [price_changed] BIT NOT NULL,
            PRIMARY KEY ([refa_part_id])
        );

        INSERT INTO @matched
        (
            [source_row], [refa_part_id],
            [previous_stock_qty], [new_stock_qty],
            [previous_price], [new_price],
            [stock_changed], [price_changed]
        )
        SELECT
            I.[source_row],
            P.[refa_part_id],
            P.[stock_qty],
            I.[stock_qty],
            P.[price],
            I.[price],
            IIF(P.[stock_qty] <> I.[stock_qty], 1, 0),
            IIF(P.[price] <> I.[price], 1, 0)
        FROM @items I
        INNER JOIN [REFA].[Parts] P WITH (UPDLOCK, HOLDLOCK)
            ON P.[part_number] = I.[part_number];

        INSERT INTO [REFA].[PartInventoryChangeAudit]
        (
            [inventory_import_id], [refa_part_id], [changed_utc],
            [field_name], [previous_value], [new_value]
        )
        SELECT
            @inventory_import_id,
            M.[refa_part_id],
            SYSUTCDATETIME(),
            V.[field_name],
            V.[previous_value],
            V.[new_value]
        FROM @matched M
        CROSS APPLY
        (
            SELECT
                'stock_qty',
                CONVERT(DECIMAL(18,2), M.[previous_stock_qty]),
                CONVERT(DECIMAL(18,2), M.[new_stock_qty])
            WHERE M.[stock_changed] = 1
            UNION ALL
            SELECT
                'price',
                M.[previous_price],
                M.[new_price]
            WHERE M.[price_changed] = 1
        ) V ([field_name], [previous_value], [new_value]);

        UPDATE P
           SET P.[stock_qty] = M.[new_stock_qty],
               P.[price] = M.[new_price],
               P.[last_updated] = SYSUTCDATETIME()
        FROM [REFA].[Parts] P
        INNER JOIN @matched M
            ON M.[refa_part_id] = P.[refa_part_id]
        WHERE M.[stock_changed] = 1
           OR M.[price_changed] = 1;

        UPDATE [REFA].[InventoryImports]
           SET [processing_status] = 'COMPLETED',
               [processing_completed_utc] = SYSUTCDATETIME(),
               [error_message] = NULL
         WHERE [inventory_import_id] = @inventory_import_id;

        COMMIT TRANSACTION;

        SELECT
            @inventory_import_id AS [InventoryImportId],
            @received_total_records AS [ReceivedItems],
            (SELECT COUNT(*) FROM @items I WHERE EXISTS
                (SELECT 1 FROM @matched M WHERE M.[source_row] = I.[source_row])) AS [MatchedItems],
            (SELECT COUNT(*) FROM @items I WHERE NOT EXISTS
                (SELECT 1 FROM @matched M WHERE M.[source_row] = I.[source_row])) AS [UnmatchedItems],
            (SELECT COUNT(*) FROM @matched) AS [MatchedParts],
            (SELECT COUNT(*) FROM @matched WHERE [stock_changed] = 1 OR [price_changed] = 1) AS [UpdatedParts],
            (SELECT COUNT(*) FROM [REFA].[PartInventoryChangeAudit]
              WHERE [inventory_import_id] = @inventory_import_id) AS [ChangedFields];

        SELECT
            M.[refa_part_id] AS [PartId],
            I.[part_number] AS [Clave2],
            M.[previous_price] AS [PreviousPrice],
            M.[new_price] AS [NewPrice]
        FROM @matched M
        INNER JOIN @items I
            ON I.[source_row] = M.[source_row]
        ORDER BY I.[source_row];

        SELECT I.[part_number] AS [Clave2]
        FROM @items I
        WHERE NOT EXISTS
        (
            SELECT 1
            FROM @matched M
            WHERE M.[source_row] = I.[source_row]
        )
        ORDER BY I.[source_row];
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;

        UPDATE [REFA].[InventoryImports]
           SET [processing_status] = 'FAILED',
               [processing_completed_utc] = SYSUTCDATETIME(),
               [error_message] = LEFT(ERROR_MESSAGE(), 2048)
         WHERE [inventory_import_id] = @inventory_import_id;

        THROW;
    END CATCH
END;
GO
