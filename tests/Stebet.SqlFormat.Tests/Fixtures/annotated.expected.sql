SELECT a,                -- key
       AccountReference, -- display name
       Region
  FROM dbo.Customers
 WHERE Active = 1;
