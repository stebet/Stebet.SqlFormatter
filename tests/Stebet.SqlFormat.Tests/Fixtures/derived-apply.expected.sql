SELECT DISTINCT candidate.ModuleName AS LegacyEmailConsumer
  FROM (
    SELECT DISTINCT QUOTENAME(OBJECT_SCHEMA_NAME(referencing_id)) + '.' + QUOTENAME(OBJECT_NAME(referencing_id)) AS ModuleName
      FROM sys.sql_expression_dependencies
     WHERE referenced_id = OBJECT_ID(N'dbo.DomainNotificationUser')
  ) AS candidate
    CROSS APPLY sys.dm_sql_referenced_entities(candidate.ModuleName, 'OBJECT') AS dep
 WHERE dep.referenced_id = OBJECT_ID(N'dbo.DomainNotificationUser')
       AND candidate.ModuleName NOT IN (N'[dbo].[UpsertDomainNotificationUser]', N'[dbo].[UpdateDomainNotificationUserEmailAddress]', N'[dbo].[ResolveHibpUserEmailChange]')
       AND (dep.referenced_minor_name = N'Email' OR dep.is_select_all = 1);
