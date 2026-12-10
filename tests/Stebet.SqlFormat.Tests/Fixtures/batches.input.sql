:setvar Schema "dbo"
select N'One ''quoted''
line -- inside' as [a]]b]; -- keep this

go 2 -- replay

/* outer /* inner */ stays */
select "MiX""ed",0xCAFE,1.25e-3 from $(Schema).Logs;
