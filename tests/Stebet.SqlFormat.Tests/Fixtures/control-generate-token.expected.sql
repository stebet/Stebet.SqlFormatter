CREATE FUNCTION dbo.GenerateToken(@length INT) RETURNS VARCHAR(50) AS
BEGIN
  DECLARE @i INT, @token VARCHAR(50)

  SET @i = 0
  SET @token = ''

  WHILE @i < @length
  BEGIN
    DECLARE @x INT

    SET @x = (SELECT Value FROM dbo.Numbers)

    IF (@x <= 9)
      SET @token = @token + CHAR(48 + @x)
    ELSE
      SET @token = @token + CHAR(97 + @x - 10)

    SET @i = @i + 1
  END

  RETURN @token
END
