with recursive seq(n) as (values (1) union all select n+1 from seq where n<3) select n from seq;
select "Code" from Sales natural left join Offices order by "Code" offset ? rows;
