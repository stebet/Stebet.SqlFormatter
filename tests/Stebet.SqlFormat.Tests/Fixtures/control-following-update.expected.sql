PRINT 'starting'

IF @done = 1 BEGIN PRINT 'already done' END

-- Flag the current record
UPDATE dbo.Records SET Completed = 1 WHERE Id = @RecordId

DECLARE @id INT
