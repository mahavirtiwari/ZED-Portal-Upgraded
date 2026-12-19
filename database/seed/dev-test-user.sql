-- LOCAL DEVELOPMENT ONLY. Creates an MSME login for testing the new portal against the
-- empty schema built by setup.ps1. Never run this against production.
-- 2026-12-19 (security audit L-21): refuses a database that holds real accounts (more than 50 users, or any unit), and the
-- password is generated here and printed once (no password in the repository). A login made before keeps its password.
USE [ZEDCS_V2_LIVE];
SET NOCOUNT ON;
IF NOT EXISTS (SELECT 1 FROM Users WHERE UserId = 'ZEDMSMEDEV001')
   AND ((SELECT COUNT(*) FROM Users) > 50 OR EXISTS (SELECT 1 FROM Msme WHERE ZedId <> 'ZEDMSMEDEV001'))
    THROW 50999, 'dev-test-user.sql: this ZEDCS_V2_LIVE holds real accounts or units. It is for an empty local database (setup.ps1) only.', 1;

IF NOT EXISTS (SELECT 1 FROM Users WHERE UserId = 'ZEDMSMEDEV001')
BEGIN
    DECLARE @Password varchar(20) = 'Dev#' + LEFT(CONVERT(varchar(36), NEWID()), 8) + 'a1';
    INSERT INTO Users (UserId, Password, UserName, RoleId, IsActive, Email, MobileNo, StateCode, DistrictCode, CreatedBy, CreatedDate)
    VALUES ('ZEDMSMEDEV001', @Password, 'DEV TEST ENTERPRISE', 5, 1, 'dev.test@example.test', '9999999999', '9', '160', 'seed', GETDATE());
    PRINT 'Created ZEDMSMEDEV001 with password ' + @Password + ' (local database only; shown once).';
END
ELSE PRINT 'ZEDMSMEDEV001 exists already: its password is unchanged.';

-- Enterprise rows for the test user, so the mobile app login (SP_APP_MSME_CHECK_LOGIN) works too.
IF NOT EXISTS (SELECT 1 FROM Msme WHERE ZedId = 'ZEDMSMEDEV001')
    INSERT INTO Msme (ZedId, PUnitName, PledgeEmailId, RegistrationFrom, StateId, CreatedDate)
    VALUES ('ZEDMSMEDEV001', 'DEV TEST UNIT', 'dev.test@example.test', 'Portal', 9, GETDATE());
IF NOT EXISTS (SELECT 1 FROM MsmeBasicInformation WHERE ZedId = 'ZEDMSMEDEV001')
    INSERT INTO MsmeBasicInformation (ZedId, EnterpriseName, OwnerName, EnterpriseType, MobileNo, EmailId)
    VALUES ('ZEDMSMEDEV001', 'DEV TEST ENTERPRISE', 'Dev Tester', 'Micro', '9999999999', 'dev.test@example.test');
