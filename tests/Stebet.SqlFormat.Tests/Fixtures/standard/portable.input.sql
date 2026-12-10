select "Display Name"||'!' from People where Active=true order by "Display Name" fetch first 2 rows only;
select extract(year from date '2026-01-01'),current_timestamp from Events;
create table Flags (id integer,active boolean);
