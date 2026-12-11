:setvar Schema "dbo"
SELECT N'One ''quoted''
line -- inside' AS [a]]b]; -- keep this
GO 2 -- replay

/* outer /* inner */ stays */
SELECT "MiX""ed", 0xCAFE, 1.25e-3 FROM $(Schema).Logs;
