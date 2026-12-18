-- V4 0215 (2026-12-18, Admin review, settings rows 27 / 31; the user: "Please follow the admin as set. When backend admin has set
-- remote, it will be remote only."): every level's surveillance round runs the Admin's surveillance Mode of assessment
-- (Administration -> Certification Levels), Bronze included: Onsite = the site assessor's onsite visit, Remote = the remote visit
-- only, certified after it (status 16, site certificate). No level-name exception. ZED_SURVEILLANCE only. Safe to re-run
-- (column and functions when missing / CREATE OR ALTER, the one-time stamp guarded by an extended property, edits by marker 'V4 0215').
--
--  1. dbo.MsmeCertifications.AssessmentFlow varchar(20) NULL (the column main has since 0117): the steps of THIS round, kept when
--     the Admin changes the mode later. 'Remote' / 'Onsite': a visit; 'Desktop': the old Bronze desktop steps (rounds before this).
--     Taken when the round is paid (SP_V4_SURVEILLANCE_PAID: the round's record is created by its payment), from the Admin's mode then.
--     NULL (a round written by a legacy path): the Admin's mode at the time it is read, i.e. a visit.
--  2. Once (extended property V4_0215_RoundFlows on the table): the rounds already there keep the steps they began with: Bronze and a
--     level surveilled at the desktop before (an added level assessed Desktop only) 'Desktop', every other round the Admin's mode now.
--     The Admin's stored modes (SectionTypes.SurveillanceMode) are not changed.
--  3. The procedures that routed by the name 'Bronze' go by the round: the round robin (SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED), the
--     agencies offered (SP_ASSESSMENT_AGENCIES_TO_ALLOT), the allotment lists (SP_ASSESSMENT_ALLOT_LIST), the monitoring list's
--     certified filters (SP_MONITORING_GET_LIST), the send back (SP_MONITORING_SEND_BACK_TO_ASSESSOR), the report data
--     (SP_REPORT_GET_DETAILS), the QR check's number (SP_VERIFY_QR_CODE), the NC step back
--     (SP_MOVING_ONE_STEP_BACK_OF_NC); SP_MONITORING_RA_FINAL_SUBMIT gets a Bronze branch (a
--     Bronze round certified after its visit was recorded as Gold: LastestCertification).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZED_SURVEILLANCE'
    THROW 50215, '0215_surveillance_round_mode runs on ZED_SURVEILLANCE only.', 1;
IF COL_LENGTH(N'dbo.SectionTypes', N'SurveillanceMode') IS NULL OR OBJECT_ID(N'dbo.FN_V4_LEVEL_MODE') IS NULL
    THROW 50215, 'Run 0066 and 0072 on ZED_SURVEILLANCE first.', 1;
GO
IF COL_LENGTH(N'dbo.MsmeCertifications', N'AssessmentFlow') IS NULL
    ALTER TABLE dbo.MsmeCertifications ADD AssessmentFlow varchar(20) NULL;
GO
-- The Admin's surveillance mode of a level now (main's levels table, where the Admin saves it): Onsite, else Remote.
CREATE OR ALTER FUNCTION dbo.FN_V4_SURVEILLANCE_MODE (@Code varchar(50))
RETURNS varchar(10)
AS
BEGIN
    RETURN CASE WHEN (SELECT TOP (1) LTRIM(RTRIM(SurveillanceMode)) FROM ZEDCS_V2_LIVE.dbo.SectionTypes
                      WHERE SectionType = LTRIM(RTRIM(@Code)) AND IsCertificationLevel = 1) = 'Onsite' THEN 'Onsite' ELSE 'Remote' END;
END
GO
-- 2. Once: the rounds already there keep their steps.
IF NOT EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND major_id = OBJECT_ID(N'dbo.MsmeCertifications') AND minor_id = 0
               AND name = N'V4_0215_RoundFlows')
BEGIN
    UPDATE dbo.MsmeCertifications
    SET AssessmentFlow = CASE WHEN LTRIM(RTRIM(Certification)) = 'Bronze' OR dbo.FN_V4_LEVEL_MODE(Certification) = 'Desktop' THEN 'Desktop'
                              ELSE dbo.FN_V4_SURVEILLANCE_MODE(Certification) END
    WHERE AssessmentFlow IS NULL AND Certification IS NOT NULL;
    PRINT CONCAT(DB_NAME(), N': ', @@ROWCOUNT, N' surveillance round(s) keep the steps they began with.');
    DECLARE @on nvarchar(30) = CONVERT(nvarchar(30), GETDATE(), 126);
    EXEC sys.sp_addextendedproperty @name = N'V4_0215_RoundFlows', @value = @on,
        @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'MsmeCertifications';
