INSERT INTO dbo.Payments (AccountId, Amount) VALUES (42, 12.50);

UPDATE dbo.Payments SET Amount = Amount + 10 WHERE AccountId IN (1, 2, 3);
