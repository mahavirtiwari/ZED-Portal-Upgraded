-- V4 0193 (2026-12-17, handholding end-to-end test of a Silver case, M1 -> M3; the user: "go ahead" with the fixes). Runs on
-- ZED_CONSULTANT. SP_SA_APP_CHECK_STATUS tells the ZED Consultant app (and the server's own checks of the lead's closing meeting
-- and the co-consultant's Final Submission) whether every requirement of a milestone was synced. Two faults:
--   1. At milestones 2 and 3 it counted every requirement of the plan (MsmeRequirements NcCount 1) without its progress review
--      date (ProgressReviewDate / ProgressReviewDate2). The app does not ask the requirements done before (consultant app
--      checkpoints.ts dropCarried, server HandholdingCheckpoints.RequirementCarried): at review 1 one whose every checkpoint was
--      answered Yes at the baseline; at review 2 also one whose checkpoints were Yes at the baseline or review 1, or whose
--      proposed activity was completed (Yes) at review 1. Those never get a date, so the lead's closing meeting (M2, M3) and the
--      co-consultant's Final Submission (M3) were refused "All Parameters not synced yet". They are left out now.
--   2. MsmeCertifications.CoAssessorId can name several co-consultants ("HCC1,ZEDCC4631"); "S.AssessorId = @CoAssessor" then
--      matched no section and the co-consultants' sections were never checked. The list is read now. A co-consultant asking
--      (its Final Submission, CheckParameterSyncStatus) is checked on its own sections; anyone else (the lead's closing meeting)
--      on every co-consultant's sections.
-- The result set is unchanged (same columns, same order).
--   3. SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT (the web final submit of milestone 1) refused a consultant whose requirements
--      answered Yes had no Technology Intervention item, Handholding Action Plan item, estimated time or rationale. The user
--      (2026-12-17): the action plan is mandatory for every requirement answered Partial or No, and the technology intervention,
--      its rationale and the estimated days follow the same rule; a Yes requirement needs none of them (as the Baseline
--      Diagnostic gaps already were). Edited by pattern on the live definition (#V4_EDIT_PROCEDURE, as 0187).
-- Safe to re-run (CREATE OR ALTER; markers "V4 0193" and "V4 0193 HAP").
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZED_CONSULTANT')
    THROW 50193, '0193 runs on ZED_CONSULTANT.', 1;
GO
CREATE OR ALTER PROCEDURE [dbo].[SP_SA_APP_CHECK_STATUS]
(
	@ZedId varchar(50) = NULL,
	@Certification varchar(50) = NULL,
	@AssessorId varchar(50) = NULL
)
AS
BEGIN
	-- V4 0193: requirements done before are not counted at milestones 2 and 3; CoAssessorId read as a comma list.
	SET NOCOUNT ON;

	DECLARE @LeadAssessor varchar(50) = NULL,
			@CoAssessor   varchar(1000) = NULL,
			@True bit = 1,
			@False bit = 0,
			@NcCount int = NULL

	SELECT @NcCount = ISNULL(MAX(NcCount), 0) FROM MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification

	SELECT @LeadAssessor = SiteAssessorId, @CoAssessor = CoAssessorId
	FROM MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification AND NcCount = @NcCount

	DECLARE @CoList varchar(1100) = ',' + REPLACE(ISNULL(@CoAssessor, ''), ' ', '') + ',',
			@Me varchar(50) = LTRIM(RTRIM(ISNULL(@AssessorId, '')))
	DECLARE @MeIsCo bit = CASE WHEN @Me <> '' AND CHARINDEX(',' + @Me + ',', @CoList) > 0 THEN 1 ELSE 0 END

	-- The plan's requirements a progress review does not ask (HandholdingCheckpoints.RequirementCarried). The answers are on
	-- the plan's checkpoint rows (MsmeOptions of round 1, else the first copy, as CheckpointAnswers.Rows reads them).
	DECLARE @Carried TABLE (Sc varchar(50) NOT NULL, Rc varchar(50) NOT NULL)
	IF @NcCount IN (2, 3)
	BEGIN
		;WITH O AS (
			SELECT LTRIM(RTRIM(SectionCode)) AS Sc, LTRIM(RTRIM(RequirementCode)) AS Rc, ISNULL(NcCount, 0) AS Nc,
				   LTRIM(RTRIM(ISNULL(HhAnswer, ''))) AS Baseline, LTRIM(RTRIM(ISNULL(HhReview1, ''))) AS Review1
			FROM dbo.MsmeOptions WHERE ZedId = @ZedId AND SectionType = @Certification
		), P AS (
			SELECT O.* FROM O
			WHERE O.Nc = 1 OR (O.Nc = 0 AND NOT EXISTS (SELECT 1 FROM O y WHERE y.Sc = O.Sc AND y.Rc = O.Rc AND y.Nc = 1))
		)
		INSERT INTO @Carried (Sc, Rc)
		SELECT P.Sc, P.Rc FROM P GROUP BY P.Sc, P.Rc
		HAVING SUM(CASE WHEN P.Baseline = 'Yes' OR (@NcCount = 3 AND P.Review1 = 'Yes') THEN 0 ELSE 1 END) = 0

		IF @NcCount = 3
			INSERT INTO @Carried (Sc, Rc)
			SELECT LTRIM(RTRIM(SectionCode)), LTRIM(RTRIM(RequirementCode)) FROM dbo.MsmeRequirements
			WHERE ZedId = @ZedId AND SectionType = @Certification AND NcCount = 1
			  AND LTRIM(RTRIM(ISNULL(IsProposedActivityCompleted, ''))) = 'Yes'
	END

	-- The sections' requirements still to be synced in this milestone, by the section's consultant.
	DECLARE @Pending TABLE (AssessorId varchar(100) NULL)
	INSERT INTO @Pending (AssessorId)
	SELECT LTRIM(RTRIM(S.AssessorId))
	FROM MsmeSections S
	INNER JOIN MsmeRequirements R ON (S.SectionCode = R.SectionCode AND S.SectionType = R.SectionType AND S.ZedId = R.ZedId AND S.NcCount = @NcCount AND R.NcCount = 1)
	WHERE S.ZedId = @ZedId AND S.SectionType = @Certification AND S.NcCount = @NcCount
	  AND ((@NcCount = 1 AND R.BaselineDate IS NULL) OR (@NcCount = 2 AND R.ProgressReviewDate IS NULL) OR (@NcCount = 3 AND R.ProgressReviewDate2 IS NULL))
	  AND NOT EXISTS (SELECT 1 FROM @Carried C WHERE C.Sc = LTRIM(RTRIM(R.SectionCode)) AND C.Rc = LTRIM(RTRIM(R.RequirementCode)))

	SELECT
		1 SaStatus,
		CASE WHEN
		(select count(*) from Meetings where zedid=@ZedId and certificationtype=@Certification and AssessorId=@LeadAssessor and MeetingType='Open Meeting' and NcCount=@NcCount)>0 THEN @True ELSE @False end as OpenMeetingSubmitted,

		CASE WHEN NOT EXISTS (SELECT 1 FROM @Pending WHERE AssessorId = @LeadAssessor) THEN @True ELSE @False END AS AllParametersSyncedByLead,

		CASE WHEN NOT EXISTS (SELECT 1 FROM @Pending P WHERE
			(@MeIsCo = 1 AND P.AssessorId = @Me) OR (@MeIsCo = 0 AND CHARINDEX(',' + P.AssessorId + ',', @CoList) > 0)) THEN @True ELSE @False END AS AllParametersSyncedByCo,

		CASE
		WHEN NULLIF(LTRIM(RTRIM(@CoAssessor)), '') IS NULL THEN @True
		WHEN
		(select count(*) from MsmeSections S
		inner join AllotedCoAssessors A on (S.AssessorId=A.CoAssessorId and S.NcCount=A.NcCount and S.ZedId=A.ZedId and s.SectionType=a.Certification)
		left join Meetings M on (M.AssessorId=S.AssessorId and M.ZedId=S.ZedId and M.NcCount=S.NcCount and M.CertificationType=S.SectionType)
		where S.ZedId=@ZedId and S.SectionType=@Certification and M.AssessorId is null AND S.NcCount=@NcCount)=0 THEN @True ELSE @False end as FinalSubmissionDone,

		CASE WHEN
		(select count(*) from Meetings where zedid=@ZedId and certificationtype=@Certification and NcCount=@NcCount and AssessorId=@LeadAssessor and MeetingType='Close Meeting')>0 THEN @True ELSE @False end as ClosingMeetingSubmitted,

		CASE WHEN
		(SELECT count(*) FROM MsmeCertifications WHERE ZedId=@ZedId and Certification=@Certification and NcCount=@NcCount and SiteAssessorId=@AssessorId)>0 THEN @True ELSE @False end as LeadAssessor
END
GO

IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
CREATE TABLE #V4_EDITS (Obj nvarchar(300) NOT NULL, Seq int NOT NULL, Find nvarchar(max) NOT NULL, Replacement nvarchar(max) NOT NULL, Expect int NULL);
GO
IF OBJECT_ID('tempdb..#V4_EDIT_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_EDIT_PROCEDURE;
GO
CREATE PROCEDURE #V4_EDIT_PROCEDURE
    @Object nvarchar(300),
    @Marker nvarchar(400)
AS
-- Expect -1: optional (the first version's text or the original's, whichever this database has); at least one change is required.
BEGIN
    SET NOCOUNT ON;
    DECLARE @id int = OBJECT_ID(@Object, 'P'), @msg nvarchar(2048);
    IF @id IS NULL
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': not found.');
        THROW 50180, @msg, 1;
    END
    DECLARE @def nvarchar(max) = OBJECT_DEFINITION(@id);
    IF CHARINDEX(@Marker, @def) > 0
    BEGIN
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': already edited.');
        RETURN;
    END

    DECLARE @seq int, @find nvarchar(max), @rep nvarchar(max), @expect int, @count int;
    DECLARE e CURSOR LOCAL FAST_FORWARD FOR SELECT Seq, Find, Replacement, Expect FROM #V4_EDITS WHERE Obj = @Object ORDER BY Seq;
    OPEN e;
    FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @count = (DATALENGTH(@def) - DATALENGTH(REPLACE(@def, @find, N''))) / DATALENGTH(@find);
        IF @expect <> -1 AND @count <> @expect
        BEGIN
            SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': replacement ', @seq, N' found ', @count, N' time(s), expected ', @expect,
                N'. The live definition differs from the reviewed one: nothing was changed.');
            THROW 50181, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = OBJECT_DEFINITION(@id)
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': none of the reviewed text was found. The live definition differs: nothing was changed.');
        THROW 50184, @msg, 1;
    END

    -- CREATE -> ALTER: the first word outside comments.
    DECLARE @i int = 1, @j int, @len int = LEN(@def + N'x') - 1;
    WHILE @i <= @len
    BEGIN
        IF SUBSTRING(@def, @i, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @i += 1;
        ELSE IF SUBSTRING(@def, @i, 2) = N'--'
        BEGIN
            SET @j = CHARINDEX(NCHAR(10), @def, @i);
            SET @i = CASE WHEN @j = 0 THEN @len + 1 ELSE @j + 1 END;
        END
        ELSE IF SUBSTRING(@def, @i, 2) = N'/*'
        BEGIN
            SET @j = CHARINDEX(N'*/', @def, @i + 2);
            SET @i = CASE WHEN @j = 0 THEN @len + 1 ELSE @j + 2 END;
        END
        ELSE BREAK;
    END
    IF UPPER(SUBSTRING(@def, @i, 6)) <> N'CREATE'
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': the definition does not start with CREATE.');
        THROW 50182, @msg, 1;
    END
    SET @def = STUFF(@def, @i, 6, N'ALTER');
    -- typed as CREATE OR ALTER: ALTER OR ALTER -> ALTER
    SET @j = @i + 5;
    WHILE SUBSTRING(@def, @j, 1) IN (N' ', NCHAR(9), NCHAR(10), NCHAR(13)) SET @j += 1;
    IF UPPER(SUBSTRING(@def, @j, 3)) IN (N'OR ', N'OR' + NCHAR(9), N'OR' + NCHAR(10), N'OR' + NCHAR(13))
    BEGIN
        DECLARE @k int = CHARINDEX(N'ALTER', @def, @j);
        SET @def = STUFF(@def, @j, @k + 5 - @j, N'');
    END

    DECLARE @sql nvarchar(400) = CONCAT(N'SET ANSI_NULLS ', CASE WHEN OBJECTPROPERTY(@id, 'ExecIsAnsiNullsOn') = 1 THEN N'ON' ELSE N'OFF' END,
        N'; SET QUOTED_IDENTIFIER ', CASE WHEN OBJECTPROPERTY(@id, 'ExecIsQuotedIdentOn') = 1 THEN N'ON' ELSE N'OFF' END, N'; EXEC sys.sp_executesql @d;');
    EXEC sys.sp_executesql @sql, N'@d nvarchar(max)', @d = @def;
    IF CHARINDEX(@Marker, OBJECT_DEFINITION(@id)) = 0
    BEGIN
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': the procedure was not altered as expected.');
        THROW 50183, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO

INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
-- Technology Intervention items and Handholding Action Plan items: Partial / No requirements only.
(N'dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT', 1,
 N'B.RequirementId is null and S.AssessorId=@UserId',
 N'B.RequirementId is null and R.SaConformance in (''Partial'',''No'') /* V4 0193 HAP */ and S.AssessorId=@UserId',
 2),
-- Estimated time and the rationale for technology intervention: Partial / No requirements only.
(N'dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT', 2,
 N'(EstimatedTimeInDays='''' OR EstimatedTimeInDays IS NULL) and S.AssessorId=@UserId',
 N'(EstimatedTimeInDays='''' OR EstimatedTimeInDays IS NULL) and R.SaConformance in (''Partial'',''No'') /* V4 0193 HAP */ and S.AssessorId=@UserId',
 1),
(N'dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT', 3,
 N'(Intervention='''' OR Intervention IS NULL) and S.AssessorId=@UserId',
 N'(Intervention='''' OR Intervention IS NULL) and R.SaConformance in (''Partial'',''No'') /* V4 0193 HAP */ and S.AssessorId=@UserId',
 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT', @Marker = N'V4 0193 HAP';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