END
GO
-- ---------------------------------------------------------------------------------------------------------
-- The pattern-edit helper of 0086 / 0116 (temporary, dropped at the end): each text must be found as reviewed, else nothing changes.
-- ---------------------------------------------------------------------------------------------------------
IF OBJECT_ID('tempdb..#V4_EDITS') IS NOT NULL DROP TABLE #V4_EDITS;
CREATE TABLE #V4_EDITS (Obj nvarchar(300) NOT NULL, Seq int NOT NULL, Find nvarchar(max) NOT NULL, Replacement nvarchar(max) NOT NULL, Expect int NULL);
GO
IF OBJECT_ID('tempdb..#V4_EDIT_PROCEDURE') IS NOT NULL DROP PROCEDURE #V4_EDIT_PROCEDURE;
GO
CREATE PROCEDURE #V4_EDIT_PROCEDURE
    @Object nvarchar(300),
    @Marker nvarchar(400),
    @Optional bit = 0
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @id int = OBJECT_ID(@Object, 'P'), @msg nvarchar(2048);
    IF @id IS NULL
    BEGIN
        IF @Optional = 1 BEGIN PRINT CONCAT(DB_NAME(), N'.', @Object, N': not in this database, skipped.'); RETURN; END;
        SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': not found.');
        THROW 50040, @msg, 1;
    END
    DECLARE @def nvarchar(max) = OBJECT_DEFINITION(@id), @before nvarchar(max);
    IF CHARINDEX(@Marker, @def) > 0
    BEGIN
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': already edited.');
        RETURN;
    END

    DECLARE @seq int, @find nvarchar(max), @rep nvarchar(max), @expect int, @count int;
    SET @before = @def;
    DECLARE e CURSOR LOCAL FAST_FORWARD FOR SELECT Seq, Find, Replacement, Expect FROM #V4_EDITS WHERE Obj = @Object ORDER BY Seq;
    OPEN e;
    FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @count = (DATALENGTH(@def) - DATALENGTH(REPLACE(@def, @find, N''))) / DATALENGTH(@find);
        -- Expect -1 (2026-11-28): optional, for text an optional fix script adds (database\fixes, not run by the deploy).
        IF ISNULL(@expect, 0) <> -1 AND ((@expect IS NULL AND @count = 0) OR (@expect IS NOT NULL AND @count <> @expect))
        BEGIN
            SET @msg = CONCAT(DB_NAME(), N'.', @Object, N': replacement ', @seq, N' found ', @count, N' time(s), expected ',
                ISNULL(CAST(@expect AS nvarchar(10)), N'at least 1'), N'. The live definition differs from the reviewed one: nothing was changed.');
            THROW 50041, @msg, 1;
        END
        SET @def = REPLACE(@def, @find, @rep);
        FETCH NEXT FROM e INTO @seq, @find, @rep, @expect;
    END
    CLOSE e;
    DEALLOCATE e;
    IF @def = @before
    BEGIN
        -- Only optional replacements, none found: the procedure has nothing this migration changes.
        PRINT CONCAT(DB_NAME(), N'.', @Object, N': nothing to edit here (its optional text is not in this database), left as it is.');
        RETURN;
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
        THROW 50042, @msg, 1;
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
        THROW 50043, @msg, 1;
    END
    PRINT CONCAT(DB_NAME(), N'.', @Object, N': edited.');
