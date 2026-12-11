DECLARE @amount DECIMAL(10, 2)
  = 1.50;

IF @amount > 0 BEGIN PRINT N'ok'; END;
SELECT CASE WHEN @amount BETWEEN 1 AND 2 THEN 'low' ELSE 'other' END;
