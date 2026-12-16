-- V4 0185 (2026-12-16, the user: "From the live database schema, In main system (certification) what validations are missing in
-- main (ZEDV4)? ... suggest how to incorporate now", then "Yes, start ... for main"). Runs on ZEDCS_V2_LIVE after 0184. Edits five
-- procedures that the old portal (schema of 15-12-2026) changed after our legacy export and that V4 never changed, so they get
-- live's rule here; safe to re-run (an edited procedure is left as it is: marker "V4 0185").
--   SP_MESE_UPDATE_PAN                       (V4: GSTIN / consultancy payment pages) the PAN is changed only when the stored PAN is
--                                            the old one or empty, and the new one differs; the same in the consultancy and
--                                            surveillance copies of the unit.
--   SP_FINANCIAL_ASSISTANCE_FINAL_AUBMIT     (V4: Technology Upgradation pages) a rejected claim re-opens the old Financial Assistance
--   SP_NEFT_UPDATE_TRANSACTION_STATUS        option (Msme.FinancialAssistanceStatus = 1), and so does a NEFT payout, only when the
--                                            unit has no claim in progress at any level and none (not rejected) at its current
--                                            certified level (before: always / never). The user, 2026-12-16: a unit is blocked from
--                                            a new claim while another level's claim is open (V4's schemes already refuse it:
--                                            ApplicantState "progress" / "legacyInProgress").
--   SP_JOB_FOR_UPDATE_LATEST_CERTIFICATION   (job LatestCertificationUpdate, off) also raises the consultancy copy's latest
--                                            certification, never lowers it, and only when no handholding of the unit is running.
--   SP_GET_RE_GENERATE_CERTIFICATE_LIST      the unit's own certificate rows only: live replaced the 13-character pattern with
--                                            LEN(ZedId) IN (13, 14), which would drop every V4 ZED ID (ZEDM000001 / ZEDS000001,
--                                            10-11 characters, 0051); V4 takes the rule's intent instead: no "_" (not the
--                                            _R_ / _S_ / _D_ rows of re-certification, surveillance or deletion).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF NOT (DB_NAME() LIKE N'%ZEDCS_V2_LIVE')
    THROW 50185, '0185 runs on ZEDCS_V2_LIVE.', 1;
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
(N'dbo.SP_MESE_UPDATE_PAN', 1,
 N'WHERE ZedId=@ZedId and PanNo=@PanNo)',
 N'WHERE ZedId=@ZedId and (PanNo=@PanNo OR PanNo is null))   -- V4 0185 PAN: the stored PAN is the old one or empty (live)',
 1),
(N'dbo.SP_MESE_UPDATE_PAN', 2,
 N'and PanNo=@PanNo AND PanNo <> @UpdatedPanNo',
 N'and (PanNo is null OR (PanNo=@PanNo AND PanNo <> @UpdatedPanNo))',
 3),

(N'dbo.SP_FINANCIAL_ASSISTANCE_FINAL_AUBMIT', 1,
 N'UPDATE Msme set FinancialAssistanceStatus=1 where ZedId=@ZedId',
 N'-- V4 0185 open claim: re-open the old option only when no claim is in progress at any level and none (not rejected) at the
			-- current certified level (live)
			UPDATE M SET FinancialAssistanceStatus = 1
			FROM Msme M
			CROSS APPLY (SELECT CASE
				WHEN EXISTS (SELECT 1 FROM MsmeCertifications C WHERE C.ZedId=M.ZedId AND C.Certification=''Gold''   AND C.CertificationStatus=16) THEN ''Gold''
				WHEN EXISTS (SELECT 1 FROM MsmeCertifications C WHERE C.ZedId=M.ZedId AND C.Certification=''Silver'' AND C.CertificationStatus=16) THEN ''Silver''
				WHEN EXISTS (SELECT 1 FROM MsmeCertifications C WHERE C.ZedId=M.ZedId AND C.Certification=''Bronze'' AND C.CertificationStatus=6)  THEN ''Bronze'' END AS CurLevel) L
			WHERE M.ZedId = @ZedId
			  AND L.CurLevel IS NOT NULL
			  AND NOT EXISTS (SELECT 1 FROM FinancialAssistance F WHERE F.ZedId=M.ZedId AND F.CertificationType=L.CurLevel AND ISNULL(F.VerificationStatus,0)<>5)
			  AND NOT EXISTS (SELECT 1 FROM FinancialAssistance F WHERE F.ZedId=M.ZedId AND ISNULL(F.VerificationStatus,0) NOT IN (5,6))',
 1),

