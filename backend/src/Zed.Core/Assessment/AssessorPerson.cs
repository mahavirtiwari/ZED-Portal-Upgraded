namespace Zed.Core.Assessment;

/// <summary>
/// 2027-01-02 (rule 81, the user: "A silver gold assessor can be added to multiple agencies. While the bronze assessor will be
/// dedicated to the respective agency"): an assessor working for two agencies has a login with each of them. Two logins are the same
/// person when they have the same certificate number (unless both have a PAN and these differ) or the same PAN. A certificate number
/// that is no number (shorter than 5 characters or without a digit: "NA") and a PAN that is no PAN say nothing about the person.
/// <para>
/// Read from main's Users on every host: the Surveillance copies have the same login ids but no certificate number. Consultants
/// (the Consultancy portal's own Users) are not part of this.
/// </para>
/// </summary>
public static class AssessorPerson
{
    private const string PanPattern = "'[A-Z][A-Z][A-Z][A-Z][A-Z][0-9][0-9][0-9][0-9][A-Z]'";

    /// <summary>CROSS APPLY giving <c>{alias}P.Cert</c>, <c>{alias}P.Pan</c> (NULL when they say nothing) and <c>{alias}P.Bronze</c> (ticked for Bronze; never ticked: the old type).</summary>
    public static string Identity(string alias) => $"""
        CROSS APPLY (SELECT
            CASE WHEN LEN(LTRIM(RTRIM({alias}.CertificateNo))) >= 5 AND {alias}.CertificateNo LIKE '%[0-9]%' THEN LTRIM(RTRIM({alias}.CertificateNo)) END AS Cert,
            CASE WHEN LTRIM(RTRIM({alias}.PanNo)) LIKE {PanPattern} THEN LTRIM(RTRIM({alias}.PanNo))
                 WHEN {alias}.IdProofType = 'PAN Card' AND LTRIM(RTRIM({alias}.IdProofNumber)) LIKE {PanPattern} THEN LTRIM(RTRIM({alias}.IdProofNumber)) END AS Pan,
            CAST(CASE WHEN ';' + REPLACE({alias}.AssessmentModes, ' ', '') LIKE '%;Bronze=%' THEN 1
                 WHEN NULLIF(LTRIM(RTRIM({alias}.AssessmentModes)), '') IS NULL AND {alias}.AssessorType = 'BronzeAssessor' THEN 1 ELSE 0 END AS bit) AS Bronze) {alias}P
        """;

    /// <summary>The condition that the logins of two <see cref="Identity"/> aliases are one person.</summary>
    public static string Same(string a, string b) =>
        $"({a}P.Pan = {b}P.Pan OR ({a}P.Cert = {b}P.Cert AND ({a}P.Pan IS NULL OR {b}P.Pan IS NULL)))";

    /// <summary>
    /// Assessor, Login: every other login of the same person for the assessors <paramref name="only"/> keeps (a condition on A);
    /// blocked logins too, as a visit allotted to them still counts. By PAN and by certificate number apart, so each is a plain join.
    /// </summary>
    public static string LoginsSql(string only) => $"""
        SELECT A.UserId AS Assessor, B.UserId AS Login
        FROM ZEDCS_V2_LIVE.dbo.Users A {Identity("A")}
        JOIN (SELECT U.UserId, UP.Pan FROM ZEDCS_V2_LIVE.dbo.Users U {Identity("U")} WHERE U.RoleId = 3) B ON B.Pan = AP.Pan
        WHERE A.RoleId = 3 AND A.UserId <> B.UserId AND {only}
        UNION
        SELECT A.UserId, B.UserId
        FROM ZEDCS_V2_LIVE.dbo.Users A {Identity("A")}
        JOIN (SELECT U.UserId, UP.Pan, UP.Cert FROM ZEDCS_V2_LIVE.dbo.Users U {Identity("U")} WHERE U.RoleId = 3) B ON B.Cert = AP.Cert AND (AP.Pan IS NULL OR B.Pan IS NULL)
        WHERE A.RoleId = 3 AND A.UserId <> B.UserId AND {only}
        """;
}
