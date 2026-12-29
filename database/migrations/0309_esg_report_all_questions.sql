-- V4 0309 (2026-12-30, the user on rule 47, asked whether the "ESG Checklist" report should be corrected to show every question and
-- answer: "Yes."). ZEDCS_V2_LIVE. Safe to re-run. No data is changed.
--   SP_DYNAMIC_REPORT_ESG_CHECK_LIST read dbo.CheckListReport, which has one column for each of the old fixed wordings ("1. Are you
--   registered ..."): an answer to any other wording (an edited or added question, and most of today's standard ones) was blank.
--   Now it reads the answers themselves (dbo.EsgCheckList), one row per application as before:
--     one column for each question and each follow-up that was asked, with its wording, at the question's place in the checklist;
--     the same question with and without its old number in front, or its last "?", is one column; a changed wording has its own;
--     an application rejected, expired or applied for again (its answers are kept under "ZedId_R_5") is listed under the unit's ZED ID.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO
IF DB_NAME() NOT LIKE N'%ZEDCS_V2_LIVE'
    THROW 50309, '0309 runs on ZEDCS_V2_LIVE only.', 1;
GO
CREATE OR ALTER PROCEDURE dbo.SP_DYNAMIC_REPORT_ESG_CHECK_LIST
(
    @UlbCode varchar(100) = NULL,
    @Userid varchar(100) = NULL,
    @RoleId varchar(100) = NULL
)
AS
BEGIN
    -- V4 0309: every question and answer (the migration's header).
    SET NOCOUNT ON;

    -- 1. The wordings as stored: each question with the follow-ups sent with it. Then the question it is: without a number in front, the
    --    last "?" or "." and the kind of apostrophe; numbered in the order of the checklist.
    CREATE TABLE #Asked (Section varchar(100) NOT NULL, Question varchar(100) NOT NULL, IfYes varchar(5000) NOT NULL, IfNo varchar(5000) NOT NULL,
                         Code int NULL, LastId int NOT NULL, Wording varchar(100) NULL, SameAs varchar(100) NULL, QuestionNo int NULL,
                         YesHeader nvarchar(128) NULL, NoHeader nvarchar(128) NULL, QuestionColumn int NULL, YesColumn int NULL, NoColumn int NULL);
    INSERT INTO #Asked (Section, Question, IfYes, IfNo, Code, LastId)
    SELECT CheckListType, Question, ISNULL(IfYesQuestion, ''), ISNULL(IfNoQuestion, ''), MIN(TRY_CONVERT(int, Code)), MAX(Id) FROM dbo.EsgCheckList
    WHERE CheckListType IS NOT NULL AND LTRIM(Question) <> '' GROUP BY CheckListType, Question, ISNULL(IfYesQuestion, ''), ISNULL(IfNoQuestion, '');
    UPDATE #Asked SET Wording = LTRIM(CASE WHEN LTRIM(Question) LIKE '[0-9].%[^ ]%' OR LTRIM(Question) LIKE '[0-9][0-9].%[^ ]%'
                                           THEN STUFF(LTRIM(Question), 1, CHARINDEX('.', LTRIM(Question)), '') ELSE Question END);
    UPDATE #Asked SET SameAs = TRIM(' ?.' FROM REPLACE(Wording, CHAR(146), ''''));
    WITH Q AS (SELECT Section, SameAs, ROW_NUMBER() OVER (PARTITION BY Section ORDER BY ISNULL(MIN(Code), 2147483647), MAX(LastId)) AS QuestionNo
               FROM #Asked GROUP BY Section, SameAs)
    UPDATE a SET QuestionNo = Q.QuestionNo FROM #Asked a JOIN Q ON Q.Section = a.Section AND Q.SameAs = a.SameAs;

    -- 2. The report's columns: each question ("ESG 2. ..."), then its follow-ups ("ESG 2. If yes, ..."). A name has at most 128 characters.
    UPDATE a SET YesHeader = CASE WHEN LTRIM(IfYes) = '' THEN NULL WHEN LEN(n.Yes) > 128 THEN LEFT(n.Yes, 125) + '...' ELSE n.Yes END,
                 NoHeader = CASE WHEN LTRIM(IfNo) = '' THEN NULL WHEN LEN(n.No) > 128 THEN LEFT(n.No, 125) + '...' ELSE n.No END
    FROM #Asked a
    CROSS APPLY (SELECT CONCAT(CASE WHEN Section LIKE '%OHS%' THEN 'OHS ' ELSE Section + ' ' END, QuestionNo, '. ') AS Place) p
    CROSS APPLY (SELECT CONCAT(p.Place, CASE WHEN LTRIM(IfYes) LIKE 'if %' THEN '' ELSE 'If Yes: ' END, LTRIM(IfYes)) AS Yes,
                        CONCAT(p.Place, CASE WHEN LTRIM(IfNo) LIKE 'if %' THEN '' ELSE 'If No: ' END, LTRIM(IfNo)) AS No) n;

    CREATE TABLE #Columns (ColumnNo int IDENTITY(1, 1) PRIMARY KEY, Section varchar(100) NOT NULL, QuestionNo int NOT NULL, IsFollowUp bit NOT NULL, Header nvarchar(128) NOT NULL);
    INSERT INTO #Columns (Section, QuestionNo, IsFollowUp, Header)
    SELECT Section, QuestionNo, IsFollowUp, Header FROM (
        SELECT Section, QuestionNo, CONVERT(bit, 0) AS IsFollowUp,
               CONVERT(nvarchar(128), CONCAT(CASE WHEN Section LIKE '%OHS%' THEN 'OHS ' ELSE Section + ' ' END, QuestionNo, '. ', Wording)) AS Header,
               ROW_NUMBER() OVER (PARTITION BY Section, QuestionNo ORDER BY LastId DESC) AS Newest
        FROM #Asked
        UNION ALL SELECT DISTINCT a.Section, a.QuestionNo, CONVERT(bit, 1), h.Header, 1 FROM #Asked a CROSS APPLY (VALUES (a.YesHeader), (a.NoHeader)) h (Header)
                  WHERE h.Header IS NOT NULL) c
    WHERE Newest = 1 ORDER BY CASE WHEN Section = 'ESG' THEN 0 ELSE 1 END, Section, QuestionNo, IsFollowUp, Header DESC;
    UPDATE a SET QuestionColumn = q.ColumnNo, YesColumn = y.ColumnNo, NoColumn = n.ColumnNo
    FROM #Asked a JOIN #Columns q ON q.Section = a.Section AND q.QuestionNo = a.QuestionNo AND q.IsFollowUp = 0
    LEFT JOIN #Columns y ON y.Section = a.Section AND y.QuestionNo = a.QuestionNo AND y.IsFollowUp = 1 AND y.Header = a.YesHeader
    LEFT JOIN #Columns n ON n.Section = a.Section AND n.QuestionNo = a.QuestionNo AND n.IsFollowUp = 1 AND n.Header = a.NoHeader;

    -- 3. One row per application, one column per question. The answers are read once more only (the live table has millions of rows).
    DECLARE @select nvarchar(max) = (SELECT STRING_AGG(CONVERT(nvarchar(max), CONCAT(N', A.', QUOTENAME(Header))), N'') WITHIN GROUP (ORDER BY ColumnNo) FROM #Columns),
            @pivot nvarchar(max) = (SELECT STRING_AGG(CONVERT(nvarchar(max), CONCAT(N', MAX(CASE ', CASE IsFollowUp WHEN 0 THEN CONCAT(N'WHEN a.QuestionColumn = ', ColumnNo, N' THEN e.Answer')
                                               ELSE CONCAT(N'WHEN a.YesColumn = ', ColumnNo, N' THEN e.IfYesAnswer WHEN a.NoColumn = ', ColumnNo, N' THEN e.IfNoAnswer') END,
                                               N' END) AS ', QUOTENAME(Header))), N'') WITHIN GROUP (ORDER BY ColumnNo) FROM #Columns);
    DECLARE @sql nvarchar(max) = CONCAT(N'SELECT M.PStateName, M.PDistrictName, M.PUnitName, M.ZedId, A.Certification, A.SubmissionDate', @select, N'
        FROM (SELECT e.ZedId, e.Certification, CONVERT(date, MAX(e.SubmissionDate)) AS SubmissionDate', @pivot, N'
              FROM dbo.EsgCheckList e JOIN #Asked a ON a.Section = e.CheckListType AND a.Question = e.Question
                   AND a.IfYes = ISNULL(e.IfYesQuestion, '''') AND a.IfNo = ISNULL(e.IfNoQuestion, '''')
              GROUP BY e.ZedId, e.Certification) A
        JOIN dbo.Msme M ON M.ZedId = LEFT(A.ZedId, CHARINDEX(''_'', A.ZedId + ''_'') - 1)
        ORDER BY A.SubmissionDate, M.PStateName, M.PDistrictName, M.ZedId, A.Certification;');
    EXEC sys.sp_executesql @sql;
END
GO
PRINT CONCAT(DB_NAME(), N': 0309 the ESG Checklist report shows every question and answer.');
GO
