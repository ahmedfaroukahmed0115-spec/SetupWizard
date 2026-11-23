-- Sample initialization SQL script executed by SetupWizard.
-- Placeholder tokens (TO_BE_REPLACED_DB, TO_BE_REPLACED_SERVER, TO_BE_REPLACED_PORT, etc.)
-- are replaced automatically before execution.

USE [TO_BE_REPLACED_DB];
GO

IF OBJECT_ID('dbo.SetupInstallHistory', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SetupInstallHistory (
        Id INT IDENTITY(1,1) PRIMARY KEY,
        InstalledAtUtc DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
        Notes NVARCHAR(256) NULL
    );
END
GO

INSERT INTO dbo.SetupInstallHistory (Notes)
VALUES (N'Initialized TO_BE_REPLACED_DB by SetupWizard');
GO
