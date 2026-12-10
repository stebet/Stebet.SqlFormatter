declare @amount decimal(10,2)=1.50;
if @amount>0 begin print N'ok'; end;
select case when @amount between 1 and 2 then 'low' else 'other' end;
