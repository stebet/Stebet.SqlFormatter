select s.Region,sum(s.Amount) as Revenue from dbo.Sales as s left join dbo.Shops as p on p.Id=s.ShopId where p.Active=1 group by s.Region order by Revenue desc;
