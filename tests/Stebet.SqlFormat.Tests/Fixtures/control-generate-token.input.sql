create function dbo.GenerateToken(@length INT) RETURNS varchar(50) as
begin
  declare @i int, @token varchar(50)
  set @i=0
  set @token='' while @i<@length
  begin
    declare @x int
    set @x=(select Value from dbo.Numbers) if (@x<=9)
    set @token=@token+char(48+@x) else
    set @token=@token+char(97+@x-10)
    set @i=@i+1
  end return @token
end
