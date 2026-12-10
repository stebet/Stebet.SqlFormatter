WITH
  totals AS
  (
    SELECT ShopId, SUM(Amount) AS Total FROM dbo.Orders GROUP BY ShopId
  ),
  eligible AS
  (
    SELECT Id FROM dbo.Shops WHERE Active = 1
  )
SELECT t.Total
  FROM totals t
    JOIN eligible e ON e.Id = t.ShopId;
