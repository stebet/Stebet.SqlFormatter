DECLARE @mode CHAR(1)

-- Validate the requested mode
IF @mode NOT IN ('Y', 'N')
  OR @mode IS NULL
BEGIN
  INSERT INTO @Errors (MessageText, Severity, StateCode)
  SELECT 'The value for the mode parameter is not supported.', 16, 1
END
-- Report validation errors
DECLARE errors_cursor CURSOR fast_forward FOR
  SELECT MessageText, Severity, StateCode
    FROM @Errors
ORDER BY Id
