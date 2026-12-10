select * from dbo.TableA A inner join dbo.TableB B on A.Id=B.Id inner join dbo.TableC C on B.Id=C.Id inner join dbo.TableD D on A.Id=D.Id;
