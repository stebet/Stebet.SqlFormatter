SELECT *
  FROM dbo.TableA A
    INNER JOIN dbo.TableB B ON B.Id = A.Id
      INNER JOIN dbo.TableC C ON C.Id = B.Id
    INNER JOIN dbo.TableD D ON D.Id = A.Id;
