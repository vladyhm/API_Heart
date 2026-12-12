SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

CREATE TABLE [REFA].[InventoryImports]
(
    [inventory_import_id] BIGINT IDENTITY(1,1) NOT NULL,
    [source_file] NVARCHAR(260) NOT NULL,
    [sheet_name] NVARCHAR(128) NOT NULL,
    [declared_total_records] INT NOT NULL,
    [received_total_records] INT NOT NULL,
    [requested_by_user_id] UNIQUEIDENTIFIER NOT NULL,
    [requested_by_email] NVARCHAR(320) NOT NULL,
    [payload_json] NVARCHAR(MAX) NOT NULL,
    [received_utc] DATETIME2(3) NOT NULL
        CONSTRAINT [DF_REFA_InventoryImports_received_utc] DEFAULT (SYSUTCDATETIME()),
    [processing_completed_utc] DATETIME2(3) NULL,
    [processing_status] VARCHAR(20) NOT NULL
        CONSTRAINT [DF_REFA_InventoryImports_processing_status] DEFAULT ('PENDING'),
    [error_message] NVARCHAR(2048) NULL,
    CONSTRAINT [PK_REFA_InventoryImports]
        PRIMARY KEY CLUSTERED ([inventory_import_id] ASC),
    CONSTRAINT [CK_REFA_InventoryImports_payload_json]
        CHECK (ISJSON([payload_json]) = 1),
    CONSTRAINT [CK_REFA_InventoryImports_processing_status]
        CHECK ([processing_status] IN ('PENDING', 'COMPLETED', 'FAILED'))
);
GO

CREATE NONCLUSTERED INDEX [IX_REFA_InventoryImports_requested_by_user_id_received_utc]
ON [REFA].[InventoryImports] ([requested_by_user_id], [received_utc] DESC);
GO
