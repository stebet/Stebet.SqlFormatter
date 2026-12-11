print 'starting'
if @done = 1 begin print 'already done' end
-- Flag the current record
update dbo.Records set Completed = 1 where Id = @RecordId
declare @id int