(N'dbo.SP_NEFT_UPDATE_TRANSACTION_STATUS', 1,
 N'update FinancialAssistance set VerificationStatus=6 where ZedId=@ZedId and Id=@TransactionId',
 N'update FinancialAssistance set VerificationStatus=6 where ZedId=@ZedId and Id=@TransactionId

		-- V4 0185 open claim: re-open the old option only when no claim is in progress at any level and none (not rejected) at
		-- the current certified level (live)
		UPDATE M SET FinancialAssistanceStatus = 1
		FROM Msme M
		CROSS APPLY (SELECT CASE
			WHEN EXISTS (SELECT 1 FROM MsmeCertifications C WHERE C.ZedId=M.ZedId AND C.Certification=''Gold''   AND C.CertificationStatus=16) THEN ''Gold''
			WHEN EXISTS (SELECT 1 FROM MsmeCertifications C WHERE C.ZedId=M.ZedId AND C.Certification=''Silver'' AND C.CertificationStatus=16) THEN ''Silver''
			WHEN EXISTS (SELECT 1 FROM MsmeCertifications C WHERE C.ZedId=M.ZedId AND C.Certification=''Bronze'' AND C.CertificationStatus=6)  THEN ''Bronze'' END AS CurLevel) L
		WHERE M.ZedId = @ZedId
		  AND L.CurLevel IS NOT NULL
		  AND NOT EXISTS (SELECT 1 FROM FinancialAssistance F WHERE F.ZedId=M.ZedId AND F.CertificationType=L.CurLevel AND ISNULL(F.VerificationStatus,0)<>5)
		  AND NOT EXISTS (SELECT 1 FROM FinancialAssistance F WHERE F.ZedId=M.ZedId AND ISNULL(F.VerificationStatus,0) NOT IN (5,6));',
 1),

(N'dbo.SP_JOB_FOR_UPDATE_LATEST_CERTIFICATION', 1,
 N'AND (B.LastestCertification IS NULL OR B.LastestCertification <> R.Certification);',
 N'AND (B.LastestCertification IS NULL OR B.LastestCertification <> R.Certification);

	-- V4 0185 consultancy copy: raise (never lower) the consultancy copy''s latest certification when no handholding of the unit
	-- is running (live)
	UPDATE C
	SET    C.LastestCertification = Z.LastestCertification
	FROM   ZED_CONSULTANT.dbo.MsmeBasicInformation C
	INNER JOIN MsmeBasicInformation Z ON Z.ZedId = C.ZedId
	WHERE  Z.LastestCertification IS NOT NULL
	  AND  CASE Z.LastestCertification WHEN ''Gold'' THEN 3 WHEN ''Silver'' THEN 2 WHEN ''Bronze'' THEN 1 ELSE 0 END
	     > CASE ISNULL(C.LastestCertification,'''') WHEN ''Gold'' THEN 3 WHEN ''Silver'' THEN 2 WHEN ''Bronze'' THEN 1 ELSE 0 END
	  AND  NOT EXISTS (SELECT 1
	                   FROM ZED_CONSULTANT.dbo.MsmeCertifications H
	                   WHERE H.ZedId = C.ZedId
	                   GROUP BY H.Certification
	                   HAVING MAX(H.NcCount) < 3 OR MIN(H.CertificationStatus) < 100);',
 1),

(N'dbo.SP_GET_RE_GENERATE_CERTIFICATE_LIST', 1,
 N'and C.zedid like ''_____________''',
 N'and C.zedid NOT LIKE ''%[_]%''   -- V4 0185 own rows: the unit''s own certificate rows, any ZED ID length (not _R_ / _S_ / _D_)',
 1);
GO
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_MESE_UPDATE_PAN', @Marker = N'V4 0185 PAN';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_FINANCIAL_ASSISTANCE_FINAL_AUBMIT', @Marker = N'V4 0185 open claim';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_NEFT_UPDATE_TRANSACTION_STATUS', @Marker = N'V4 0185 open claim';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_JOB_FOR_UPDATE_LATEST_CERTIFICATION', @Marker = N'V4 0185 consultancy copy';
EXEC #V4_EDIT_PROCEDURE @Object = N'dbo.SP_GET_RE_GENERATE_CERTIFICATE_LIST', @Marker = N'V4 0185 own rows';
GO
DROP PROCEDURE #V4_EDIT_PROCEDURE;
DROP TABLE #V4_EDITS;
GO
