declare @mode char(1)
-- Validate the requested mode
if @mode not in ('Y','N') or @mode is null
begin
  insert into @Errors (MessageText, Severity, StateCode)
  select 'The value for the mode parameter is not supported.', 16, 1
end
-- Report validation errors
declare errors_cursor cursor fast_forward for select MessageText, Severity, StateCode from @Errors order by Id
