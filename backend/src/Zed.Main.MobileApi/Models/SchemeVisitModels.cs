// Request and response shapes of the assessor app's scheme visits (SchemeVisits/*, 2026-11-20, incentive schemes phase 2:
// onsite verification). Names as the app reads them (camelCase, as the other assessor app models).
#pragma warning disable IDE1006 // the app's field names

using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Models.Assessor;

/// <summary>Every scheme visit call names the signed-in assessor (<c>saId</c>, checked against the app token).</summary>
public class SchemeVisitRequest
{
    public string? saId { get; set; }
    public int applicationId { get; set; }
    public DeviceInfo? deviceInfo { get; set; }
    /// <summary>2026-12-30 (rule 64): the newest visit the app can do (SchemeVisit.Version); an app before it sends none.</summary>
    public int? visitVersion { get; set; }
}

/// <summary>SchemeVisits/PunchIn, PunchOut and CheckFace: the selfie looking straight and the one with the head turned.</summary>
public sealed class SchemeVisitPunchRequest : SchemeVisitRequest
{
    public SchemeVisitPhoto? selfie { get; set; }
    public SchemeVisitPhoto? turned { get; set; }
    /// <summary>CheckFace: the number of this selfie (1 for the first one of the punch).</summary>
    public int? attempt { get; set; }
}

/// <summary>SchemeVisits/Meeting: the opening meeting. The verifier is always present (added by the server).</summary>
public sealed class SchemeVisitMeetingRequest : SchemeVisitRequest
{
    public List<Participant>? participants { get; set; }
    public string? remarks { get; set; }
    public SchemeVisitPhoto? photo { get; set; }
}

/// <summary>What the verifier writes on an item: the changed amount (null: as claimed) and its reason, the label's details.</summary>
public sealed class SchemeVisitEntry
{
    public string? section { get; set; }
    public int index { get; set; }
    public decimal? amount { get; set; }
    public string? reason { get; set; }
    public string? make { get; set; }
    public string? model { get; set; }
    public string? serial { get; set; }
}

/// <summary>A geo-tagged photo taken in the app (base64 JPEG, as SA/SubmitSiteTour).</summary>
public sealed class SchemeVisitPhoto
{
    /// <summary>The app's own id of the photo (the retry of a send is recognised by it).</summary>
    public string? photoId { get; set; }
    public string? photo { get; set; }
    public string? timeStamp { get; set; }
    public string? latitude { get; set; }
    public string? longitude { get; set; }
    /// <summary>2026-12-30 (SavePhoto, the unit from outside): the app could not confirm it as a real picture (OutsidePictures).</summary>
    public bool? notConfirmedReal { get; set; }
}

/// <summary>SchemeVisits/Start: the selfie and the site photo at the unit.</summary>
public sealed class SchemeVisitStartRequest : SchemeVisitRequest
{
    public SchemeVisitPhoto? selfie { get; set; }
    public SchemeVisitPhoto? site { get; set; }
}

/// <summary>SchemeVisits/SavePhoto: one photo of an item ("Add more" item or plain section).</summary>
public sealed class SchemeVisitPhotoRequest : SchemeVisitRequest
{
    public string? section { get; set; }
    public int index { get; set; }
    /// <summary>New visit: which picture of a technology it is (SchemeVisit.Points); "_site" as the section: the unit from outside.</summary>
    public string? point { get; set; }
    public SchemeVisitPhoto? photo { get; set; }
}

/// <summary>SchemeVisits/DeletePhoto: an item photo taken again (the app's photo id).</summary>
public sealed class SchemeVisitDeletePhotoRequest : SchemeVisitRequest
{
    public string? photoId { get; set; }
}

/// <summary>One onsite check: "Yes" (valid), "No" (not valid, with a remark) or empty (not checked any more).</summary>
public sealed class SchemeVisitCheck
{
    public string? path { get; set; }
    public string? status { get; set; }
    public string? remarks { get; set; }
}

/// <summary>SchemeVisits/Save: what is given is saved (a field left out stays as it is).</summary>
public sealed class SchemeVisitSaveRequest : SchemeVisitRequest
{
    public string? representativeName { get; set; }
    public string? representativeMobile { get; set; }
    public string? remarks { get; set; }
    public List<SchemeVisitCheck>? checks { get; set; }
    /// <summary>New visit: the items written so far (one left out stays as it is).</summary>
    public List<SchemeVisitEntry>? entries { get; set; }
}

