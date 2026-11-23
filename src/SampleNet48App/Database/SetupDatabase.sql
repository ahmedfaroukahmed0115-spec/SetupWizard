-- Optional manual database setup script for SampleNet48App
-- (The application also creates the database and table automatically on startup.)

IF DB_ID(N'SampleNet48Db') IS NULL
BEGIN
    CREATE DATABASE [SampleNet48Db];
END
GO

USE [SampleNet48Db];
GO

IF OBJECT_ID(N'dbo.Products', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Products
    (
        Id        INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        Name      NVARCHAR(100)     NOT NULL,
        Category  NVARCHAR(50)      NOT NULL,
        Price     DECIMAL(18, 2)    NOT NULL,
        CreatedAt DATETIME2         NOT NULL CONSTRAINT DF_Products_CreatedAt DEFAULT (SYSUTCDATETIME())
    );
END
GO