END
GO
INSERT #V4_EDITS (Obj, Seq, Find, Replacement, Expect) VALUES
-- New rounds: the Admin's mode when paid.
(N'dbo.SP_V4_SURVEILLANCE_PAID', 1,
 N'DECLARE @Status int = (SELECT ISNULL(CertificationStatus, 1) FROM dbo.MsmeCertifications WHERE Id = @CertId);',
 N'DECLARE @Status int = (SELECT ISNULL(CertificationStatus, 1) FROM dbo.MsmeCertifications WHERE Id = @CertId);
    UPDATE dbo.MsmeCertifications SET AssessmentFlow = dbo.FN_V4_SURVEILLANCE_MODE(@Certification) /* V4 0215: the round keeps the Admin''s surveillance mode of its payment */
    WHERE Id = @CertId AND AssessmentFlow IS NULL;', 1),
-- The round robin: the Bronze agencies (AllowBronzeSurveillance, state, district) only for a round on the old Bronze desktop steps.
(N'dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED', 1,
 N'DECLARE @Excluded TABLE (UserId varchar(100) NOT NULL PRIMARY KEY);',
 N'/* V4 0215: by the round (its row once paid, else the Admin''s mode now: a visit), not by the name Bronze */
    DECLARE @RoundFlow varchar(20) = (SELECT TOP (1) AssessmentFlow FROM dbo.MsmeCertifications WHERE ZedId = @ZedId AND Certification = @Certification ORDER BY Id DESC);
    SET @Desktop = CASE WHEN ISNULL(@RoundFlow, '''') = ''Desktop'' THEN 1 ELSE 0 END;
    DECLARE @BronzeSteps bit = CASE WHEN @Certification = ''Bronze'' AND @Desktop = 1 THEN 1 ELSE 0 END;
    DECLARE @Excluded TABLE (UserId varchar(100) NOT NULL PRIMARY KEY);', 1),
(N'dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED', 2,
 N'(@Certification = ''Bronze'' AND U.AllowBronzeSurveillance = 1', N'(@BronzeSteps = 1 AND U.AllowBronzeSurveillance = 1', 1),
(N'dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED', 3,
 N'OR (@Certification <> ''Bronze''', N'OR (@BronzeSteps = 0', 1),
(N'dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED', 4,
 N'IF @Certification = ''Bronze'' AND EXISTS (SELECT 1 FROM @C WHERE InDistrict = 1)', N'IF @BronzeSteps = 1 AND EXISTS (SELECT 1 FROM @C WHERE InDistrict = 1)', 1),
-- The agencies offered to the Master Admin.
(N'dbo.SP_ASSESSMENT_AGENCIES_TO_ALLOT', 1,
 N'IF @Certification=''Bronze''',
 N'IF @Certification=''Bronze'' AND ISNULL((SELECT TOP 1 AssessmentFlow FROM MsmeCertifications WHERE ZedId=@ZedId ORDER BY Id DESC), '''') = ''Desktop'' /* V4 0215 */', 1),
-- The allotment lists: the desktop list has the desktop rounds only, the site list every visit round (Bronze too).
(N'dbo.SP_ASSESSMENT_ALLOT_LIST', 1,
 N'AND ((CertificationStatus in (8) AND Certification!=''Bronze'') OR  (CertificationStatus in (1) AND Certification=''Bronze''))',
 N'AND ((CertificationStatus in (8) AND NOT (ISNULL(P.AssessmentFlow, '''') = ''Desktop'')) OR (CertificationStatus in (1) AND ISNULL(P.AssessmentFlow, '''') = ''Desktop'')) /* V4 0215 */', 1),
(N'dbo.SP_ASSESSMENT_ALLOT_LIST', 2,
 N'CertificationBodyUserId=@UserId AND Certification!=''Bronze''', N'CertificationBodyUserId=@UserId AND NOT (ISNULL(P.AssessmentFlow, '''') = ''Desktop'') /* V4 0215 */', 1),
(N'dbo.SP_ASSESSMENT_ALLOT_LIST', 3,
 N'and CertificationStatus<2', N'and CertificationStatus<2 AND ISNULL(P.AssessmentFlow, '''') = ''Desktop'' /* V4 0215 */', 1),
-- The monitoring list's certified rounds: 6 for a desktop round, 16 after a visit.
(N'dbo.SP_MONITORING_GET_LIST', 1,
 N'((P.Certification=''Bronze'' and CertificationStatus=6) OR ( P.Certification!=''Bronze'' and CertificationStatus=16))',
 N'((ISNULL(P.AssessmentFlow, '''') = ''Desktop'' and CertificationStatus=6) OR (NOT (ISNULL(P.AssessmentFlow, '''') = ''Desktop'') and CertificationStatus=16)) /* V4 0215 */', 2),
(N'dbo.SP_MONITORING_GET_LIST', 2,
 N'((P.Certification=''Bronze'' and CertificationStatus IN (5,6)) OR ( P.Certification!=''Bronze'' and CertificationStatus IN (15,16)))',
 N'((ISNULL(P.AssessmentFlow, '''') = ''Desktop'' and CertificationStatus IN (5,6)) OR (NOT (ISNULL(P.AssessmentFlow, '''') = ''Desktop'') and CertificationStatus IN (15,16))) /* V4 0215 */', 1),
-- The send back: into the desktop track (3 / 4) for a desktop round, the visit track (13 / 14) for a visit round.
(N'dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR', 1,
 N'when (NcCount=0 and Certification=''Bronze'') then 3 when (NcCount>0 and Certification=''Bronze'') then 4',
 N'when (NcCount=0 and ISNULL(AssessmentFlow, '''') = ''Desktop'') then 3 when (NcCount>0 and ISNULL(AssessmentFlow, '''') = ''Desktop'') then 4 /* V4 0215 */', 1),
-- A visit round (Bronze too), or a site level as before: 0174's text is kept as it is, as its re-run reads it as "already in place".
(N'dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR', 2,
 N'Certification in (''Silver'',''Gold'') OR dbo.FN_V4_LEVEL_MODE(Certification) = ''Site''',
 N'ISNULL(AssessmentFlow, '''') <> ''Desktop'' OR (Certification in (''Silver'',''Gold'') OR dbo.FN_V4_LEVEL_MODE(Certification) = ''Site'')', 2),
(N'dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR', 3,
 N'((Certification=''Bronze'' and CertificationStatus=7) OR (Certification!=''Bronze'' and CertificationStatus=17))',
 N'((ISNULL(AssessmentFlow, '''') = ''Desktop'' and CertificationStatus=7) OR (ISNULL(AssessmentFlow, '''') <> ''Desktop'' and CertificationStatus=17))', 1),
(N'dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR', 4,
 N'IF @CertificationType=''Bronze''',
 N'IF ISNULL((SELECT TOP 1 AssessmentFlow FROM MsmeCertifications WHERE ZedId=@ZedId AND Certification=@CertificationType ORDER BY Id DESC), '''') = ''Desktop''', 2),
-- The report data: the Bronze desktop sets only for a desktop round.
(N'dbo.SP_REPORT_GET_DETAILS', 1,
 N'IF @Certification=''Bronze''',
 N'IF @Certification=''Bronze'' AND ISNULL((SELECT TOP 1 AssessmentFlow FROM MsmeCertifications WHERE ZedId=@ZedId AND Certification=@Certification ORDER BY Id DESC), '''') = ''Desktop'' /* V4 0215 */', 6),
-- The QR check: the number of the round's own route.
(N'dbo.SP_VERIFY_QR_CODE', 1,
 N'case when @CertificationType=''Bronze'' then DaCertificateNo else SaCertificateNo end as CertificateNo',
 N'case when @CertificationType=''Bronze'' and ISNULL(SaCertificateNo, '''') = '''' then DaCertificateNo else SaCertificateNo end /* V4 0215 */ as CertificateNo', 1),
-- The agency's final submit after a visit: a Bronze round is Bronze, not Gold.
(N'dbo.SP_MONITORING_RA_FINAL_SUBMIT', 1,
 N'ELSE IF dbo.FN_V4_LEVEL_MODE(@CertificationType) IS NOT NULL   -- V4: ZED-X and every V4 level, a separate track',
 N'ELSE IF @CertificationType=''Bronze'' /* V4 0215: a Bronze round certified after its visit */
		BEGIN
			Update MsmeCertifications set QrCodeSeqNo=@QrCodeSeqNo where ZedId=@ZedId and Certification=@CertificationType
			UPDATE MsmeBasicInformation SET LastestCertification=''Bronze'' WHERE ZedId=@ZedId
		END
		ELSE IF dbo.FN_V4_LEVEL_MODE(@CertificationType) IS NOT NULL   -- V4: ZED-X and every V4 level, a separate track', 1),
-- The NC step back on the monitoring page: to the desktop statuses (3) for a desktop round, else to the visit's (13).
(N'dbo.SP_MOVING_ONE_STEP_BACK_OF_NC', 1,
 N'IF @CertificationType=''Bronze''',
 N'IF ISNULL((SELECT TOP 1 AssessmentFlow FROM MsmeCertifications WHERE ZedId=@ZedId AND Certification=@CertificationType ORDER BY Id DESC), '''') = ''Desktop'' /* V4 0215 */', 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_SURVEILLANCE_PAID', @Marker = N'V4 0215';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED', @Marker = N'V4 0215';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_AGENCIES_TO_ALLOT', @Marker = N'V4 0215';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_ASSESSMENT_ALLOT_LIST', @Marker = N'V4 0215';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_GET_LIST', @Marker = N'V4 0215';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR', @Marker = N'V4 0215';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_REPORT_GET_DETAILS', @Marker = N'V4 0215';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_VERIFY_QR_CODE', @Marker = N'V4 0215';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MONITORING_RA_FINAL_SUBMIT', @Marker = N'V4 0215';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MOVING_ONE_STEP_BACK_OF_NC', @Marker = N'V4 0215';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
PRINT CONCAT(DB_NAME(), N': 0215 surveillance rounds follow the Admin''s surveillance mode.');
GO