/// <summary>SchemeVisits/Submit: "recommend" (with the verified claim) or "reject" (reason and remarks).</summary>
public sealed class SchemeVisitSubmitRequest : SchemeVisitRequest
{
    public string? decision { get; set; }
    public decimal? verifiedClaim { get; set; }
    public string? reason { get; set; }
    public string? remarks { get; set; }
    /// <summary>
    /// 2026-12-09: the ids of the ticked items of the Admin's incentive officer final submit checklist (Onsite). Null from an app
    /// without the checklist (allowed, logged).
    /// </summary>
    public List<string>? submitChecklist { get; set; }
}

/// <summary>SchemeVisits/File: one of the application's documents or onsite photos.</summary>
public sealed class SchemeVisitFileRequest : SchemeVisitRequest
{
    public string? name { get; set; }
}

// ------------------------------------------------------------------ answers

public sealed class SchemeVisitSummary
{
    public int applicationId { get; set; }
    public string? zedId { get; set; }
    public string? unitName { get; set; }
    public string? address { get; set; }
    public string? schemeCode { get; set; }
    public string? schemeName { get; set; }
    public string? level { get; set; }
    public string? levelName { get; set; }
    public decimal? claimAmount { get; set; }
    /// <summary>OnsiteWithAssessor (to visit) or OnsiteVisit (visit started).</summary>
    public string? status { get; set; }
    /// <summary>When the onsite agency named the assessor (yyyy-MM-ddTHH:mm:ss).</summary>
    public string? allottedOn { get; set; }
    /// <summary>The date of verification: when the visit started (yyyy-MM-ddTHH:mm:ss).</summary>
    public string? visitStartedOn { get; set; }
    public int? visitVersion { get; set; }
}

public sealed class SchemeVisitListResponse : ServiceResponse
{
    public List<SchemeVisitSummary>? visits { get; set; }
    /// <summary>2026-12-02: the assessor does incentive scheme visits (an onsite agency's ticked assessor, or one ever named).</summary>
    public bool onsiteVerifier { get; set; }
}

public sealed class SchemeVisitFile
{
    public string? name { get; set; }
    public bool isPdf { get; set; }
    /// <summary>2026-12-30: this assessor has opened it (kept by the server when the file is sent).</summary>
    public bool opened { get; set; }
}

public sealed class SchemeVisitCheckState
{
    public string? status { get; set; }
    public string? remarks { get; set; }
}

public sealed class SchemeVisitAnswer
{
    /// <summary>"{section}/{item}/{field}" (SchemeApplications.PathOf).</summary>
    public string? path { get; set; }
    public string? field { get; set; }
    public string? label { get; set; }
    public string? type { get; set; }
    /// <summary>The answer as text (a choice list joined); empty for documents and photos.</summary>
    public string? value { get; set; }
    /// <summary>A date that starts on the unit's registration in ZED: that registration day (yyyy-MM-dd).</summary>
    public string? registeredOn { get; set; }
    public List<SchemeVisitFile>? files { get; set; }
    public bool isClaim { get; set; }
    /// <summary>The onsite assessor checks this answer (SchemeApplications.OnsitePlacesOf).</summary>
    public bool checkOnsite { get; set; }
    /// <summary>2026-12-30: a document the assessor checks only once they opened all its files (false on a claim sent before that rule).</summary>
    public bool openFirst { get; set; }
    /// <summary>The desktop assessor's check, when it made one.</summary>
    public SchemeVisitCheckState? desktop { get; set; }
}

public sealed class SchemeVisitItem
{
    public int index { get; set; }
    public string? title { get; set; }
    public List<SchemeVisitAnswer>? answers { get; set; }
}

public sealed class SchemeVisitSection
{
    public string? key { get; set; }
    public string? title { get; set; }
    public string? help { get; set; }
    public bool repeating { get; set; }
    public List<SchemeVisitItem>? items { get; set; }
}

public sealed class SchemeVisitPlace
{
    public string? path { get; set; }
    public string? label { get; set; }
    public string? section { get; set; }
    public int index { get; set; }
    public string? field { get; set; }
}

public sealed class SchemeVisitSavedPhoto
{
    /// <summary>The stored file's name (SchemeVisits/File?name=).</summary>
    public string? name { get; set; }
    /// <summary>"onsite/selfie", "onsite/site" or "onsite/{section}/{item}".</summary>
    public string? slot { get; set; }
    public string? timeStamp { get; set; }
    public string? latitude { get; set; }
    public string? longitude { get; set; }
}

