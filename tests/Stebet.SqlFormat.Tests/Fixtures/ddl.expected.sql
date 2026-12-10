CREATE TABLE dbo.OrderArchive
(
  Id                BIGINT         NOT NULL,
  CustomerReference NVARCHAR(100)  NOT NULL,
  TransactionDate   DATETIME2(7)   NOT NULL,
  ArchiveRegion     SMALLINT       NOT NULL,
  OriginalAmount    DECIMAL(18, 4) NULL,
  CONSTRAINT PK_OrderArchive PRIMARY KEY (
    Id,
    ArchiveRegion
  )
);
