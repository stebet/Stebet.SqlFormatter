BEGIN TRY
  EXECUTE @runner @stmt = @command,
    @params = N'@ItemId int, @Count bigint OUTPUT, @Changed bigint OUTPUT',
    @ItemId = @id,
    @Count = @count OUTPUT,
    @Changed = @changed OUTPUT

  IF @count IS NULL
    SET @count = 0

  IF @changed IS NULL
    SET @changed = 0
END TRY
