  SELECT s.Region, SUM(s.Amount) AS Revenue
    FROM dbo.Sales AS s
      LEFT JOIN dbo.Shops AS p ON p.Id = s.ShopId
   WHERE p.Active = 1
GROUP BY s.Region
ORDER BY Revenue DESC;
