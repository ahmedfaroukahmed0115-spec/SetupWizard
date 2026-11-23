-- Optional manual setup script (the service also auto-creates this when AutoCreateDatabase=true)
IF DB_ID(N'SampleWindowsServiceDb') IS NULL
BEGIN
    CREATE DATABASE [SampleWindowsServiceDb];
END
GO

USE [SampleWindowsServiceDb];
GO

IF OBJECT_ID(N'dbo.ServiceLogs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ServiceLogs
    (
        Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        LoggedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_ServiceLogs_LoggedAtUtc DEFAULT SYSUTCDATETIME(),
        Level NVARCHAR(20) NOT NULL,
        MachineName NVARCHAR(128) NOT NULL,
        Message NVARCHAR(MAX) NOT NULL
    );
END
GO
