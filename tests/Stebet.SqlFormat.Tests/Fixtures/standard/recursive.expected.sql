WITH RECURSIVE
  seq(n) AS
  (
    VALUES (1) UNION ALL SELECT n + 1 FROM seq WHERE n < 3
  )
SELECT n
  FROM seq;
  SELECT "Code"
    FROM Sales
      NATURAL LEFT JOIN Offices
ORDER BY "Code"
  OFFSET ? ROWS;