public sealed class SchemeVisitPhotoSlot
{
    public string? section { get; set; }
    public int index { get; set; }
    public string? title { get; set; }
    public List<SchemeVisitSavedPhoto>? photos { get; set; }
    // New visit (null in the earlier one).
    /// <summary>A technology: the seven pictures (SchemeVisit.Points) and the label; else the scheme's number of photos.</summary>
    public bool? technology { get; set; }
    /// <summary>The claimed amount of the item (null: the item has none).</summary>
    public decimal? claimed { get; set; }
    public string? claimMake { get; set; }
    public string? claimModel { get; set; }
    public SchemeVisitEntry? entry { get; set; }
    /// <summary>Another application with the same serial number ("ZEDM000012"), or null.</summary>
    public string? serialUsedBy { get; set; }
}

public sealed class SchemeVisitPerson
{
    public string? name { get; set; }
    public string? designation { get; set; }
    public bool verifier { get; set; }
}

public sealed class SchemeVisitMeeting
{
    public string? on { get; set; }
    public string? remarks { get; set; }
    public List<SchemeVisitPerson>? participants { get; set; }
    public SchemeVisitSavedPhoto? photo { get; set; }
}

public sealed class SchemeVisitBank
{
    public string? unitName { get; set; }
    public string? accountNo { get; set; }
    public string? ifscCode { get; set; }
    public string? bankName { get; set; }
    public string? branch { get; set; }
    public List<SchemeVisitFile>? cheque { get; set; }
    /// <summary>Checked at the visit (the paths are in the detail's places).</summary>
    public bool checkOnsite { get; set; }
}

public sealed class SchemeVisitDetail
{
    /// <summary>2026-12-09: the Admin's incentive officer final submit checklist (Onsite), ticked before Submit (empty: none asked).</summary>
    public List<SubmitChecklistItem>? submitChecklist { get; set; }
    public int applicationId { get; set; }
    public string? zedId { get; set; }
    public string? unitName { get; set; }
    public string? address { get; set; }
    public string? schemeCode { get; set; }
    public string? schemeName { get; set; }
    public string? level { get; set; }
    public string? levelName { get; set; }
    public string? status { get; set; }
    /// <summary>False once the result is submitted (or the application left the assessor): the app shows it read-only.</summary>
    public bool open { get; set; }
    public decimal? claimAmount { get; set; }
    /// <summary>The desktop recommendation's eligible amount.</summary>
    public decimal? eligibleAmount { get; set; }
    public decimal? sharePercent { get; set; }
    public decimal? maxAmount { get; set; }
    public int photosMin { get; set; }
    public int photosMax { get; set; }
    public string? visitStartedOn { get; set; }
    public string? visitLatitude { get; set; }
    public string? visitLongitude { get; set; }
    public string? visitSubmittedOn { get; set; }
    public string? representativeName { get; set; }
    public string? representativeMobile { get; set; }
    public string? remarks { get; set; }
    public decimal? verifiedClaim { get; set; }
    public List<SchemeVisitSection>? sections { get; set; }
    public List<SchemeVisitPlace>? places { get; set; }
    public List<SchemeVisitPhotoSlot>? items { get; set; }
    public SchemeVisitSavedPhoto? selfie { get; set; }
    public SchemeVisitSavedPhoto? sitePhoto { get; set; }
    /// <summary>The onsite checks saved, by path (without the "onsite:" prefix).</summary>
    public Dictionary<string, SchemeVisitCheckState>? checks { get; set; }
    // 2026-12-30 (rule 64), the new visit only: null in the earlier one.
    public int? visitVersion { get; set; }
    public string? verifierName { get; set; }
    public string? visitEndedOn { get; set; }
    public string? faceIn { get; set; }
    public string? faceOut { get; set; }
    public SchemeVisitSavedPhoto? selfieOut { get; set; }
    public List<SchemeVisitSavedPhoto>? sitePhotos { get; set; }
    public int? sitePhotosMin { get; set; }
    public int? sitePhotosMax { get; set; }
    public SchemeVisitMeeting? meeting { get; set; }
    public SchemeVisitBank? bank { get; set; }
}

public sealed class SchemeVisitDetailResponse : ServiceResponse
{
    public SchemeVisitDetail? visit { get; set; }
}

/// <summary>The answer of a write: the stored file name of a photo, the status after a submit.</summary>
public sealed class SchemeVisitWriteResponse : ServiceResponse
{
    public string? name { get; set; }
    public string? visitStatus { get; set; }
    public string? visitStartedOn { get; set; }
    public decimal? eligibleAmount { get; set; }
    /// <summary>New visit: the time of the punch out or the opening meeting just recorded.</summary>
    public string? on { get; set; }
}
