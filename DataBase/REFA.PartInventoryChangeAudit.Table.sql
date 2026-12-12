SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

CREATE TABLE [REFA].[PartInventoryChangeAudit]
(
    [part_inventory_change_audit_id] BIGINT IDENTITY(1,1) NOT NULL,
    [inventory_import_id] BIGINT NOT NULL,
    [refa_part_id] INT NOT NULL,
    [changed_utc] DATETIME2(3) NOT NULL
        CONSTRAINT [DF_REFA_PartInventoryChangeAudit_changed_utc] DEFAULT (SYSUTCDATETIME()),
    [field_name] VARCHAR(50) NOT NULL,
    [previous_value] DECIMAL(18,2) NOT NULL,
    [new_value] DECIMAL(18,2) NOT NULL,
    CONSTRAINT [PK_REFA_PartInventoryChangeAudit]
        PRIMARY KEY CLUSTERED ([part_inventory_change_audit_id] ASC),
    CONSTRAINT [FK_REFA_PartInventoryChangeAudit_InventoryImports]
        FOREIGN KEY ([inventory_import_id])
        REFERENCES [REFA].[InventoryImports] ([inventory_import_id]),
    CONSTRAINT [CK_REFA_PartInventoryChangeAudit_field_name]
        CHECK ([field_name] IN ('stock_qty', 'price'))
);
GO

CREATE NONCLUSTERED INDEX [IX_REFA_PartInventoryChangeAudit_inventory_import_id]
ON [REFA].[PartInventoryChangeAudit] ([inventory_import_id], [refa_part_id]);
GO
