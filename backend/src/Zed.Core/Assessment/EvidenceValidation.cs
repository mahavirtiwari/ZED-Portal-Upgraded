namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-15 (the user: "Validation required is checked ... should be decided by assessor during desktop verification. The same
/// is missing"; migration 0180): the payment copies each evidence's "Validation required" tick to the unit (dbo.MsmeEvidences),
/// so a tick the Admin changes later must reach the cases still at the desktop. The questionnaire's save copies it to the
/// first-round evidences of every case whose desktop verification is not final-submitted (the unit and level's latest
/// dbo.MsmeCertifications row below status 4), matched by level + parameter + requirement + evidence name as
/// <see cref="EvidenceAsk"/> matches them (the save renumbers the evidence codes). Main and Surveillance only: the Consultancy
/// portal has no desktop verification.
/// </summary>
public static class EvidenceValidation
{
    public const string SyncSql =
        "UPDATE X SET X.ValidationRequired = ISNULL(E.ValidationRequired, 0) FROM dbo.MsmeEvidences X " +
        "JOIN dbo.Evidences E ON E.SectionType = X.SectionType AND LTRIM(RTRIM(E.SectionCode)) = LTRIM(RTRIM(X.SectionCode)) " +
        "AND LTRIM(RTRIM(E.RequirementCode)) = LTRIM(RTRIM(X.RequirementCode)) AND LTRIM(RTRIM(E.EvidenceName)) = LTRIM(RTRIM(X.EvidenceName)) " +
        "WHERE X.SectionType = @SectionType AND LTRIM(RTRIM(X.SectionCode)) = @SectionCode AND LTRIM(RTRIM(X.RequirementCode)) = @RequirementCode " +
        "AND ISNULL(X.NcCount, 0) = 0 AND ISNULL(X.ValidationRequired, 0) <> ISNULL(E.ValidationRequired, 0) " +
        "AND EXISTS (SELECT 1 FROM dbo.MsmeCertifications C WHERE C.ZedId = X.ZedId AND C.Certification = X.SectionType AND C.CertificationStatus < 4 " +
        "AND C.Id = (SELECT MAX(C2.Id) FROM dbo.MsmeCertifications C2 WHERE C2.ZedId = X.ZedId AND C2.Certification = X.SectionType));";
}
