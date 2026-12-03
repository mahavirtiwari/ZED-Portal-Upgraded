using System.Data.Common;
using Zed.Core.Data;

namespace Zed.Portal.Features.Msme;

/// <summary>
/// 2026-12-03 (the product owner approved "Contact person details" in registration): the unit's contact person, given at
/// registration on the web (step 2 pop-up, before the OTP) and in the ZED MSME app (its e-mail screen): name, designation,
/// 10-digit mobile and the e-mail that is verified by OTP (the pledge e-mail; there is no second e-mail field). All four are
/// required on the web; app builds from before this send none and still register. Stored on the legacy unit table
/// (dbo.Msme.ContactPerson*, migration 0131) by ZED ID after SP_MSME_INSERT_UDYAM_DETAILS; shown read-only on the unit's and
/// the staff profile.
/// </summary>
public sealed record RegistrationContactPerson(string Name, string Designation, string Mobile)
{
    public const int NameMax = 150, DesignationMax = 150;

    public const string NameRequired = "Please enter the contact person name.";
    public const string NameInvalid = "Please enter a valid contact person name (up to 150 characters).";
    public const string DesignationRequired = "Please enter the designation of the contact person.";
    public const string DesignationInvalid = "Please enter a valid designation (up to 150 characters).";
    public const string MobileInvalid = "Please enter a valid 10 digit mobile number of the contact person.";

    /// <summary>The trimmed contact person, or the message to show; the same rules as the registration pages.</summary>
    public static (RegistrationContactPerson? Contact, string? Error) Check(string? name, string? designation, string? mobile)
    {
        var n = Clean(name);
        var d = Clean(designation);
        var m = (mobile ?? "").Trim();
        if (n.Length == 0) return (null, NameRequired);
        if (n.Length > NameMax || n.Any(char.IsControl)) return (null, NameInvalid);
        if (d.Length == 0) return (null, DesignationRequired);
        if (d.Length > DesignationMax || d.Any(char.IsControl)) return (null, DesignationInvalid);
        if (!MsmeRegistrationController.MobilePattern().IsMatch(m)) return (null, MobileInvalid);
        return (new RegistrationContactPerson(n, d, m), null);
    }

    /// <summary>Trimmed, inner runs of spaces made one (a name typed "A  Kumar" is stored "A Kumar").</summary>
    private static string Clean(string? value) =>
        string.Join(' ', (value ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    internal const string SaveSql =
        "UPDATE dbo.Msme SET ContactPersonName = @Name, ContactPersonDesignation = @Designation, ContactPersonMobile = @Mobile, " +
        "ContactPersonEmail = @Email WHERE ZedId = @ZedId;";

    internal const string ReadSql =
        "SELECT ContactPersonName, ContactPersonDesignation, ContactPersonMobile, ContactPersonEmail FROM dbo.Msme WHERE ZedId = @ZedId;";

    /// <summary>The four columns as stored (nvarchar(150), nvarchar(150), varchar(10), varchar(200)).</summary>
    public sealed record Row(string? ContactPersonName, string? ContactPersonDesignation, string? ContactPersonMobile, string? ContactPersonEmail);

    /// <summary>The profile fields, in the order the pages show them.</summary>
    public static readonly string[] Fields = ["ContactPersonName", "ContactPersonDesignation", "ContactPersonMobile", "ContactPersonEmail"];

    /// <summary>
    /// Writes the contact person of a new unit. Never fails the registration: an error (the columns are missing before
    /// migration 0131, the database refuses) is logged as a warning and the unit stays registered without it.
    /// </summary>
    public async Task SaveAsync(ISqlExecutor db, string zedId, string email, ILogger log, CancellationToken ct)
    {
        try
        {
            await db.ExecuteSqlAsync(SaveSql, new
            {
                Name = new Dapper.DbString { Value = Name, IsAnsi = false, Length = NameMax },
                Designation = new Dapper.DbString { Value = Designation, IsAnsi = false, Length = DesignationMax },
                Mobile = new Dapper.DbString { Value = Mobile, IsAnsi = true, Length = 10 },
                Email = new Dapper.DbString { Value = email, IsAnsi = true, Length = 200 },
                ZedId = new Dapper.DbString { Value = zedId, IsAnsi = true, Length = 50 },
            }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "The contact person of {ZedId} was not saved (migration 0131 applied?)", zedId);
        }
    }

    /// <summary>The unit's contact person; null when none was given, or the columns are missing (migration 0131) or not readable here.</summary>
    public static async Task<Row?> ReadAsync(ISqlExecutor db, string zedId, ILogger log, CancellationToken ct)
    {
        try
        {
            return (await db.QuerySqlAsync<Row>(ReadSql, new { ZedId = new Dapper.DbString { Value = zedId, IsAnsi = true, Length = 50 } }, ct))
                .FirstOrDefault();
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "The contact person of {ZedId} could not be read (migration 0131 applied?)", zedId);
            return null;
        }
    }

    /// <summary>The four fields for a profile answer (null when not given).</summary>
    public static Dictionary<string, object?> ToFields(Row? row) => new()
    {
        ["ContactPersonName"] = row?.ContactPersonName,
        ["ContactPersonDesignation"] = row?.ContactPersonDesignation,
        ["ContactPersonMobile"] = row?.ContactPersonMobile,
        ["ContactPersonEmail"] = row?.ContactPersonEmail,
    };
}
