begin try
execute @runner @stmt = @command, @params = N'@ItemId int, @Count bigint OUTPUT, @Changed bigint OUTPUT', @ItemId = @id, @Count = @count OUTPUT, @Changed = @changed OUTPUT
if @count is null set @count = 0
if @changed is null set @changed = 0
end try
