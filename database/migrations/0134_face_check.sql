-- V4 0134 (2026-12-04, the user: a server-side face check of the punch-in / punch-out selfie in the ZED SA and ZED Consultant apps).
-- Run on all three databases (ZEDCS_V2_LIVE, ZED_CONSULTANT, ZED_SURVEILLANCE). Additive and safe to re-run.
--
-- Columns on legacy tables only (no V4 side table):
--
-- dbo.Users (every database; the assessors' copy in ZED_SURVEILLANCE gets main's values when main's photo is saved):
--   FacePhotoPath    the registered photo: the uploaded file under the portal's storage (FacePhotos/{Main|Consultancy}/{UserId}.jpg),
--                    or the training portal's address (https://training.zed.org.in/professional...) when that photo was taken
--   FaceFeature      its face feature (OpenCV SFace, 128 float32 = 512 bytes), computed on upload; NULL = no usable face
--   FacePhotoSource  'Upload' (Admin / agency / consultant organisation on the portal) or 'Training' (fetched once at a punch)
--   FacePhotoDate    when it was saved
--
-- dbo.ZedDailyAttendance (ZEDCS_V2_LIVE, ZED_SURVEILLANCE: the ZED SA app) and dbo.ConsultantDailyAttendance (ZED_CONSULTANT:
-- the ZED Consultant app, the TU verifier), each punch:
--   FaceStatus    Match, Mismatch, NoFace, MultipleFaces, NoReference or Error (engine failure); NULL = punched before 0134
--   FaceScore     cosine similarity of the selfie and the registered photo (-1..1), when both had a face
--   FaceAttempts  selfies checked in the app before this punch (the Admin allows 1..5, default 3); 0 = not checked in the
--                 app (sent offline, or an older app), checked when it arrived
-- Written by Zed.Main.MobileApi (SA/SubmitAttendance, Consultancy SA/SubmitAttendance) after SP_APP_SA_INSERT_DAILY_ATTENDANCE
-- (the procedures are not changed). The punch is never refused for its face: a mismatch after the last retake is stored for review.
--
-- Checked on a migrated copy (2026-12-04): no trigger on these tables, and no procedure inserts into them with SELECT * or
-- without a column list.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF OBJECT_ID('dbo.Users', 'U') IS NOT NULL
BEGIN
    IF COL_LENGTH('dbo.Users', 'FacePhotoPath') IS NULL ALTER TABLE dbo.Users ADD FacePhotoPath varchar(500) NULL;
    IF COL_LENGTH('dbo.Users', 'FaceFeature') IS NULL ALTER TABLE dbo.Users ADD FaceFeature varbinary(1024) NULL;
    IF COL_LENGTH('dbo.Users', 'FacePhotoSource') IS NULL ALTER TABLE dbo.Users ADD FacePhotoSource varchar(20) NULL;
    IF COL_LENGTH('dbo.Users', 'FacePhotoDate') IS NULL ALTER TABLE dbo.Users ADD FacePhotoDate datetime NULL;
END
GO
IF OBJECT_ID('dbo.ZedDailyAttendance', 'U') IS NOT NULL
BEGIN
    IF COL_LENGTH('dbo.ZedDailyAttendance', 'FaceStatus') IS NULL ALTER TABLE dbo.ZedDailyAttendance ADD FaceStatus varchar(20) NULL;
    IF COL_LENGTH('dbo.ZedDailyAttendance', 'FaceScore') IS NULL ALTER TABLE dbo.ZedDailyAttendance ADD FaceScore decimal(6, 4) NULL;
    IF COL_LENGTH('dbo.ZedDailyAttendance', 'FaceAttempts') IS NULL ALTER TABLE dbo.ZedDailyAttendance ADD FaceAttempts int NULL;
END
GO
IF OBJECT_ID('dbo.ConsultantDailyAttendance', 'U') IS NOT NULL
BEGIN
    IF COL_LENGTH('dbo.ConsultantDailyAttendance', 'FaceStatus') IS NULL ALTER TABLE dbo.ConsultantDailyAttendance ADD FaceStatus varchar(20) NULL;
    IF COL_LENGTH('dbo.ConsultantDailyAttendance', 'FaceScore') IS NULL ALTER TABLE dbo.ConsultantDailyAttendance ADD FaceScore decimal(6, 4) NULL;
    IF COL_LENGTH('dbo.ConsultantDailyAttendance', 'FaceAttempts') IS NULL ALTER TABLE dbo.ConsultantDailyAttendance ADD FaceAttempts int NULL;
END
GO
