-- Synthetic sales data for the sales tools (ADR-0007, design 2026-12-18). Idempotent: safe to run on every seed.
IF OBJECT_ID(N'dbo.Customers') IS NULL
    CREATE TABLE dbo.Customers (
        Id   int           NOT NULL PRIMARY KEY,
        Name nvarchar(200) NOT NULL
    );

IF OBJECT_ID(N'dbo.SalesOrders') IS NULL
BEGIN
    CREATE TABLE dbo.SalesOrders (
        Id          int           NOT NULL IDENTITY(1,1) PRIMARY KEY,
        OrderDate   date          NOT NULL,
        Region      varchar(8)    NOT NULL,
        CustomerId  int           NOT NULL REFERENCES dbo.Customers (Id),
        ServiceLine varchar(32)   NOT NULL,
        Amount      decimal(12,2) NOT NULL
    );
    CREATE INDEX IX_SalesOrders_OrderDate ON dbo.SalesOrders (OrderDate) INCLUDE (Region, CustomerId, ServiceLine, Amount);
END
