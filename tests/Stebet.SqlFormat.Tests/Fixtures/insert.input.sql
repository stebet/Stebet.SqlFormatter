insert into dbo.Payments (AccountId,Amount) values(42,12.50);
update dbo.Payments set Amount=Amount+10 where AccountId in (1,2,3);
