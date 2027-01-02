<#
.SYNOPSIS
    Runs the database steps of docs/CUTOVER.md 1.4 (V4 migrations and the reviewed fix scripts) in the right order,
    against the right databases, with a log per script.

.DESCRIPTION
    Dry run by default: checks the server and the databases, shows for every migration whether its objects already
    exist, and prints the plan. Nothing is executed. With -Apply:

      1. Migrations, in this order (each on its databases; "safe to re-run" scripts, so an applied one just repeats):
           0001 all three | 0002 ZEDCS_V2_LIVE | 0004 ZEDCS_V2_LIVE | 0005 all three |
           0006 all three (only with -IncludeDistributedCache) | 0007 ZEDCS_V2_LIVE | 0008 all three | 0009 ZEDCS_V2_LIVE | 0010 ZED_CONSULTANT |
           0011 all three | 0012 all three | 0013 all three |
           0014 ZEDCS_V2_LIVE | 0015 all three | 0016 all three | 0017 all three | 0018 all three | 0019 ZEDCS_V2_LIVE | 0020 ZED_CONSULTANT | 0021 ZED_SURVEILLANCE | 0022 ZEDCS_V2_LIVE, ZED_SURVEILLANCE | 0023 all three | 0024 ZEDCS_V2_LIVE | 0025 all three | 0026 ZEDCS_V2_LIVE | 0027 ZEDCS_V2_LIVE | 0028 ZEDCS_V2_LIVE, ZED_SURVEILLANCE | 0029 ZEDCS_V2_LIVE | 0030 all three | 0031 ZEDCS_V2_LIVE | 0032 ZEDCS_V2_LIVE | 0033 ZED_SURVEILLANCE | 0034 ZEDCS_V2_LIVE, ZED_SURVEILLANCE | 0035 ZEDCS_V2_LIVE | 0036 ZED_SURVEILLANCE | 0037 ZEDCS_V2_LIVE | 0038 ZED_SURVEILLANCE | 0039 all three | 0040 all three |
           0041 all three (ZED_CONSULTANT first) | 0042 ZEDCS_V2_LIVE | 0043 ZEDCS_V2_LIVE, ZED_SURVEILLANCE |
           0044 ZED_CONSULTANT | 0045 ZEDCS_V2_LIVE, ZED_SURVEILLANCE | 0046 ZEDCS_V2_LIVE | 0047 all three | 0048 ZEDCS_V2_LIVE | 0049 ZEDCS_V2_LIVE (once) | 0050 ZEDCS_V2_LIVE | 0051 ZEDCS_V2_LIVE | 0052 ZED_CONSULTANT, ZED_SURVEILLANCE (after 0051) | 0053 ZEDCS_V2_LIVE | 0054 ZEDCS_V2_LIVE (after 0051) | 0055 all three | 0056 ZEDCS_V2_LIVE, ZED_SURVEILLANCE | 0057 all three | 0058 all three | 0059 all three | 0060 ZEDCS_V2_LIVE | 0061 all three | 0062 ZEDCS_V2_LIVE | 0063 ZEDCS_V2_LIVE (after 0031, 0060) | 0064 all three (after 0015) | 0065 ZEDCS_V2_LIVE (after 0063) | 0066 ZED_SURVEILLANCE (after 0065) | 0067 ZEDCS_V2_LIVE | 0068 all three | 0069 ZED_SURVEILLANCE (after 0068) | 0070 all three (after 0041) | 0071 all three (after 0034, 0039) | 0072 ZEDCS_V2_LIVE, ZED_SURVEILLANCE (after 0028) | 0073 ZEDCS_V2_LIVE | 0074 ZEDCS_V2_LIVE (after 0072) | 0075 ZED_SURVEILLANCE (after 0072) | 0076 ZED_SURVEILLANCE | 0077 all three (after 0051, 0052, 0055) | 0078 ZEDCS_V2_LIVE, ZED_SURVEILLANCE (after 0065, 0072, 0074) | 0079 ZEDCS_V2_LIVE, ZED_SURVEILLANCE (after 0078) | 0080 all three (after 0017, 0030, 0078) | 0081 ZEDCS_V2_LIVE (after 0079) | 0082 ZED_SURVEILLANCE (after 0038, 0079) | 0083 ZEDCS_V2_LIVE (after 0047, 0079) | 0084 ZEDCS_V2_LIVE, ZED_SURVEILLANCE (after 0079, 0081-0083) | 0085 ZEDCS_V2_LIVE (after 0045) | 0086 ZEDCS_V2_LIVE, ZED_SURVEILLANCE (after 0078, 0080) | 0087 all three (after 0012) | 0088 all three | 0089 ZED_CONSULTANT (after 0020) | 0090 all three (after 0025) | 0091 ZEDCS_V2_LIVE | 0092 ZEDCS_V2_LIVE (after 0065) | 0093 ZED_SURVEILLANCE (after 0033) | 0094 all three (after 0017) | 0095 ZEDCS_V2_LIVE, ZED_CONSULTANT (after 0044) | 0096 all three (after 0088) | 0097 ZEDCS_V2_LIVE | 0098 all three | 0099 all three (after 0001) | 0100 ZEDCS_V2_LIVE, ZED_CONSULTANT (after 0098) | 0101 all three (after 0086) | 0102 ZED_SURVEILLANCE (after 0028, 0082) | 0103 ZEDCS_V2_LIVE, ZED_SURVEILLANCE | 0104 ZEDCS_V2_LIVE (after 0079) | 0105 ZEDCS_V2_LIVE (after 0026, 0062) | 0106 ZEDCS_V2_LIVE (after 0105) | 0107 ZEDCS_V2_LIVE (after 0106) | 0108 ZEDCS_V2_LIVE (after 0078, 0086) | 0109 all three (after 0061) | 0110 ZED_CONSULTANT (after 0089) | 0111 ZED_CONSULTANT | 0112 all three (ZED_CONSULTANT first) | 0113 all three (ZED_CONSULTANT first) | 0114 ZEDCS_V2_LIVE (after 0012, 0058) | 0115 all three (after 0087) | 0116 ZEDCS_V2_LIVE (after 0086, 0098) | 0117 ZEDCS_V2_LIVE (after 0078, 0116) | 0118 ZEDCS_V2_LIVE (after 0098) | 0119 ZEDCS_V2_LIVE | 0120 ZEDCS_V2_LIVE | 0121 ZEDCS_V2_LIVE, ZED_SURVEILLANCE | 0122 ZED_CONSULTANT | 0123 ZED_CONSULTANT | 0124 ZEDCS_V2_LIVE | 0125 ZED_SURVEILLANCE (after 0112) | 0126 all three (ZED_CONSULTANT after 0113) | 0127 ZEDCS_V2_LIVE (after 0101) | 0128 ZEDCS_V2_LIVE | 0129 ZEDCS_V2_LIVE | 0130 ZEDCS_V2_LIVE (after 0116, 0128), then ZED_SURVEILLANCE (0130_ratings_surveillance, after 0102) | 0131 ZEDCS_V2_LIVE | 0132 ZEDCS_V2_LIVE | 0133 ZEDCS_V2_LIVE, ZED_SURVEILLANCE (after 0039) | 0134 all three | 0135 ZED_CONSULTANT (after 0039) | 0136 ZEDCS_V2_LIVE, ZED_SURVEILLANCE | 0137 all three | 0138 all three (after 0101, 0127) | 0140 all three (main first; after 0098, 0116, 0117, 0130) | 0141 ZEDCS_V2_LIVE (after 0129) | 0142 ZEDCS_V2_LIVE (once, after 0048, 0049) | 0143 ZEDCS_V2_LIVE (after 0019, 0057, 0117) | 0144 ZED_CONSULTANT (after 0057, 0089, 0110) | 0145 ZED_CONSULTANT | 0146 ZED_CONSULTANT, ZED_SURVEILLANCE | 0147 ZED_SURVEILLANCE | 0148 ZED_CONSULTANT (once) | 0149 ZEDCS_V2_LIVE (after 0081, 0117) | 0150 ZEDCS_V2_LIVE (after 0092), ZED_SURVEILLANCE (0150_requirement_disable_surveillance, after 0093), ZED_CONSULTANT (0150_requirement_disable_consultancy, after 0113) | 0151 all three (after 0094) | 0152 main (after 0128) | 0153 main (after 0152) | 0155 ZEDCS_V2_LIVE (after 0129, 0141) | 0156 all three | 0157 all three (after 0012, 0061) | 0158 ZED_CONSULTANT, ZED_SURVEILLANCE | 0160 all three (after 0087) | 0161 ZEDCS_V2_LIVE (after 0140) | 0162 ZED_CONSULTANT (once, after 0101, 0138) | 0163 all three | 0164 ZEDCS_V2_LIVE (after 0051) | 0165 ZED_CONSULTANT | 0166 all three | 0167 all three (after 0101, 0127) | 0168 ZEDCS_V2_LIVE, ZED_CONSULTANT (after 0098) | 0169 ZED_CONSULTANT | 0170 ZEDCS_V2_LIVE, ZED_CONSULTANT (after 0098) | 0171 ZEDCS_V2_LIVE | 0172 ZEDCS_V2_LIVE (after 0065) | 0173 ZED_CONSULTANT | 0174 ZED_SURVEILLANCE (after 0066) | 0175 all three | 0176 all three | 0177 all three | 0178 ZEDCS_V2_LIVE (after 0130) | 0179 ZED_CONSULTANT, ZEDCS_V2_LIVE (after 0178) | 0180 ZEDCS_V2_LIVE, ZED_SURVEILLANCE | 0181 ZED_CONSULTANT (after 0039) | 0182 ZEDCS_V2_LIVE | 0183 ZEDCS_V2_LIVE (after 0182) | 0193 ZED_CONSULTANT | 0194 ZEDCS_V2_LIVE (after 0143) | 0195 ZEDCS_V2_LIVE (after 0041, 0046, 0112) | 0196 ZEDCS_V2_LIVE (after 0078) | 0197 ZEDCS_V2_LIVE (after 0116, 0183) | 0198 ZEDCS_V2_LIVE (after 0197) | 0203 ZEDCS_V2_LIVE, ZED_SURVEILLANCE | 0204 ZEDCS_V2_LIVE | 0205 ZEDCS_V2_LIVE (after 0046, 0079, 0186) | 0206 ZED_SURVEILLANCE (after 0196) | 0208 ZEDCS_V2_LIVE, ZED_SURVEILLANCE (after 0042, 0189) | 0210 ZED_SURVEILLANCE (after 0086, 0174) | 0211 ZED_SURVEILLANCE | 0212 ZED_SURVEILLANCE (after 0150, 0210) | 0213 ZED_SURVEILLANCE | 0214 ZEDCS_V2_LIVE (after 0208) | 0215 ZED_SURVEILLANCE (after 0130, 0140, 0212, 0213) | 0220 ZEDCS_V2_LIVE (after 0084, 0116, 0117) | 0230 ZEDCS_V2_LIVE (after 0196, 0205, 0208) | 0231 ZED_SURVEILLANCE (after 0213) | 0250 all three (after 0136, 0179) | 0251 ZEDCS_V2_LIVE (after 0130) | 0252 ZEDCS_V2_LIVE, ZED_SURVEILLANCE | 0253 ZEDCS_V2_LIVE (after 0151, 0204), ZED_SURVEILLANCE (0253_paid_copy_surveillance, after 0215), ZED_CONSULTANT (0253_paid_copy_consultancy, after 0113, 0151) | 0254 ZEDCS_V2_LIVE | 0255 ZEDCS_V2_LIVE (after 0172), ZED_SURVEILLANCE (after 0174) | 0256 all three | 0257 all three | 0258 ZEDCS_V2_LIVE, ZED_SURVEILLANCE (after 0140, 0161, 0215, 0220) | 0259 ZEDCS_V2_LIVE, ZED_SURVEILLANCE (after 0258) | 0260 ZED_CONSULTANT, ZEDCS_V2_LIVE (ZED_CONSULTANT first; after 0113, 0259) | 0261 all three (main first; after 0109, 0259, 0260) | 0262 ZEDCS_V2_LIVE, ZED_SURVEILLANCE (after 0086) | 0263 ZEDCS_V2_LIVE, ZED_SURVEILLANCE | 0264 ZEDCS_V2_LIVE, ZED_SURVEILLANCE (after 0263) | 0265 ZEDCS_V2_LIVE, ZED_SURVEILLANCE (after 0088, 0198, 0210) | 0266 ZEDCS_V2_LIVE (after 0128) | 0267 ZEDCS_V2_LIVE (after 0128) | 0268 ZEDCS_V2_LIVE (after 0183) | 0269 ZEDCS_V2_LIVE, ZED_SURVEILLANCE (after 0215, 0268) | 0270 all three (after 0151) | 0271 ZED_CONSULTANT (after 0253, 0270) | 0280 all three | 0295 all three (after 0077, 0189) | 0296 ZEDCS_V2_LIVE (after 0016, 0105)
         The run stops at the first migration that fails.
         Changed-only (2026-12-02): after a migration succeeds on a database, the SHA-256 of its file (line endings and
         BOM ignored) is kept on that database as an extended property V4_MigrationSha256:<file> (database level, no table).
         A later run skips a migration whose markers are all present and whose file is unchanged ("skipped (unchanged)").
         It runs when it is new to that database (no hash yet: the first run after this change runs everything once, as
         before), when its file changed, when its markers are missing, or when an earlier migration on the same database
         runs in this run (the order of the migrations is kept: a re-run earlier script may replace what a later one did).
         The hashes of the migrations about to run are cleared first and written again after each one succeeds, so a run
         that stops half way runs the rest next time. -RunAll runs every migration, as before.
      2. Fix scripts (database\fixes\<db>\*.sql), each in PREVIEW, which changes nothing. For every procedure a fix
         touches, the runner saves the live definition (live\<proc>.sql: the undo) and, where the script prints it,
         the new definition (new\<proc>.sql), so the DBA can diff them. Scripts without a full-definition printout
         (all but main 05-12, which have @PrintDefinitions) are reviewed by their pattern list (in the script)
         against the saved live definition.
         A fix runs in APPLY only when named in -ApplyFixes (exact names, no wildcards). Refused there:
           main/02_sp_get_user_details_master_passwords  unless -AtCutover (it breaks the old Udyami Bharat hand-over;
                                                           CUTOVER 2.1 step 0:50)
           msdb/01_report_profile_qci_mailbox            needs the mailbox password: run it in SSMS
           main/13_xp_cmdshell_report                    a report; to switch xp_cmdshell off, run it in SSMS
           consultancy/06a and 06b together              they are alternatives
         A failing fix (for example "live text differs from the reviewed copy") is marked and the run goes on.
      3. migrations\0003_mail_outbox.sql, only with -IncludeMailOutbox, last (CUTOVER 1.4 step 7). From then on the
         procedure mail of the old sites is queued for Zed.Jobs: run it only together with starting Zed.Jobs and
         switching the old SQL Agent jobs off (docs/JOBS.md "Before go-live").

    Logs go to -LogDir (default database\logs\cutover-<time>): one file per script and database, the fix review
    folders, and summary.txt / summary.json. The exit code is 0 only when every executed step succeeded.
    Passwords are never written: SQL authentication takes a PSCredential and hands the password to sqlcmd through
    the process environment.

.PARAMETER Server
    SQL Server instance. Default localhost\SQLEXPRESS.
.PARAMETER Credential
    SQL authentication (Get-Credential). Without it, Windows authentication.
.PARAMETER TrustServerCertificate
    Pass -C to sqlcmd (self-signed certificates, local and staging servers).
.PARAMETER Apply
    Execute the plan. Without it nothing runs.
.PARAMETER IncludeDistributedCache
    Include migration 0006 (only for Cache:SqlServerTable, more than one server per application).
.PARAMETER IncludeMailOutbox
    Include migration 0003 (with starting Zed.Jobs and switching the Agent jobs off).
.PARAMETER ApplyFixes
    Fix scripts to run in APPLY after their preview, e.g. 'main/05_mail_passwords','surveillance/04_photos_and_nc_history'.
.PARAMETER AtCutover
    Allows main/02_sp_get_user_details_master_passwords in -ApplyFixes.
.PARAMETER SkipMigrations
    Do not run migrations (for example to preview the fixes again).
.PARAMETER RunAll
    Run every migration even when its file is unchanged since it last succeeded on that database (the behaviour before
    2026-12-02). The migrations are safe to re-run; use it when a database may have been changed by hand.
.PARAMETER SkipFixes
    Do not run the fix scripts.
.PARAMETER LogDir
    Output folder.
.PARAMETER DatabasePrefix
    Run against a prefixed set (database\setup.ps1 -DatabasePrefix), e.g. ZEDV4_ for ZEDV4_ZEDCS_V2_LIVE, ... . Every
    script is run from a copy whose database names (USE, three-part names, DB_ID('X')) are mapped to the prefixed
    names (database\ZedDatabaseNames.ps1); the copies are kept under <LogDir>\scripts-as-run. The plan and the
    -ApplyFixes names stay logical (main/05_mail_passwords). Databases without the prefix are not touched.

.EXAMPLE
    .\deploy\Invoke-ZedDatabaseScripts.ps1 -Server PRODSQL01 -TrustServerCertificate
    Dry run: checks and plan.
.EXAMPLE
    .\deploy\Invoke-ZedDatabaseScripts.ps1 -Server PRODSQL01 -Apply
    Migrations, then every fix in PREVIEW with its review folders.
.EXAMPLE
    .\deploy\Invoke-ZedDatabaseScripts.ps1 -Server PRODSQL01 -Apply -SkipMigrations -ApplyFixes 'main/05_mail_passwords','main/06_payment_procedure_defects'
    Applies two reviewed fixes (each is previewed first and its live definitions saved).
#>
[CmdletBinding()]
param(
    [string]$Server = 'localhost\SQLEXPRESS',
    [System.Management.Automation.PSCredential]$Credential,
    [switch]$TrustServerCertificate,
    [switch]$Apply,
    [switch]$IncludeDistributedCache,
    [switch]$IncludeMailOutbox,
    [string[]]$ApplyFixes = @(),
    [switch]$AtCutover,
    [switch]$SkipMigrations,
    [switch]$RunAll,
    [switch]$SkipFixes,
    [string]$LogDir = '',
    [string]$DatabasePrefix = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$repo = Split-Path -Parent $here
$dbDir = Join-Path $repo 'database'
if (-not $LogDir) { $LogDir = Join-Path $dbDir ('logs\cutover-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
. (Join-Path $dbDir 'ZedDatabaseNames.ps1')
Test-ZedDatabasePrefix $DatabasePrefix
# The plan uses the logical names; sqlcmd gets the name on the instance.
function Phys([string]$db) { Get-ZedDatabaseName $db $DatabasePrefix }

$Main = 'ZEDCS_V2_LIVE'; $Cons = 'ZED_CONSULTANT'; $Surv = 'ZED_SURVEILLANCE'
$Zed = @($Main, $Cons, $Surv)
$Related = @('ZED_CENTER_AUDIT_PROFESSIONAL', 'ZED_CENTER_AUDIT_V2', 'ZED_IMPACT_ASSESSMENT', 'KAWACH', 'ZED_QUALITY_PROFESSIONAL')

# Migrations of CUTOVER 1.4, in order, with the objects that show whether they are applied.
$Migrations = @(
    @{ File = '0001_mobile_devices.sql';        Dbs = $Zed;      Markers = @('U:dbo.MobileDeviceBindings', 'U:dbo.MobileDeviceEvents') }
    @{ File = '0002_api_incentives_index.sql';  Dbs = @($Main);  Markers = @('I:dbo.ApiIncentives.IX_ApiIncentives_UdyamNo') }
    @{ File = '0004_job_runs.sql';              Dbs = @($Main);  Markers = @('U:dbo.V4JobRuns') }
    @{ File = '0005_password_hashes.sql';       Dbs = $Zed;      Markers = @('U:dbo.V4UserPasswords', 'P:dbo.SP_V4_GET_PASSWORD', 'P:dbo.SP_V4_SET_PASSWORD_HASH', 'P:dbo.SP_V4_PURGE_PLAIN_PASSWORDS') }
    @{ File = '0006_distributed_cache.sql';     Dbs = $Zed;      Markers = @('U:dbo.V4Cache'); Optional = 'IncludeDistributedCache' }
    @{ File = '0007_folder_rename.sql';         Dbs = @($Main);  Markers = @('U:dbo.V4FolderRenameResults', 'P:dbo.SP_V4_FOLDER_RENAME_PENDING', 'P:dbo.SP_V4_FOLDER_RENAME_RECORD') }
    @{ File = '0008_staff_password_reset.sql';  Dbs = $Zed;      Markers = @('U:dbo.V4PasswordResets', 'P:dbo.SP_V4_STAFF_RESET_ACCOUNT', 'P:dbo.SP_V4_STAFF_RESET_CREATE', 'P:dbo.SP_V4_STAFF_RESET_FIND', 'P:dbo.SP_V4_STAFF_RESET_USE') }
    @{ File = '0009_msme_password_reset.sql';   Dbs = @($Main);  Markers = @('P:dbo.SP_V4_MSME_RESET_ACCOUNT', 'P:dbo.SP_V4_MSME_RESET_FIND', 'P:dbo.SP_V4_MSME_RESET_USE', 'P:dbo.SP_V4_PURGE_LEGACY_RESET_CODES') }
    @{ File = '0010_app_sessions.sql';          Dbs = @($Cons);  Markers = @('U:dbo.V4AppSessions') }
    @{ File = '0011_settings.sql';              Dbs = $Zed;      Markers = @('U:dbo.V4Settings') }
    @{ File = '0012_sub_users.sql';             Dbs = $Zed;      Markers = @('U:dbo.V4SubUsers') }
    @{ File = '0013_login_events.sql';          Dbs = $Zed;      Markers = @('U:dbo.V4LoginEvents') }
    @{ File = '0014_msme_edit_history.sql';     Dbs = @($Main);  Markers = @('U:dbo.V4MsmeEditHistory') }
    @{ File = '0015_email_templates.sql';       Dbs = $Zed;      Markers = @('U:dbo.V4EmailTemplates') }
    @{ File = '0016_content_blocks.sql';        Dbs = $Zed;      Markers = @('U:dbo.V4ContentBlocks') }
    @{ File = '0017_app_forms.sql';             Dbs = $Zed;      Markers = @('U:dbo.V4AppFormFields', 'U:dbo.V4AppFormValues') }
    @{ File = '0018_smtp_servers.sql';          Dbs = $Zed;      Markers = @('U:dbo.V4SmtpServers') }
    @{ File = '0019_dashboard_analytics.sql';   Dbs = @($Main);  Markers = @('P:dbo.SP_V4_DASHBOARD_ANALYTICS') }
    @{ File = '0020_dashboard_analytics_consultancy.sql'; Dbs = @($Cons); Markers = @('P:dbo.SP_V4_DASHBOARD_ANALYTICS') }
    @{ File = '0021_dashboard_analytics_surveillance.sql'; Dbs = @($Surv); Markers = @('P:dbo.SP_V4_DASHBOARD_ANALYTICS') }
    @{ File = '0022_esg_checklist.sql';         Dbs = @($Main, $Surv); Markers = @('U:dbo.V4EsgChecklist') }
    @{ File = '0023_document_access.sql';       Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.MyDocuments.AccessRoles', 'COL:dbo.MyDocuments.VideoUrl', 'COL:dbo.MyDocuments.Description') }
    @{ File = '0024_special_regions.sql';       Dbs = @($Main);  Markers = @('COL:dbo.Districts.SubsidyAspirational', 'COL:dbo.States.SubsidyNer') }
    @{ File = '0025_sector_activity.sql';       Dbs = $Zed;      Markers = @('COL:dbo.Sectors.SectorType', 'C:dbo.CK_Sectors_SectorType') }
    @{ File = '0026_incentive_dashboard.sql';   Dbs = @($Main);  Markers = @('COL:dbo.Incentives.DisplayOn', 'COL:dbo.Incentives.CardHighlight', 'COL:dbo.Incentives.DashboardCard', 'C:dbo.CK_Incentives_DisplayOn') }
    @{ File = '0027_api_client_enabled.sql';    Dbs = @($Main);  Markers = @('COL:dbo.ApiClientTokens.IsEnabled', 'COL:dbo.ApiClientTokens.UpdatedOn') }
    @{ File = '0028_certification_levels.sql';  Dbs = @($Main, $Surv); Markers = @('COL:dbo.SectionTypes.CertNoFormat', 'COL:dbo.Sections.NicSectors', 'C:dbo.CK_SectionTypes_AssessmentMode') }
    @{ File = '0029_zedx_payment.sql';          Dbs = @($Main);  Markers = @('COL:dbo.Msme.IsZEDXPaymentDone', 'P:dbo.SP_V4_CERTIFICATION_PAID') }
    @{ File = '0030_app_form_applicability.sql'; Dbs = $Zed;     Markers = @('COL:dbo.V4AppFormFields.Levels', 'COL:dbo.V4AppFormFields.NicSectors') }
    @{ File = '0031_zedx_auto_allotment.sql';   Dbs = @($Main);  Markers = @('P:dbo.SP_V4_AUTO_ALLOT_AGENCY') }
    @{ File = '0032_level_surveillance_schedule.sql'; Dbs = @($Main); Markers = @('COL:dbo.SectionTypes.SurveillanceCount', 'P:dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE') }
    @{ File = '0033_level_surveillance.sql';    Dbs = @($Surv);  Markers = @('COL:dbo.Msme.IsZEDXPaymentDone', 'P:dbo.SP_V4_SURVEILLANCE_PAID') }
    @{ File = '0034_requirement_checkpoints.sql'; Dbs = @($Main, $Surv); Markers = @('COL:dbo.Requirements.Purpose', 'COL:dbo.Options.ActionsNeeded', 'COL:dbo.Evidences.OptionCode', 'COL:dbo.Evidences.SampleFile') }
    @{ File = '0035_consultancy_parameters.sql'; Dbs = @($Main);  Markers = @('COL:dbo.Sections.InConsultancy', 'C:dbo.CK_Sections_InConsultancy') }
    @{ File = '0036_surveillance_level_schedule.sql'; Dbs = @($Surv); Markers = @('COL:dbo.SectionTypes.SurveillanceCount', 'COL:dbo.SectionTypes.SurveillanceWithdrawAfterDays') }
    @{ File = '0037_level_surveillance_all_levels.sql'; Dbs = @($Main); Markers = @('COL:dbo.SectionTypes.SurveillanceAutoApply', 'COL:dbo.SectionTypes.SurveillanceSuspendRounds', 'COL:dbo.SectionTypes.SurveillanceScheduleFrom', 'P:dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE') }
    @{ File = '0038_surveillance_copy_bronze.sql'; Dbs = @($Surv); Markers = @('COL:dbo.SectionTypes.SurveillanceAutoApply', 'COL:dbo.SectionTypes.SurveillanceSuspendRounds', 'P:dbo.SP_V4_SURVEILLANCE_COPY_UNIT') }
    @{ File = '0039_checkpoint_answers.sql';     Dbs = $Zed;      Markers = @('COL:dbo.MsmeOptions.DaAnswer', 'COL:dbo.MsmeOptions.SaAnswer', 'COL:dbo.MsmeOptions.HhAnswer', 'COL:dbo.MsmeOptions.HhReview2') }
    @{ File = '0040_users_session_stamp.sql';   Dbs = $Zed;      Markers = @('COL:dbo.Users.SessionStamp') }
    # ZED_CONSULTANT first: main's and ZED_SURVEILLANCE's SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS call its function.
    @{ File = '0041_subsidy_categories.sql';    Dbs = @($Cons, $Main, $Surv); Markers = @('FN:dbo.FN_V4_SUBSIDY_CATEGORY') }
    # Changes only 0037's procedure: the marker is a text of its new definition.
    @{ File = '0042_level_surveillance_paid_and_skipped_steps.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE:S2 Payment Completed') }
    @{ File = '0043_site_evidence_checks.sql';  Dbs = @($Main, $Surv); Markers = @('COL:dbo.MsmeEvidences.SaAvailable', 'COL:dbo.MsmeEvidences.SaPhotoIds', 'COL:dbo.MsmeEvidences.SaAnsweredOn') }
    # Consultancy fees per level and "pay all at milestone 1": ZED_CONSULTANT first (0045's procedures call its functions).
    @{ File = '0044_consultancy_fee_schedule.sql'; Dbs = @($Cons); Markers = @('COL:dbo.AssessmentFee.PayAllAtMilestone1', 'COL:dbo.AssessmentFee.PayAllFrom', 'FN:dbo.FN_V4_PAY_ALL_AT_MILESTONE1', 'FN:dbo.FN_V4_STATE_HANDHOLDING_FEE', 'DEF:dbo.SP_MSME_ZERO_PAYMENT_DETAILS:FN_V4_PAY_ALL_AT_MILESTONE1') }
    @{ File = '0045_consultancy_fee_levels.sql'; Dbs = @($Main, $Surv); Markers = @('DEF:dbo.SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS:FN_V4_PAY_ALL_AT_MILESTONE1') }
    @{ File = '0046_recertification_fee_and_validity.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_MSME_GET_PAYMENT_DETAILS:@RecertFeeType', 'DEF:dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED:T.ValidityMonths', 'DEF:dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_RECERTIFICATION:T.ValidityMonths') }
    @{ File = '0047_certificate_validity.sql'; Dbs = $Zed; Markers = @('FN:dbo.FN_V4_VALIDITY_MONTHS', 'DEF:dbo.SP_API_GET_CERTIFIED_UNIT_DETAILS_BY_UDYAM:FN_V4_VALIDITY_MONTHS') }
    @{ File = '0048_first_surveillance_due_date.sql'; Dbs = @($Main); Markers = @('FN:dbo.FN_V4_FIRST_SURVEILLANCE_MONTHS', 'DEF:dbo.SP_MONITORING_DA_FINAL_SUBMIT:FN_V4_FIRST_SURVEILLANCE_MONTHS', 'DEF:dbo.SP_MONITORING_RA_FINAL_SUBMIT:FN_V4_FIRST_SURVEILLANCE_MONTHS') }
    # Runs once (a data change): the extended property it leaves is the marker.
    @{ File = '0049_first_surveillance_due_date_existing.sql'; Dbs = @($Main); Markers = @('EP:dbo.MsmeCertifications:V4_0049_FirstSurveDueDate') }
    @{ File = '0050_second_surveillance_due_date.sql'; Dbs = @($Main); Markers = @('FN:dbo.FN_V4_SECOND_SURVEILLANCE_MONTHS', 'DEF:dbo.SP_MONITORING_RA_FINAL_SUBMIT:FN_V4_SECOND_SURVEILLANCE_MONTHS', 'DEF:dbo.SP_VERIFY_QR_CODE:SecondSurveDueDate', 'EP:dbo.MsmeCertifications:V4_0050_SecondSurveDueDate') }
    @{ File = '0051_zed_id_format_and_invoices.sql'; Dbs = @($Main); Markers = @('SO:dbo.V4ZedIdManufacturingSequence', 'SO:dbo.V4ZedIdServicesSequence', 'SO:dbo.V4InvoiceManufacturingSequence', 'SO:dbo.V4InvoiceServicesSequence', 'FN:dbo.FN_V4_CERTIFICATE_SERIAL', 'DEF:dbo.SP_MSME_INSERT_UDYAM_DETAILS:V4ZedIdManufacturingSequence', 'DEF:dbo.SP_MONITORING_DA_FINAL_SUBMIT:FN_V4_CERTIFICATE_SERIAL', 'DEF:dbo.SP_MONITORING_RA_FINAL_SUBMIT:FN_V4_CERTIFICATE_SERIAL', 'DEF:dbo.SP_GENERATE_NEXT_ZED_INVOICE_NO:V4InvoiceManufacturingSequence', 'DEF:dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS:OUTPUT, @ZedId = @ZedId') }
    @{ File = '0052_invoice_numbers_by_sector.sql'; Dbs = @($Cons, $Surv); Markers = @('DEF:dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS:OUTPUT, @ZedId = @ZedId', 'DEF:dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO:OUTPUT, @ZedId = @ZedId') }
    @{ File = '0053_msme_find_accounts.sql';     Dbs = @($Main); Markers = @('P:dbo.SP_V4_MSME_FIND_ACCOUNTS') }
    @{ File = '0054_pledge_number_by_sector.sql'; Dbs = @($Main); Markers = @("DEF:dbo.SP_MSME_INSERT_UDYAM_DETAILS:concat(LEFT(@ZedId, 4),'_'") }
    @{ File = '0055_count_udyam_up_16_0001476.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('EP:dbo.SP_V4_DASHBOARD_ANALYTICS:V4_0055_TestUdyamCounted') }
    @{ File = '0056_requirement_video.sql';      Dbs = @($Main, $Surv); Markers = @('COL:dbo.Requirements.VideoUrl') }
    @{ File = '0057_login_scope.sql';            Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.Users.ScopeLevels', 'COL:dbo.Users.ScopeStates') }
    @{ File = '0058_dashboard_admin.sql';        Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.Users.ScreenAccess', 'EP:dbo.Users:V4_0058_DashboardAdmins') }
    @{ File = '0059_msme_dfo_area.sql';          Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.Users.ScopeDistricts', 'EP:dbo.Users:V4_0059_MsmeDfoArea') }
    @{ File = '0060_agency_level_allocation.sql'; Dbs = @($Main); Markers = @('COL:dbo.Users.ReasonForBlockZedx') }
    @{ File = '0061_user_block_history.sql';     Dbs = @($Main, $Cons, $Surv); Markers = @('U:dbo.UserBlockHistory') }
    @{ File = '0062_fa_round_robin.sql';         Dbs = @($Main); Markers = @('COL:dbo.FinancialAssistance.RejectedAgencies') }
    @{ File = '0063_auto_allotment_agency_levels.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_V4_AUTO_ALLOT_AGENCY:AllowZedxAssessments', 'DEF:dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD:AllowSilverAssessments') }
    @{ File = '0064_email_template_variants.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('EP:dbo.V4EmailTemplates:V4_0064_Variants') }
    @{ File = '0065_generic_certification_levels.sql'; Dbs = @($Main); Markers = @('COL:dbo.SectionTypes.QrDigit', 'FN:dbo.FN_V4_LEVEL_MODE', 'FN:dbo.FN_V4_LEVEL_QR_DIGIT', 'DEF:dbo.SP_V4_CERTIFICATION_PAID:V4_0065', 'DEF:dbo.SP_V4_AUTO_ALLOT_AGENCY:V4_0065') }
    @{ File = '0066_generic_certification_levels_surveillance.sql'; Dbs = @($Surv); Markers = @('DEF:dbo.FN_V4_LEVEL_MODE:V4_0066') }
    # Marker: the procedure only. A live text that differs prints a warning and must not roll the update back; the log says edited / already edited.
    @{ File = '0067_da_details_duplicate_parameters.sql'; Dbs = @($Main); Markers = @('P:dbo.SP_ASSESSMENT_DA_DETAILS') }
    @{ File = '0068_users_pan_no.sql';            Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.Users.PanNo') }
    # Marker: the column only (a copy leaves no object); the log says how many PANs were copied.
    @{ File = '0069_surveillance_users_pan_no.sql'; Dbs = @($Surv); Markers = @('COL:dbo.Users.PanNo') }
    @{ File = '0070_subsidy_category_switch.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.AssessmentFee.SubsidyOff', 'DEF:dbo.FN_V4_SUBSIDY_CATEGORY:V4_0070') }
    # Marker: the ticked-actions columns are nvarchar(max); the script itself fails if dbo.Options.ActionsNeeded is not.
    @{ File = '0071_checkpoint_actions_500.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('MAX:dbo.MsmeOptions.DaActions', 'MAX:dbo.MsmeOptions.SaActions', 'MAX:dbo.MsmeOptions.HhActions') }
    @{ File = '0072_assessment_flows.sql'; Dbs = @($Main, $Surv); Markers = @('COL:dbo.SectionTypes.AssessmentFlow', 'COL:dbo.SectionTypes.SurveillanceMode', 'COL:dbo.Users.AssessmentModes') }
    @{ File = '0073_remote_meeting_link.sql'; Dbs = @($Main); Markers = @('COL:dbo.MsmeCertifications.MeetingLink') }
    @{ File = '0074_skip_desktop.sql'; Dbs = @($Main); Markers = @('P:dbo.SP_V4_SKIP_DESKTOP') }
    @{ File = '0075_surveillance_onsite.sql'; Dbs = @($Surv); Markers = @('COL:dbo.MsmeCertifications.AssessmentVisit', 'P:dbo.SP_V4_SURVEILLANCE_ACCEPT_ONSITE') }
    @{ File = '0076_surveillance_attendance_checklist.sql'; Dbs = @($Surv); Markers = @('U:dbo.ZedDailyAttendance', 'P:dbo.SP_APP_SA_INSERT_DAILY_ATTENDANCE', 'U:dbo.CheckListReport') }
    # Invoice setup (Admin): main's invoice series from V4Settings; the finance procedures leave the test units to the portal.
    @{ File = '0077_invoice_setup.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('DEF:dbo.SP_API_FINANCE_GET_INVOICE_DETAILS:V4_0077_TEST_UNITS_IN_PORTAL') }
    # Every assessment flow for every level: the level's flow decides where a unit is certified (desktop or after the visit).
    @{ File = '0078_level_flows_routing.sql'; Dbs = @($Main, $Surv); Markers = @('FN:dbo.FN_V4_LEVEL_DESKTOP') }
    # The operational procedures read "certified" from the record (status 16, or 6 with its desktop number or a phase), not by the level's name.
    # SP_VERIFY_QR_CODE is edited in ZEDCS_V2_LIVE only; ZED_SURVEILLANCE is checked by its own edit (DbMarkers).
    @{ File = '0079_certified_by_record.sql'; Dbs = @($Main, $Surv); Markers = @('DEF:dbo.SP_VERIFY_QR_CODE:CASE WHEN C.CertificationStatus = 16 THEN C.SaCertificateNo ELSE C.DaCertificateNo END')
       DbMarkers = @{ $Surv = @('DEF:dbo.SP_AUTO_REJECT_BRONZE_SURVEILLANCE_BEFORE_EXPIRY:AND (S.CertificationStatus = 16 OR') } }
    # App Forms "Validation required": the assessor's check of an answer, and the NC the final submit raises on a Not valid one.
    @{ File = '0080_app_form_validation.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.V4AppFormFields.NeedsVerification', 'COL:dbo.V4AppFormValues.NcRound') }
    # The reports and dashboards read "certified" (and a level's stage) from the record too, not by the level's name (0079's later pass).
    @{ File = '0081_reports_certified_by_record.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_DASHBOARD_GET_DETAILS:AS V4Cert, CAST(CASE WHEN') }
    # A surveillance round takes main's certificate number and date from main's record by its status (16 site, 6 desktop), not by the level's name.
    @{ File = '0082_surveillance_certificate_by_record.sql'; Dbs = @($Surv); Markers = @('DEF:dbo.SP_MONITORING_DA_FINAL_SUBMIT:CASE WHEN CertificationStatus = 16 THEN SaCertificateNo ELSE DaCertificateNo END', 'DEF:dbo.SP_DA_GET_CERTIFICATE_DETAILS:CertificationStatus IN (6, 16)') }
    # The Andhra Pradesh partner API reads "certified" from the record (0079's rule): a Silver / Gold certified at the desktop is Certified.
    @{ File = '0083_partner_api_certified_by_record.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_API_GET_STATE_CERTIFIED_UNIT_DETAILS:THEN C.DaCertificateNo ELSE C.SaCertificateNo END AS CertificateNumber') }
    # "Certified" by the record: a phase counts only when certification gave it (not PENDING, the column's default, nor REJECTED); a unit at 6 with PENDING waits for its visit; a skipped desktop step counts as accepted (Assessment Monitoring lists it); the report joins the desktop assessor as a LEFT JOIN (a unit without a desktop step has a report).
    @{ File = '0084_certified_phase_pending.sql'; Dbs = @($Main, $Surv); Markers = @('DEF:dbo.SP_ASSESSMENT_ALLOT_LIST:AND ISNULL(P.CertificationPhase, ', 'DEF:dbo.SP_V4_SKIP_DESKTOP:DesktopAccepted = 1', 'DEF:dbo.SP_REPORT_GET_DETAILS:LEFT JOIN Users U ON (C.DesktopAssessorId = U.UserId)');
       DbMarkers = @{ $Surv = @('DEF:dbo.SP_AUTO_REJECT_BRONZE_SURVEILLANCE_BEFORE_EXPIRY:OR ISNULL(S.CertificationPhase, ', 'DEF:dbo.SP_REPORT_GET_DETAILS:LEFT JOIN Users U ON (C.DesktopAssessorId = U.UserId)') } }
    # The Andhra Pradesh state handholding fee of the unit's level (a Gold unit was shown Silver's state fee).
    @{ File = '0085_state_handholding_fee_level.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS:L.Certification = @Certification), Certification)') }
    # Each level's NC rounds and days (Admin): the final submits read them, and the auto-reject takes every level.
    @{ File = '0086_nc_rounds_days_by_level.sql'; Dbs = @($Main, $Surv); Markers = @('COL:dbo.SectionTypes.NcDays', 'DEF:dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT:FN_V4_NC_ROUNDS', 'DEF:dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT:FN_V4_NC_DAYS', 'DEF:dbo.SP_ASSESSMENT_DA_AUTO_REJECT:V4 0086');
       DbMarkers = @{ $Surv = @('COL:dbo.SectionTypes.NcDays', 'DEF:dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT:FN_V4_NC_ROUNDS', 'DEF:dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT:FN_V4_NC_DAYS') } }
    # The states and agencies an operation admin / agency sub-user may see.
    @{ File = '0087_sub_user_scope.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.V4SubUsers.ScopeStates', 'COL:dbo.V4SubUsers.ScopeAgencies') }
    # The ZED team's quality observations, the agencies' replies and their history (columns on AssessorComments).
    @{ File = '0088_quality_observations.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.AssessorComments.QoStatus', 'COL:dbo.AssessorComments.QoParentId') }
    @{ File = '0089_handholding_zedx.sql'; Dbs = @($Cons); Markers = @('DEF:dbo.SP_V4_DASHBOARD_ANALYTICS:V4_0089_ZEDX') }
    @{ File = '0090_sector_disable.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.Sectors.IsDisabled') }
    @{ File = '0091_incentive_zedx_activity.sql'; Dbs = @($Main); Markers = @('COL:dbo.Incentives.ApplicableForZEDX', 'COL:dbo.Incentives.ApplicableActivity') }
    @{ File = '0092_parameter_disable.sql'; Dbs = @($Main); Markers = @('COL:dbo.Sections.IsDisabled', 'DEF:dbo.SP_V4_CERTIFICATION_PAID:V4_0092') }
    @{ File = '0093_parameter_disable_surveillance.sql'; Dbs = @($Surv); Markers = @('COL:dbo.Sections.IsDisabled', 'DEF:dbo.SP_V4_SURVEILLANCE_PAID:V4_0093') }
    @{ File = '0094_app_form_repeating.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.V4AppFormFields.MaxItems') }
    @{ File = '0095_zero_amount_payment_record.sql'; Dbs = @($Main, $Cons); Markers = @('DEF:dbo.SP_MSME_ZERO_PAYMENT_DETAILS:PaymentType = ''ZeroAmount''') }
    @{ File = '0096_submission_checklists.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('EP:dbo.AssessorComments:V4_0096_SubmitChecklist') }
    @{ File = '0097_msme_notifications_seen.sql'; Dbs = @($Main); Markers = @('COL:dbo.Msme.NotificationsSeenOn') }
    @{ File = '0098_expenditure_monitoring.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('EP:dbo.MsmeCertifications:V4_0098_Expenditure') }
    @{ File = '0099_mobile_one_phone.sql';     Dbs = $Zed;      Markers = @('COL:dbo.MobileDeviceBindings.Make', 'COL:dbo.MobileDeviceBindings.AppVersion', 'COL:dbo.MobileDeviceBindings.FirstIp', 'COL:dbo.MobileDeviceEvents.ReleasedBy', 'COL:dbo.MobileDeviceEvents.Reason') }
    @{ File = '0100_expenditure_tax_details.sql'; Dbs = @($Main, $Cons); Markers = @('COL:dbo.Users.TaxGstin', 'COL:dbo.Users.TaxSubmittedOn', 'C:dbo.CK_Users_TaxDetails') }
    @{ File = '0101_tat_and_man_days.sql';     Dbs = @($Main, $Cons, $Surv); Markers = @('U:dbo.TatStatusDays', 'U:dbo.TatRelations') }
    @{ File = '0102_surveillance_other_agency.sql'; Dbs = @($Surv); Markers = @('DEF:dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY:V4_0102', 'DEF:dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS:SP_V4_SURVEILLANCE_NEXT_AGENCY', 'DEF:dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN:V4_0102', 'DEF:dbo.SP_ASSESSMENT_AGENCIES_TO_ALLOT:ISNULL(AllowBronzeSurveillance, 0) IN (0, 1)') }
    @{ File = '0103_allotment_rejection_reasons.sql'; Dbs = @($Main, $Surv); Markers = @('COL:dbo.MsmeCertifications.RejectionReasonId', 'COL:dbo.MsmeCertifications.RejectionRemarks', 'COL:dbo.MsmeCertifications.RejectedAgencies') }
    @{ File = '0104_my_documents_one_row_per_level.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_MSME_GET_MY_DOCUMENTS:AS V4OneRow') }
    @{ File = '0105_incentive_schemes.sql';      Dbs = @($Main); Markers = @('COL:dbo.Incentives.SchemeJson', 'COL:dbo.FinancialAssistance.SchemeCode', 'COL:dbo.FinancialAssistance.FormAnswers', 'COL:dbo.Users.SchemeVerification') }
    @{ File = '0106_incentive_onsite.sql';       Dbs = @($Main); Markers = @('COL:dbo.Users.AgencyKind', 'COL:dbo.AgencyUserStates.Districts', 'COL:dbo.FinancialAssistance.OnsiteAgencyId', 'COL:dbo.FinancialAssistance.VisitStartedOn', 'EP:dbo.Users:V4_0106_OnsiteAssessorsApp') }
    @{ File = '0107_incentive_desktop_agencies.sql'; Dbs = @($Main); Markers = @('EP:dbo.Users:V4_0107_SchemeDesktop') }
    @{ File = '0108_level_requirement_texts.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_RECOVER_MISSING_MSME_PARAMETERS_DATA:/*V4_0108*/', 'DEF:dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT:/*V4_0108*/', 'EP:dbo.MsmeRequirements:V4_0108_TextsRepaired') }
    @{ File = '0109_user_account_history.sql';   Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.UserBlockHistory.Details', 'DEF:dbo.CK_UserBlockHistory_Action:PasswordLink') }
    @{ File = '0110_handholding_dashboard_milestones.sql'; Dbs = @($Cons); Markers = @('DEF:dbo.SP_V4_DASHBOARD_ANALYTICS:/*V4_0110*/') }
    @{ File = '0111_handholding_milestone1_allotment.sql'; Dbs = @($Cons); Markers = @('COL:dbo.PaymentGatewayTransactions.AssistedCoId', 'COL:dbo.MsmePaymentInfo.AssistedCoId', 'COL:dbo.MsmeCertifications.CoAllotType', 'C:dbo.CK_MsmeCertifications_CoAllotType') }
    # Fee sets by date of effect: ZED_CONSULTANT first (main's and ZED_SURVEILLANCE's procedures read its new columns).
    @{ File = '0112_fee_date_of_effect.sql'; Dbs = @($Cons, $Main, $Surv); Markers = @('COL:dbo.AssessmentFee.EffectiveFrom', 'COL:dbo.AssessmentFee.EffectiveTo', 'DEF:dbo.SP_MSME_GET_PAYMENT_DETAILS:/*V4_0112*/') }
    # Consultancy's own questionnaire: ZED_CONSULTANT first (main's and ZED_SURVEILLANCE's procedures read its new tables).
    @{ File = '0113_consultancy_questionnaire.sql'; Dbs = @($Cons, $Main, $Surv); Markers = @('DEF:dbo.SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS:/*V4_0113*/')
       DbMarkers = @{ $Cons = @('U:dbo.Sections', 'U:dbo.Evidences', 'DEF:dbo.SP_MSME_ZERO_PAYMENT_DETAILS:/*V4_0113*/', 'DEF:dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO:/*V4_0113*/') } }
    # The incentive screens are the Incentives Master Admin's only: the main Master Admin's Operation Admins lose their ticks.
    @{ File = '0114_incentive_screens_to_incentives_admin.sql'; Dbs = @($Main); Markers = @('EP:dbo.V4SubUsers:V4_0114_IncentiveScreens') }
    # Operation Admins saved with every agency ticked see every agency (the ones added later too).
    @{ File = '0115_sub_user_every_agency.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('EP:dbo.V4SubUsers:V4_0115_EveryAgency') }
    # Workflow review (2026-11-27): automatic allotment by flow permission, states, sectors and PO; double final submit; the NC
    # closure job; send back at any number of NC rounds; re-allotment after the desktop stage keeps the desktop assessor.
    @{ File = '0116_workflow_review_fixes.sql'; Dbs = @($Main); Markers = @('DEF:dbo.FN_V4_AGENCY_ELIGIBLE:V4 0116', 'DEF:dbo.SP_V4_AUTO_ALLOT_AGENCY:V4 0116',
       'DEF:dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN:FN_V4_AGENCY_ELIGIBLE', 'DEF:dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD:V4 0116',
       'DEF:dbo.SP_APP_MSME_FINAL_SUBMIT:ISNULL(CertificationStatus, 1) <= 1', 'DEF:dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR:V4 0116: the last round',
       'DEF:dbo.SP_ASSESSMENT_DA_AUTO_REJECT:V4 0116', 'DEF:dbo.SP_ASSESSMENT_ALLOT_TO_AGENCY:V4 0116') }
    # Each case keeps the assessment flow it started with (2026-11-27): MsmeCertifications.AssessmentFlow, the case-flow readers.
    @{ File = '0117_case_keeps_its_flow.sql'; Dbs = @($Main); Markers = @('COL:dbo.MsmeCertifications.AssessmentFlow', 'FN:dbo.FN_V4_CASE_DESKTOP',
       'DEF:dbo.SP_APP_MSME_FINAL_SUBMIT:FN_V4_LEVEL_FLOW', 'DEF:dbo.SP_V4_DA_FINAL_SUBMIT:FN_V4_CASE_DESKTOP', 'DEF:dbo.SP_V4_SKIP_DESKTOP:FN_V4_CASE_FLOW',
       'DEF:dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR:FN_V4_FLOW_DESKTOP', 'DEF:dbo.FN_V4_AGENCY_ELIGIBLE:V4 0117') }
    # Expenditure (2026-11-27): cases counted 'Completed' before their visit and not yet invoiced are counted again.
    @{ File = '0118_expenditure_recount.sql'; Dbs = @($Main); Markers = @('EP:dbo.MsmeCertifications:V4_0118_ExpenditureRecount') }
    # One registration per Udyam plant, also when two arrive at the same moment (2026-11-27).
    @{ File = '0119_registration_one_per_plant.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_MSME_INSERT_UDYAM_DETAILS:V4 0119') }
    # 2026-11-28: the Remote Assessment form's site photo (Admin -> App Forms, msme.remoteAssessment) on the unit's selfie row.
    @{ File = '0120_remote_site_photo.sql'; Dbs = @($Main); Markers = @('COL:dbo.MsmeSelfies.SitePhotoPath') }
    # 2026-12-01: the send backs, re-allocations and NC step backs written only to BackendChangesHistory, copied into MsmeHistory.
    @{ File = '0121_case_history_backfill.sql'; Dbs = @($Main, $Surv); Markers = @('EP:dbo.MsmeHistory:V4_0121_CaseHistoryBackfill') }
    # 2026-12-01: a Consultant Organisation rejects a milestone by an Admin-listed reason (Admin -> Rejection Reasons, Consultancy).
    @{ File = '0122_consultancy_rejection_reasons.sql'; Dbs = @($Cons); Markers = @('COL:dbo.MsmeCertifications.RejectionReasonId', 'COL:dbo.MsmeCertifications.RejectionRemarks', 'COL:dbo.MsmeCertifications.RejectedAgencies') }
    # 2026-12-01: the milestone 3 Owner Video Byte (ZED Consultant app): the owner's name and designation on the milestone's row.
    @{ File = '0123_owner_video_byte.sql'; Dbs = @($Cons); Markers = @('COL:dbo.MsmeCertifications.OwnerName', 'COL:dbo.MsmeCertifications.OwnerDesignation') }
    # 2026-12-03: a certification level open to Manufacturing or Services units only (Administration -> Certification Levels).
    @{ File = '0124_level_open_to.sql'; Dbs = @($Main); Markers = @('COL:dbo.SectionTypes.OpenTo') }
    # 2026-12-03: the surveillance fee per surveillance round (Admin -> Master -> Payments, Surveillance portal).
    @{ File = '0125_surveillance_fee_per_round.sql'; Dbs = @($Surv); Markers = @('COL:dbo.AssessmentFee.SurveillanceNo', 'DEF:dbo.SP_MSME_GET_PAYMENT_DETAILS:/*V4_0125*/') }
    # 2026-12-03: a questionnaire parameter's "Shown as" number (Admin -> Masters -> Parameters), display only; the code stays the key.
    @{ File = '0126_parameter_shown_as.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.Sections.ShownAs') }
    # 2026-12-03: the incentive TAT per scheme (Module on the TAT rows) and who may view the TAT dashboard, with its data scope (dbo.Users).
    @{ File = '0127_tat_dashboard.sql'; Dbs = @($Main); Markers = @('COL:dbo.TatStatusDays.Module', 'COL:dbo.TatRelations.Module', 'COL:dbo.Users.DashboardAccess', 'COL:dbo.Users.DashboardStates') }
    # 2026-12-03: the Feedback module (feedback at key steps, anytime feedback / suggestion / complaint tickets), main database only.
    @{ File = '0128_feedback.sql'; Dbs = @($Main); Markers = @('U:dbo.FeedbackSteps', 'U:dbo.FeedbackDue', 'U:dbo.FeedbackResponses', 'U:dbo.FeedbackSubjects', 'U:dbo.FeedbackCategories', 'U:dbo.FeedbackTickets', 'U:dbo.FeedbackTicketReplies') }
    # 2026-12-03: the MIS module: goals, indicators, targets, owners, owner-entered values, notes and frozen monthly snapshots (plain dbo tables), with the starting list.
    @{ File = '0129_mis_targets.sql'; Dbs = @($Main); Markers = @('U:dbo.MisGoals', 'U:dbo.MisOwners', 'U:dbo.MisIndicators', 'U:dbo.MisTargets', 'U:dbo.MisEntries', 'U:dbo.MisNotes', 'U:dbo.MisSnapshots', 'U:dbo.MisSnapshotValues') }
    # 2026-12-03: the Ratings module (monthly ratings, supervisor stars, a complaint's entity, ratings in the round robins; off by default).
    @{ File = '0130_ratings.sql'; Dbs = @($Main); Markers = @('U:dbo.RatingWeights', 'U:dbo.RatingMeasures', 'U:dbo.RatingScores', 'U:dbo.RatingSupervisorScores',
       'COL:dbo.FeedbackTickets.AboutUserId', 'P:dbo.SP_V4_RATINGS_FREEZE', 'DEF:dbo.SP_V4_AUTO_ALLOT_AGENCY:V4_0130', 'DEF:dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN:V4_0130',
       'DEF:dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD:V4_0130') }
    @{ File = '0130_ratings_surveillance.sql'; Dbs = @($Surv); Markers = @('P:dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED',
       'DEF:dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY:SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED', 'DEF:dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN:V4_0130',
       'DEF:dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS:V4_0130') }
    # 2026-12-03: MSME registration's contact person (name, designation, mobile, e-mail) as columns on dbo.Msme.
    @{ File = '0131_registration_contact_person.sql'; Dbs = @($Main); Markers = @('COL:dbo.Msme.ContactPersonName', 'COL:dbo.Msme.ContactPersonDesignation',
       'COL:dbo.Msme.ContactPersonMobile', 'COL:dbo.Msme.ContactPersonEmail', 'COL:dbo.MsmeDeletedRecords.ContactPersonEmail') }
    # 2026-12-03: Admin -> Questionnaire's "Ask in MSME app" tick of each evidence (dbo.Evidences.AskInApp).
    @{ File = '0132_evidence_ask_in_app.sql'; Dbs = @($Main); Markers = @('COL:dbo.Evidences.AskInApp') }
    # 2026-12-04: the ZED SA app's own answers (the web review cannot raise an app Partial / No to Yes).
    @{ File = '0133_site_app_answers.sql'; Dbs = @($Main, $Surv); Markers = @('COL:dbo.MsmeOptions.SaAppAnswer', 'COL:dbo.MsmeRequirements.SaAppConformance') }
    # 2026-12-04: the punch selfie face check (registered photo on dbo.Users, the result on each attendance row).
    @{ File = '0134_face_check.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.Users.FaceFeature', 'COL:dbo.Users.FacePhotoPath');
       DbMarkers = @{ $Main = @('COL:dbo.Users.FaceFeature', 'COL:dbo.ZedDailyAttendance.FaceStatus'); $Surv = @('COL:dbo.Users.FaceFeature', 'COL:dbo.ZedDailyAttendance.FaceStatus');
                      $Cons = @('COL:dbo.Users.FaceFeature', 'COL:dbo.ConsultantDailyAttendance.FaceStatus') } }
    # 2026-12-04: the ZED Consultant app's own checkpoint answers (the milestone page cannot raise an app Partial / No to Yes).
    @{ File = '0135_handholding_app_answers.sql'; Dbs = @($Cons); Markers = @('COL:dbo.MsmeOptions.HhAppAnswer', 'COL:dbo.MsmeOptions.HhAppReview1', 'COL:dbo.MsmeOptions.HhAppReview2') }
    # 2026-12-04: the agency acceptance window (accept or reject within N days, reminders, re-allotment on expiry) as columns of the
    # legacy tables, and its start date in dbo.V4Settings (first run only).
    @{ File = '0136_agency_acceptance_window.sql'; Dbs = @($Main, $Surv); Markers = @('COL:dbo.MsmeCertifications.AgencyWindowAgency',
       'COL:dbo.MsmeCertifications.AgencyWindowFrom', 'COL:dbo.MsmeCertifications.LapsedAgencies', 'COL:dbo.Users.AcceptanceLapses', 'COL:dbo.SectionTypes.AgencyAcceptDays') }
    # 2026-12-04: one editing window per case: the edit lease on the case row (and on a co-consultant's allotment row, consultancy).
    @{ File = '0137_edit_lease.sql'; Dbs = @($Main, $Surv, $Cons); Markers = @('COL:dbo.MsmeCertifications.EditLeaseUserId', 'COL:dbo.MsmeCertifications.EditLeaseToken',
       'COL:dbo.MsmeCertifications.EditLeaseUntil')
       DbMarkers = @{ $Cons = @('COL:dbo.MsmeCertifications.EditLeaseUserId', 'COL:dbo.MsmeCertifications.EditLeaseToken', 'COL:dbo.MsmeCertifications.EditLeaseUntil',
       'COL:dbo.AllotedCoAssessors.EditLeaseUserId', 'COL:dbo.AllotedCoAssessors.EditLeaseToken', 'COL:dbo.AllotedCoAssessors.EditLeaseUntil') } }
    # 2026-12-05: starting TAT days for every level (main, surveillance, handholding) and incentive scheme that has none
    # (zedv3 had days for main Bronze only), once; the Admin edits them in Administration -> TAT.
    @{ File = '0138_level_tat_days.sql'; Dbs = @($Main, $Surv, $Cons); Markers = @('EP:dbo.TatStatusDays:V4_0138_LevelTatDays')
       DbMarkers = @{ $Main = @('EP:dbo.TatStatusDays:V4_0138_LevelTatDays', 'EP:dbo.TatStatusDays:V4_0138_IncentiveTatDays') } }
    # 2026-12-05: Administration -> Data health's "Is test record" tick (dbo.Users / dbo.PurchaseOrders.IsTestRecord), left out of the
    # automatic allotment (main's FN_V4_AGENCY_ELIGIBLE / FN_V4_AGENCY_PO_STOPPED, surveillance's SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED).
    @{ File = '0140_test_records.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.Users.IsTestRecord');
       DbMarkers = @{ $Main = @('COL:dbo.Users.IsTestRecord', 'COL:dbo.PurchaseOrders.IsTestRecord', 'DEF:dbo.FN_V4_AGENCY_ELIGIBLE:V4 0140', 'DEF:dbo.FN_V4_AGENCY_PO_STOPPED:V4 0140');
                      $Cons = @('COL:dbo.Users.IsTestRecord', 'COL:dbo.PurchaseOrders.IsTestRecord');
                      $Surv = @('COL:dbo.Users.IsTestRecord', 'DEF:dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED:V4_0140') } }
    # 2026-12-05: the MIS module's review meetings (MoM / ATR), programme cards and the owners' monthly links (plain dbo tables), with the starting list.
    @{ File = '0141_mis_meetings_cards.sql'; Dbs = @($Main); Markers = @('U:dbo.MisMeetings', 'U:dbo.MisActions', 'U:dbo.MisActionOwners', 'U:dbo.MisCards',
       'U:dbo.MisCardIndicators', 'U:dbo.MisOwnerLinks', 'EP:dbo.MisCardIndicators:V4_0141_CardsSeeded') }
    # 2026-12-05: every current Bronze certificate's surveillance due date from today's Bronze setting, once (older ones
    # were due July 2028); each date is then edited on Registered MSMEs.
    @{ File = '0142_bronze_surveillance_due_dates.sql'; Dbs = @($Main); Markers = @('EP:dbo.MsmeCertifications:V4_0142_BronzeSurveDueDate') }
    # 2026-12-05 (Operation Admin audit): the dashboard of a scoped login matches its states by name too and counts only its
    # agencies' applications (SP_V4_DASHBOARD_ANALYTICS @ScopeStateNames, @ScopeAgencies).
    @{ File = '0143_dashboard_scope_agencies.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_V4_DASHBOARD_ANALYTICS:@ScopeAgencies') }
    # 2026-12-06 (Consultancy Master Admin audit): 0143 for the Consultancy dashboard: an operation admin limited to some consultant
    # organisations counts only their cases (SP_V4_DASHBOARD_ANALYTICS @ScopeStateNames, @ScopeAgencies).
    @{ File = '0144_consultancy_dashboard_scope_agencies.sql'; Dbs = @($Cons); Markers = @('DEF:dbo.SP_V4_DASHBOARD_ANALYTICS:@ScopeAgencies') }
    # 2026-12-06: the TAT and MIS dashboard ticks of the Consultancy Master Admin (0127's Users.DashboardAccess / DashboardStates).
    @{ File = '0145_consultancy_dashboard_access.sql'; Dbs = @($Cons); Markers = @('COL:dbo.Users.DashboardAccess', 'COL:dbo.Users.DashboardStates') }
    @{ File = '0146_login_date_default.sql'; Dbs = @($Cons, $Surv); Markers = @('D:dbo.DF_UserLoginsWeb_CreatedDate') }
    # 2026-12-06 (Surveillance audit): the TAT and MIS dashboard ticks of the Surveillance Master Admin (0145 for ZED_SURVEILLANCE).
    @{ File = '0147_surveillance_dashboard_access.sql'; Dbs = @($Surv); Markers = @('COL:dbo.Users.DashboardAccess', 'COL:dbo.Users.DashboardStates') }
    # 2026-12-07 (the user): no Reject in the handholding quality check; the cases it archived go back to the CO quality check (runs once).
    @{ File = '0148_restore_rejected_handholding.sql'; Dbs = @($Cons); Markers = @('EP:dbo.MsmeCertifications:V4_0148_RestoreRejectedHandholding') }
    # 2026-12-08 (the user, STATUS-NAMESv2): the Excel reports and the agency status mail name main's statuses as the staff pages
    # (dbo.FN_V4_STATUS_NAME, Admin -> Texts first); a report whose live definition differs is listed and left as it is.
    @{ File = '0149_status_names_in_reports.sql'; Dbs = @($Main); Markers = @('FN:dbo.FN_V4_STATUS_NAME') }
    # 2026-12-09: a requirement can be disabled (left out of applications paid from then on); the paid procedures keep the
    # markers of 0092 / 0093 (V4_0092, V4_0093), and run after them.
    @{ File = '0150_requirement_disable.sql'; Dbs = @($Main); Markers = @('COL:dbo.Requirements.IsDisabled', 'DEF:dbo.SP_V4_CERTIFICATION_PAID:V4_0150') }
    @{ File = '0150_requirement_disable_surveillance.sql'; Dbs = @($Surv); Markers = @('COL:dbo.Requirements.IsDisabled', 'DEF:dbo.SP_V4_SURVEILLANCE_PAID:V4_0150') }
    @{ File = '0150_requirement_disable_consultancy.sql'; Dbs = @($Cons); Markers = @('COL:dbo.Requirements.IsDisabled') }
    @{ File = '0151_app_form_conditions.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.V4AppFormFields.WhenField', 'COL:dbo.V4AppFormFields.WhenEquals', 'COL:dbo.V4AppFormFields.MaxLength', 'COL:dbo.V4AppFormFields.MinValue', 'COL:dbo.V4AppFormFields.MaxValue') }
    @{ File = '0152_feedback_forms.sql'; Dbs = @($Main); Markers = @('U:dbo.FeedbackFormFields', 'COL:dbo.FeedbackResponses.Answers') }
    @{ File = '0153_feedback_added_forms.sql'; Dbs = @($Main); Markers = @('COL:dbo.FeedbackSteps.TriggerStatus', 'COL:dbo.FeedbackSteps.DeletedBy', 'I:dbo.FeedbackSteps.UX_FeedbackSteps_Trigger') }
    @{ File = '0155_mis_improvements.sql'; Dbs = @($Main); Markers = @('COL:dbo.MisIndicators.Direction', 'COL:dbo.MisSnapshotValues.Base', 'COL:dbo.MisActions.IndicatorId', 'EP:dbo.MisIndicators:V4_0155_LowerIsBetter', 'EP:dbo.MisIndicators:V4_0155_CertsInZed', 'EP:dbo.MisCards:V4_0155_CardsSeeded') }
    # 2026-12-09: the desktop assessor's proof of an exemption from the remote / site assessment (verification URL, screenshots).
    @{ File = '0156_exemption_proof.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.MsmeSections.ExemptionUrl', 'COL:dbo.MsmeSections.ExemptionRemarks', 'COL:dbo.MsmeSections.ExemptionScreenshots', 'COL:dbo.MsmeSections.ExemptedBy', 'COL:dbo.MsmeSections.ExemptedOn', 'COL:dbo.MsmeSections.ExemptionWithdrawnBy', 'COL:dbo.MsmeSections.ExemptionWithdrawnOn') }
    # 2026-12-10: a duration for every staff block (7 days ... 1 year, until a date, lifetime); automatic unblock when it ends.
    @{ File = '0157_block_duration.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.Users.BlockedUntil', 'COL:dbo.V4SubUsers.BlockedUntil', 'COL:dbo.UserBlockHistory.BlockedUntil', 'COL:dbo.UserBlockHistory.BlockPeriod') }
    # 2026-12-10: V4Settings.SettingValue nvarchar(max) on Consultancy and Surveillance (nvarchar(400) there: the Admin's reason lists could not be saved).
    @{ File = '0158_settings_value_max.sql'; Dbs = @($Cons, $Surv); Markers = @('MAX:dbo.V4Settings.SettingValue') }
    # 2026-12-10: a sub-user's sector (Manufacturing / Services) and levels, within its owner's (Staff → Operation Admins / Sub-Users).
    @{ File = '0160_sub_user_sector_levels.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.V4SubUsers.ScopeSector', 'COL:dbo.V4SubUsers.ScopeLevels') }
    @{ File = '0161_po_required.sql'; Dbs = @($Main); Markers = @('DEF:dbo.FN_V4_AGENCY_PO_STOPPED:Expenditure.PoRequired.Main') }
    @{ File = '0162_handholding_tat_defaults.sql'; Dbs = @($Cons); Markers = @('EP:dbo.TatStatusDays:V4_0162_HandholdingTatDays') }
    # 2026-12-13 (code review): the desktop assessor's rejection reason kept whole (the procedure cut it to 100 characters).
    @{ File = '0163_da_rejection_reason.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('DEF:dbo.SP_ASSESSMENT_REJECT_UNIT_FOR_DA_VERIFICATION:V4 0163') }
    @{ File = '0164_settings_value_max_main.sql'; Dbs = @($Main); Markers = @('MAX:dbo.V4Settings.SettingValue') }
    # 2026-12-13 (Admin audit follow-up): consultancy technologies of a unit's sector matched by the NIC code (SP_TECHNOLOGIES_GET_LIST).
    @{ File = '0165_consultancy_technologies_by_sector_code.sql'; Dbs = @($Cons); Markers = @('DEF:dbo.SP_TECHNOLOGIES_GET_LIST:V4_0165') }
    # 2026-12-14: the desktop assessor's "eligible for higher level certification" Yes / No at the final submit.
    @{ File = '0166_eligible_for_higher_level.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.MsmeCertifications.EligibleForHigherLevel') }
    # 2026-12-15: Handholding TAT days per milestone (dbo.TatStatusDays.Milestone, part of the primary key; 0 = every milestone).
    @{ File = '0167_tat_days_per_milestone.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.TatStatusDays.Milestone', 'C:dbo.CK_TatStatusDays_Milestone') }
    # 2026-12-15 (Purchase orders side panel): the PO copy (PDF) and remarks of a purchase order.
    @{ File = '0168_purchase_order_copy_remarks.sql'; Dbs = @($Main, $Cons); Markers = @('COL:dbo.PurchaseOrders.PoFile', 'COL:dbo.PurchaseOrders.Remarks') }
    # 2026-12-15 (procedure review): SP_CONSULTANCY_UPDATE_COLUMN_VALUE no longer builds SQL from @Id / the value (injection).
    @{ File = '0169_update_column_value_injection.sql'; Dbs = @($Cons); Markers = @('EP:dbo.MsmeRequirementBullets:V4_0169_UpdateColumnValue') }
    # 2026-12-15 (invoice flow fixes): every upload and review of a monthly invoice (JSON on the legacy table).
    @{ File = '0170_expenditure_invoice_review_log.sql'; Dbs = @($Main, $Cons); Markers = @('COL:dbo.ExpenditureInvoices.ReviewLog') }
    # 2026-12-15 (the user): the days to review a partial rejection before the portal rejects it, per level (Certification Levels).
    @{ File = '0171_partial_rejection_review_days.sql'; Dbs = @($Main); Markers = @('COL:dbo.SectionTypes.PartialRejectDays') }
    # 0172-0174 (2026-12-15, procedure review, approved): the reviewed database\fixes scripts that matter for V4, run in APPLY
    # on every deploy (pattern edits; a second run finds them in place). 0175 drops unused copies and procedures that no
    # longer compile; 0176 indexes the legacy heaps on ZedId / UserId and the agency / assessor / state / Udyam / PAN lookups
    # (key + creation-order column); 0177 adds SP_V4_INDEX_MAINTENANCE, run weekly by Zed.Jobs (Jobs:IndexMaintenance).
    @{ File = '0172_reviewed_fixes_main.sql'; Dbs = @($Main); Markers = @('EP:dbo.Users:V4_0172_ReviewedFixes') }
    @{ File = '0173_reviewed_fixes_consultancy.sql'; Dbs = @($Cons); Markers = @('EP:dbo.Users:V4_0173_ReviewedFixes') }
    @{ File = '0174_reviewed_fixes_surveillance.sql'; Dbs = @($Surv); Markers = @('EP:dbo.Users:V4_0174_ReviewedFixes') }
    @{ File = '0175_drop_copied_and_broken_procedures.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('EP:dbo.Users:V4_0175_DroppedCopies') }
    @{ File = '0176_core_table_indexes.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('I:dbo.MsmeCertifications.IX_MsmeCertifications_ZedId', 'I:dbo.Users.IX_Users_UserId', 'I:dbo.MsmeCertifications.IX_MsmeCertifications_CertificationBodyUserId') }
    @{ File = '0177_index_maintenance_procedure.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('P:dbo.SP_V4_INDEX_MAINTENANCE') }
    # 0178 (2026-12-15): the approved rating changes: minimum cases per type, the cases of a month, the new measures.
    @{ File = '0178_rating_measures.sql'; Dbs = @($Main); Markers = @('COL:dbo.RatingWeights.MinimumCases', 'COL:dbo.RatingScores.CaseCount') }
    # 0179 (2026-12-15): the acceptance window of 0136 for the Consultant Organisations (Consultancy), and its rating measure on main.
    @{ File = '0179_co_acceptance_window.sql'; Dbs = @($Cons, $Main); Markers = @('EP:dbo.Users:V4_0179_CoAcceptance') }
    @{ File = '0180_evidence_validation_sync.sql'; Dbs = @($Main, $Surv); Markers = @('EP:dbo.MsmeEvidences:V4_0180_ValidationSync') }
    @{ File = '0181_review_action_status.sql'; Dbs = @($Cons); Markers = @('COL:dbo.MsmeOptions.HhReview1Done', 'COL:dbo.MsmeOptions.HhReview2Done') }
    # 0182 (2026-12-15): a Bronze case's NC is read from the stage that raised it (desktop or visit, never linked), so a visit's NC
    # can be answered from the ZED MSME app.
    @{ File = '0182_bronze_site_nc_reply.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_APP_MSME_INSERT_REQUIREMENT:V4 0182 own stage', 'DEF:dbo.SP_APP_MSME_INSERT_PRODUCT_INFO:V4 0182 own stage', 'DEF:dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE:V4 0182 own stage') }
    # 0183 (2026-12-16): a Bronze case with a visit closes its site exterior NC: the app lists the visit's 'No', the unit's reply
    # (MsmePhotos) gets the visit lead's Yes / No and a 'No' keeps the NC open.
    @{ File = '0183_bronze_visit_site_exterior.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_ASSESSMENT_RA_UPDATE_SITE_EXTERIOR:V4 0183 site exterior', 'DEF:dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT:V4 0183 site exterior', 'DEF:dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE:V4 0183 site exterior', 'DEF:dbo.SP_APP_MSME_INSERT_SITE_EXTERIOR:V4 0183 site exterior') }
    # 0184-0186 (2026-12-16): the old portal's rules missing in V4 main (schema of 15-12-2026): IsEligibleForFinancial (stopped by a
    # suspension / withdrawal / expiry, benefits kept while handholding runs, back with a new certificate), the PAN and TAN corrections,
    # the old FA option re-opened only without an open claim, the latest-certification sync and the regenerate list for V4 ZED IDs.
    @{ File = '0184_live_financial_flag_and_tan.sql'; Dbs = @($Main); Markers = @('COL:dbo.MsmeBasicInformation.IsEligibleForFinancial', 'COL:dbo.ManualUpdatePaymentDetails.OldTanNumber', 'FN:dbo.fn_IsHandholdingInProgress') }
    @{ File = '0185_live_rules_main.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_MESE_UPDATE_PAN:V4 0185 PAN', 'DEF:dbo.SP_FINANCIAL_ASSISTANCE_FINAL_AUBMIT:V4 0185 open claim', 'DEF:dbo.SP_NEFT_UPDATE_TRANSACTION_STATUS:V4 0185 open claim', 'DEF:dbo.SP_JOB_FOR_UPDATE_LATEST_CERTIFICATION:V4 0185 consultancy copy', 'DEF:dbo.SP_GET_RE_GENERATE_CERTIFICATE_LIST:V4 0185 own rows') }
    @{ File = '0186_live_merges_main.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_SUSPENSION:V4 0186 handholding', 'DEF:dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_WITHDRAW:V4 0186 handholding', 'DEF:dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED:V4 0186 handholding', 'DEF:dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE:V4 0186 handholding', 'DEF:dbo.SP_MONITORING_RA_FINAL_SUBMIT:V4 0186 financial', 'DEF:dbo.SP_V4_RA_FINAL_SUBMIT:V4 0186 financial', 'DEF:dbo.SP_V4_DA_FINAL_SUBMIT:V4 0186 financial', 'DEF:dbo.SP_MOVING_CERTIFIED_MSME_TO_CONSULTANCY:V4 0186 open claim', 'DEF:dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO:V4 0186 TAN') }
    # 2026-12-16: the old portal's consultancy validations that still apply (C4 TAN correction, C8 user IDs past 9999).
    @{ File = '0187_live_rules_consultancy.sql'; Dbs = @($Cons); Markers = @('COL:dbo.ManualUpdatePaymentDetails.OldTanNumber', 'DEF:dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO:V4 0187 TAN', 'DEF:dbo.SP_INSERT_USER:V4 0187 IDs') }
    # 2026-12-16: new agency / assessor IDs keep every digit past 9999 on main and surveillance (as 0187 on consultancy).
    @{ File = '0188_user_ids_past_9999.sql'; Dbs = @($Main, $Surv); Markers = @('DEF:dbo.SP_INSERT_USER:V4 0188 IDs') }
    # 2026-12-16: the surveillance database's gaps against live (S1-S5): financial flag on surveillance results, TAN correction,
    # ERP receipt of manual updates (all three databases), two report columns.
    @{ File = '0189_live_rules_surveillance.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.ManualUpdatePaymentDetails.OldTanNumber', 'DEF:dbo.SP_API_FINANCE_GET_RECEIPT_DETAILS:V4 0189 ERP');
       DbMarkers = @{ $Surv = @('DEF:dbo.SP_MONITORING_DA_FINAL_SUBMIT:V4 0189 financial', 'DEF:dbo.SP_MONITORING_RA_FINAL_SUBMIT:V4 0189 financial', 'DEF:dbo.SP_MONITORING_REJECT_FINAL_SUBMIT:V4 0189 financial', 'DEF:dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO:V4 0189 TAN', 'DEF:dbo.SP_DYNAMIC_REPORT_LIST_OF_REJECTED_MSME:V4 0189 report', 'DEF:dbo.SP_DYNAMIC_REPORT_LIST_OF_PAYMENT_RECEIVED:V4 0189 report') } }
    # 2026-12-16: the Payment Received report (surveillance, handholding) had TransactionDate twice; the number is TransactionDateNum.
    @{ File = '0190_payment_report_one_date.sql'; Dbs = @($Cons, $Surv); Markers = @('DEF:dbo.SP_DYNAMIC_REPORT_LIST_OF_PAYMENT_RECEIVED:V4 0190') }
    # 2026-12-16: Silver and Gold handholding as one flow (stepper, Gold's single-row reads, the level accepted, TU at milestone 3
    # for every level, ZED-X milestone pages).
    @{ File = '0191_handholding_levels_aligned_main.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_CONSULTANCY_APP_MSME_STATUS:V4 0191 handholding', 'DEF:dbo.SP_MONITORING_RA_APPLICANT_ACCEPTANCE:V4 0191 accept', 'DEF:dbo.SP_MSME_GET_DETAILS:V4 0191 ZED-X milestones') }
    # 2026-12-16: the unit may reject a handholding milestone (OTP, the Admin's reasons, a remark); the last rejection on the milestone's row.
    @{ File = '0192_milestone_applicant_rejection.sql'; Dbs = @($Cons); Markers = @('COL:dbo.MsmeCertifications.ApplicantRejectedOn', 'COL:dbo.MsmeCertifications.ApplicantRejectReasonIds', 'COL:dbo.MsmeCertifications.ApplicantRejectReasons', 'COL:dbo.MsmeCertifications.ApplicantRejectRemarks') }
    # 2026-12-17: the sync check of handholding milestones 2 and 3 leaves out the requirements done before; co-consultants as a list;
    # milestone 1's action plan, technology intervention, rationale and days needed for Partial / No requirements only.
    @{ File = '0193_handholding_sync_check.sql'; Dbs = @($Cons); Markers = @('DEF:dbo.SP_SA_APP_CHECK_STATUS:V4 0193', 'DEF:dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT:V4 0193 HAP') }
    # 2026-12-17: an agency's / assessor's dashboard counts its own cases only (tiles), and its cards count as the Master Admin's.
    @{ File = '0194_dashboard_own_cases.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_V4_DASHBOARD_ANALYTICS:V4 0194') }
    @{ File = '0195_rejected_unit_full_fee.sql'; Dbs = @($Main); Markers = @('DEF:dbo.V4_FEE_ROWS:V4 0195', 'DEF:dbo.SP_MSME_GET_PAYMENT_DETAILS:V4 0195', 'DEF:dbo.SP_MSME_GET_PAYMENT_DETAILS:V4 0195 renewal', 'DEF:dbo.SP_MSME_PAYMENT_BASIC_DETAILS:V4 0195', 'DEF:dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS:V4 0195', 'DEF:dbo.SP_MSME_ZERO_PAYMENT_DETAILS:V4 0195') }
    # 2026-12-17: a certified level ends every lower level's certificate (ZED-X as Silver / Gold), main and surveillance.
    @{ File = '0196_zedx_upgrades_lower_levels.sql'; Dbs = @($Main); Markers = @('P:dbo.SP_V4_UPGRADE_LOWER_LEVELS', 'DEF:dbo.SP_V4_DA_FINAL_SUBMIT:V4 0196', 'DEF:dbo.SP_V4_RA_FINAL_SUBMIT:V4 0196') }
    # 2026-12-17: a partial rejection keeps its last NC round (no "NC 6"): the final submits, the NC closure job, the send back from NC 1.
    @{ File = '0197_partial_rejection_keeps_last_round.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR:V4 0197 last round') }
    # 2026-12-17: NcCount 6 stays the partial rejection marker (undoes 0197's first version), the NC closure job's history line says partial rejection.
    @{ File = '0198_partial_rejection_nc6_and_history.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_ASSESSMENT_DA_AUTO_REJECT:V4 0198 partial rejection line') }
    # 2026-12-17: the Bronze certificate and report show the case's assessment agency (blank before; '' for an old Bronze without one).
    @{ File = '0203_bronze_certificate_agency.sql'; Dbs = @($Main, $Surv); Markers = @('DEF:dbo.SP_DA_GET_CERTIFICATE_DETAILS:V4 0203', 'DEF:dbo.SP_RA_GET_CERTIFICATE_DETAILS:V4 0203') }
    # 2026-12-17 (the user): a paid level's application is made at the payment (SP_V4_PAID_APPLICATION), and the paid units without one get it.
    @{ File = '0204_paid_level_application.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_V4_PAID_APPLICATION:V4 0204') }
    # 2026-12-17 (renewal review): renewal opens for every level (Bronze too); every level expires on its validity, the renewal copy too.
    @{ File = '0205_renewal_every_level.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_RECERTIFICATION:V4 0205 renewal', 'DEF:dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED:V4 0205') }
    @{ File = '0206_surveillance_zedx_upgrade.sql'; Dbs = @($Surv); Markers = @('DEF:dbo.SURVEILLANCE_REJECTION_UPGRADED_MAINSYSTEM:V4 0206') }
    # 2026-12-18: the surveillance payment gate reads a certified level by its status and number (6 or 16), not by its name (Bronze after a visit).
    @{ File = '0207_surveillance_payment_certified_rule.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_SURVEILLANCE_MSME_GET_PAYMENT_STATUS:V4 0207') }
    # 2026-12-18 (certificate verification page): the reason of a suspension / withdrawal, kept with each phase change by its writers.
    @{ File = '0208_certificate_status_reason.sql'; Dbs = @($Main, $Surv); Markers = @('COL:dbo.CertificationPhaseChangeHistory.Reason', 'DEF:dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE:V4 0208')
       DbMarkers = @{ $Surv = @('DEF:dbo.SP_MONITORING_REJECT_FINAL_SUBMIT:V4 0208') } }
    # 2026-12-18 (Admin review S1): the surveillance NC deadline from Admin (round due dates, NC days); partial rejection only for an open NC; repair.
    @{ File = '0210_surveillance_nc_deadline.sql'; Dbs = @($Surv); Markers = @('FN:dbo.FN_V4_SURVEILLANCE_NC_CAP', 'DEF:dbo.SP_MSME_PAYMENT_GATEWAY_DETAILS:V4 0210', 'DEF:dbo.SP_ASSESSMENT_DA_AUTO_REJECT:V4 0210', 'DEF:dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT:V4 0210') }
    # 2026-12-18 (Admin review V2): an open Bronze surveillance is closed before expiry by the level's validity, not 3 years.
    @{ File = '0211_bronze_surveillance_expiry_validity.sql'; Dbs = @($Surv); Markers = @('DEF:dbo.SP_AUTO_REJECT_BRONZE_SURVEILLANCE_BEFORE_EXPIRY:V4 0211') }
    # 2026-12-18 (Admin review): a zero-amount surveillance round gets the paid round's questionnaire rules (disable, assessed again, NIC).
    @{ File = '0212_surveillance_questionnaire_rules.sql'; Dbs = @($Surv); Markers = @('DEF:dbo.SP_V4_SURVEILLANCE_PAID:V4 0212', 'DEF:dbo.SP_MSME_ZERO_PAYMENT_DETAILS:V4 0212') }
    # 2026-12-18 (Admin review S7): surveillance rounds 3 to 5 numbered on the certificates, staff lists and reports.
    @{ File = '0213_surveillance_round_numbers.sql'; Dbs = @($Surv); Markers = @('FN:dbo.FN_V4_SURVEILLANCE_ROUND_NAME', 'DEF:dbo.SP_RA_GET_CERTIFICATE_DETAILS:FN_V4_SURVEILLANCE_ROUND', 'DEF:dbo.SP_MONITORING_GET_LIST:FN_V4_SURVEILLANCE_ROUND') }
    # 2026-12-18 (Admin review S2/S3/S6/S9/S10): rounds 3-5 payable; next round after a desktop (6) round, no fixed 3 months; due dates from Admin; no late burst.
    @{ File = '0214_surveillance_rounds_admin.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_MSME_GET_DETAILS:V4 0214', 'DEF:dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE:V4 0214') }
    # 2026-12-18 (Admin review; the user: "follow the admin as set"): each surveillance round keeps the Admin's surveillance mode of its
    # payment (MsmeCertifications.AssessmentFlow); the procedures route by the round, not by the name Bronze.
    @{ File = '0215_surveillance_round_mode.sql'; Dbs = @($Surv); Markers = @('COL:dbo.MsmeCertifications.AssessmentFlow', 'EP:dbo.MsmeCertifications:V4_0215_RoundFlows', 'DEF:dbo.SP_V4_SURVEILLANCE_PAID:V4 0215', 'DEF:dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED:V4 0215', 'DEF:dbo.SP_ASSESSMENT_ALLOT_LIST:V4 0215', 'DEF:dbo.SP_MONITORING_GET_LIST:V4 0215', 'DEF:dbo.SP_MONITORING_SEND_BACK_TO_ASSESSOR:V4 0215', 'DEF:dbo.SP_REPORT_GET_DETAILS:V4 0215', 'DEF:dbo.SP_VERIFY_QR_CODE:V4 0215', 'DEF:dbo.SP_MONITORING_RA_FINAL_SUBMIT:V4 0215', 'DEF:dbo.SP_ASSESSMENT_AGENCIES_TO_ALLOT:V4 0215', 'DEF:dbo.SP_MOVING_ONE_STEP_BACK_OF_NC:V4 0215') }
    @{ File = '0220_case_flow_not_level_name.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_REPORT_GET_DETAILS:V4 0220', 'DEF:dbo.SP_MOVING_ONE_STEP_BACK_OF_NC:V4 0220', 'DEF:dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD:V4 0220', 'DEF:dbo.SP_MONITORING_DA_FINAL_SUBMIT:V4 0220') }
    # 2026-12-18 (Admin review V1/V8): one validity rule (FN_V4_CERTIFICATE_STATUS: date + the level's months, phase for suspended/withdrawn); stale EXPIRED flags cleared; the expiry job on the same rule.
    @{ File = '0230_certificate_validity_rule.sql'; Dbs = @($Main); Markers = @('DEF:dbo.FN_V4_CERTIFICATE_STATUS:V4 0230', 'DEF:dbo.SP_V4_CLEAR_STALE_EXPIRED:V4 0230', 'DEF:dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED:V4 0230') }
    # 2026-12-18 (Admin review V3): the surveillance "List Of ZED Registered MSME" report expires a certificate on its level's validity, not after 3 years.
    @{ File = '0231_surveillance_report_validity.sql'; Dbs = @($Surv); Markers = @('DEF:dbo.SP_DYNAMIC_REPORT_LIST_OF_REGISTERED_MSME:V4 0231') }
    # 2026-12-18 (Admin review N3/N2): a rejected unit re-applying at any level (ZED-X, added levels) pays the full fee, no subsidy, no reward.
    @{ File = '0240_rejected_full_fee_every_level.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_MSME_GET_PAYMENT_DETAILS:V4 0240') }
    # 2026-12-18 (settings review): the Allot list's red "Reallot" rows after the level's acceptance window (Admin), not a fixed 72 hours.
    @{ File = '0250_allot_list_acceptance_days.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('DEF:dbo.FN_V4_AGENCY_ACCEPT_DAYS:V4 0250', 'DEF:dbo.SP_ASSESSMENT_ALLOT_LIST:V4 0250') }
    # 2026-12-18 (settings review, flows N2): a round-robin allotment's agency mail is the portal's (the Admin's template and window).
    @{ File = '0251_auto_allotment_mail_by_portal.sql'; Dbs = @($Main); Markers = @('COL:dbo.AgencyAllotmentHistory.MailPending', 'DEF:dbo.SP_SEND_MAIL_AUTO_ALLOT_AGENCY_ROUND_ROBIN:V4 0251') }
    # 2026-12-18 (flows N1): the TAT clock of "SA scheduled" and "Desktop verification" starts at the allotment / first DA answer.
    @{ File = '0252_status_date_at_allotment.sql'; Dbs = @($Main, $Surv); Markers = @('DEF:dbo.SP_ASSESSMENT_ACCEPT_UNIT_FOR_SA:V4 0252', 'DEF:dbo.SP_ASSESSMENT_DA_UPDATE_EVIDENCES:V4 0252') }
    # 2026-12-19 (the user: "Whatever I am adding in between will not be applicable for the application paid"): a case keeps the Admin's
    # actions needed, evidence ties, site tour sections and App Forms fields of its payment (copied at payment; cases paid before: once).
    @{ File = '0253_paid_copy.sql'; Dbs = @($Main); Markers = @('COL:dbo.MsmeOptions.PaidActionsNeeded', 'COL:dbo.MsmeEvidences.PaidOptionCode', 'COL:dbo.MsmeCertifications.PaidSiteTour', 'COL:dbo.MsmeCertifications.PaidAppForms', 'P:dbo.SP_V4_PAID_COPY', 'EP:dbo.MsmeCertifications:V4_0253_PaidCopy') }
    @{ File = '0253_paid_copy_surveillance.sql'; Dbs = @($Surv); Markers = @('COL:dbo.MsmeOptions.PaidActionsNeeded', 'COL:dbo.MsmeEvidences.PaidOptionCode', 'COL:dbo.MsmeCertifications.PaidSiteTour', 'COL:dbo.MsmeCertifications.PaidAppForms', 'P:dbo.SP_V4_PAID_COPY', 'DEF:dbo.SP_V4_SURVEILLANCE_PAID:V4 0253', 'EP:dbo.MsmeCertifications:V4_0253_PaidCopy') }
    @{ File = '0253_paid_copy_consultancy.sql'; Dbs = @($Cons); Markers = @('COL:dbo.MsmeOptions.PaidActionsNeeded', 'COL:dbo.MsmeEvidences.PaidOptionCode', 'COL:dbo.MsmeCertifications.PaidSiteTour', 'COL:dbo.MsmeCertifications.PaidAppForms', 'P:dbo.SP_V4_PAID_COPY', 'EP:dbo.MsmeCertifications:V4_0253_PaidCopy') }
    # 2026-12-19 (security review M-08): the partner API groups a partner may call (NULL = every group, as before).
    @{ File = '0254_api_client_groups.sql'; Dbs = @($Main); Markers = @('COL:dbo.ApiClientTokens.AllowedApiGroups') }
    # 2026-12-19 (security audit H-07): SP_GET_USER_DETAILS no longer writes the typed password of a failed sign-in into FailedLogins; old rows blanked.
    @{ File = '0255_failed_logins_no_password.sql'; Dbs = @($Main, $Surv); Markers = @('DEF:dbo.SP_GET_USER_DETAILS:V4 0255') }
    # 0256 (2026-12-19, security audit M-15, L-18, L-19): settings history, audit tables protected from the app roles, jobs role apart.
    @{ File = '0256_audit_protection.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('U:dbo.V4SettingsHistory', 'DEF:dbo.TR_V4Settings_History:V4 0256', 'P:dbo.SP_V4_PROTECT_AUDIT_TABLES') }
    # 0257 (2026-12-19, security audit L-20): the old system's named users without a login dropped.
    @{ File = '0257_drop_legacy_named_users.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('EP:dbo.Users:V4_0257_LegacyUsers') }
    # 0258 (2026-12-20, the user: a Manufacturing-only Master Admin's agencies still got Services units): an agency's sector is its own
    # narrowed by its creator's (FN_V4_AGENCY_SECTOR / FN_V4_AGENCY_SERVES) in the round robins of main and of surveillance.
    @{ File = '0258_agency_sector_by_creator.sql'; Dbs = @($Main, $Surv);
       Markers = @('DEF:dbo.FN_V4_AGENCY_SECTOR:V4 0258', 'DEF:dbo.FN_V4_AGENCY_SERVES:V4 0258', 'DEF:dbo.FN_V4_UNIT_CATEGORY:V4 0258', 'DEF:dbo.FN_V4_AGENCY_ELIGIBLE:V4 0258',
                   'DEF:dbo.SP_V4_AUTO_ALLOT_AGENCY:V4 0258', 'DEF:dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN:V4 0258', 'DEF:dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD:V4 0258');
       DbMarkers = @{ $Surv = @('DEF:dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED:V4 0258') } }
    # 0259 (2026-12-20, the user: "If owner is not there, then how can employee work?"): the whole owner chain, live: an agency's creator
    # (active, sector, states, levels) and an assessor's agency (active, states, sector, level allowed, its creator) cover every new case.
    @{ File = '0259_owner_chain_limits.sql'; Dbs = @($Main, $Surv);
       Markers = @('DEF:dbo.FN_V4_UNIT_LEVEL:V4 0259', 'DEF:dbo.FN_V4_CREATOR_COVERS:V4 0259', 'DEF:dbo.FN_V4_AGENCY_COVERS:V4 0259', 'DEF:dbo.FN_V4_OWNER_COVERS:V4 0259',
                   'DEF:dbo.FN_V4_AGENCY_ELIGIBLE:V4 0259', 'DEF:dbo.SP_V4_AUTO_ALLOT_AGENCY:V4 0259', 'DEF:dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN:V4 0259',
                   'DEF:dbo.SP_MSME_AUTO_ALLOT_AGENCY_ROUND_ROBIN_SILVER_GOLD:V4 0259');
       DbMarkers = @{ $Surv = @('DEF:dbo.FN_V4_UNIT_CATEGORY:V4 0259', 'DEF:dbo.FN_V4_CREATOR_COVERS:V4 0259', 'DEF:dbo.FN_V4_AGENCY_COVERS:V4 0259',
                                'DEF:dbo.FN_V4_OWNER_COVERS:V4 0259', 'DEF:dbo.SP_V4_SURVEILLANCE_NEXT_AGENCY_RATED:V4 0259') } }
    # 0260 (2026-12-20): the same owner chain in handholding: a CO's creator (the Consultancy Master Admin: active, sector, states,
    # levels) and a consultant's CO (active, states, NIC sectors, its creator); milestones 2 and 3 keep the CO only while it is covered.
    @{ File = '0260_consultancy_owner_chain.sql'; Dbs = @($Cons, $Main);
       Markers = @('DEF:dbo.FN_V4_UNIT_CATEGORY:V4 0260', 'DEF:dbo.FN_V4_CREATOR_COVERS:V4 0260', 'DEF:dbo.FN_V4_AGENCY_COVERS:V4 0260', 'DEF:dbo.FN_V4_OWNER_COVERS:V4 0260',
                   'DEF:dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS:V4 0260', 'DEF:dbo.SP_MSME_MANUAL_UPDATE_PAYMENT_GATEWAY_DETAILS_WITH_INFO:V4 0260',
                   'DEF:dbo.SP_MSME_ZERO_PAYMENT_DETAILS:V4 0260');
       DbMarkers = @{ $Main = @('DEF:dbo.SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS:V4 0260') } }
    # 0261 (2026-12-21, the user chose option B): a single-sector Master Admin "blocking" an agency that serves both sectors stops only
    # its sector's new cases (Users.{Sector}Stopped*); FN_V4_OWNER_COVERS (main, surveillance) leaves the stopped agency out of them.
    @{ File = '0261_agency_sector_stop.sql'; Dbs = @($Main, $Surv, $Cons);
       Markers = @('COL:dbo.Users.ManufacturingStoppedOn', 'COL:dbo.Users.ServicesStoppedUntil', 'COL:dbo.Users.ServicesStopReason',
                   'DEF:dbo.CK_UserBlockHistory_Action:SectorStopped', 'DEF:dbo.FN_V4_AGENCY_STOPPED:V4 0261', 'DEF:dbo.FN_V4_OWNER_COVERS:V4 0261');
       DbMarkers = @{ $Cons = @('COL:dbo.Users.ManufacturingStoppedOn', 'COL:dbo.Users.ServicesStoppedUntil', 'COL:dbo.Users.ServicesStopReason',
                                'DEF:dbo.CK_UserBlockHistory_Action:SectorStopped', 'DEF:dbo.FN_V4_AGENCY_STOPPED:V4 0261') } }
    # 0262 (2026-12-21, the user: "I am not able to do the final submit"): the site final submit no longer asks for OFI comments
    # (no OFI box on the site page since 2026-12-16, the new ZED SA app sends none); ZED_CONSULTANT keeps its check.
    @{ File = '0262_site_submit_no_ofi.sql'; Dbs = @($Main, $Surv); Markers = @('DEF:dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT:V4 0262') }
    # 0263 (2026-12-21, the approved ZED MSME app NC design): the unit replies per raised checkpoint: its comment on the round's
    # checkpoint row (MsmeOptions.MsmeReply / MsmeRepliedOn) and the checkpoint of each reply photo (MsmePhotos / SaRequirementPhotos.OptionCode).
    @{ File = '0263_nc_checkpoint_replies.sql'; Dbs = @($Main, $Surv);
       Markers = @('COL:dbo.MsmeOptions.MsmeReply', 'COL:dbo.MsmeOptions.MsmeRepliedOn', 'COL:dbo.MsmePhotos.OptionCode', 'COL:dbo.SaRequirementPhotos.OptionCode') }
    # 0264 (2026-12-22, the approved NC review design): which file of the unit's NC reply the reviewing assessor opened (per file),
    # so a checkpoint's conformance opens only after every file of its reply was opened.
    @{ File = '0264_nc_reply_viewed.sql'; Dbs = @($Main, $Surv);
       Markers = @('COL:dbo.MsmeEvidences.NcViewedBy', 'COL:dbo.MsmeEvidences.NcViewedOn', 'COL:dbo.MsmePhotos.NcViewedBy', 'COL:dbo.MsmePhotos.NcViewedOn',
                   'COL:dbo.SaRequirementPhotos.NcViewedBy', 'COL:dbo.SaRequirementPhotos.NcViewedOn') }
    # 0265 (2026-12-22, the user: "Till the clearance of the case, it could not be rejected"): the NC closure job leaves a case with an
    # major / critical ZED quality observation not yet closed at its NC round (FN_V4_QO_HOLDS); the portal holds the other rejections itself.
    @{ File = '0265_observation_holds_rejection.sql'; Dbs = @($Main, $Surv); Markers = @('FN:dbo.FN_V4_QO_HOLDS', 'DEF:dbo.SP_ASSESSMENT_DA_AUTO_REJECT:V4 0265') }
    # 0266 (2026-12-22, the approved MSME Feedback design): each feedback item keeps the stage it was asked at (the case's status
    # and its name then), for the unit's "Feedback you gave" list.
    @{ File = '0266_feedback_stage.sql'; Dbs = @($Main); Markers = @('COL:dbo.FeedbackDue.StageStatus', 'COL:dbo.FeedbackDue.StageName') }
    # 0267 (2026-12-22, the user: "Please do not put 'Not Now' button. Keep listed in his login."): feedback put off before is
    # waiting again (Skipped -> Pending).
    @{ File = '0267_feedback_no_not_now.sql'; Dbs = @($Main); Markers = @('EP:dbo.FeedbackDue:V4_0267_NoNotNow') }
    # 0268 (2026-12-23, the user: "I am not able to see any site exterior picture. Then why it is showing?"): the app's NC close asks for
    # site exterior photos only where the app lists them (a case with a visit: the visit's 'No', not the desktop's).
    @{ File = '0268_nc_close_visit_site_exterior.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT:V4 0268 site exterior') }
    # 0269 (2026-12-23, the user: "follow the admin rules ... everywhere"): the NC list, replies, close and review go by the case's own flow.
    @{ File = '0269_nc_by_case_flow.sql'; Dbs = @($Main, $Surv);
       DbMarkers = @{ $Main = @('DEF:dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE:V4 0269 own flow', 'DEF:dbo.SP_ASSESSMENT_DA_DETAILS_NC:V4 0269 own flow', 'DEF:dbo.SP_APP_MSME_INSERT_SITE_EXTERIOR:V4 0269 own flow', 'DEF:dbo.SP_APP_MSME_INSERT_PRODUCT_INFO:V4 0269 own flow', 'DEF:dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT:V4 0269 own flow', 'DEF:dbo.SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT:V4 0269 own flow');
                    $Surv = @('DEF:dbo.SP_APP_MSME_GET_NC_DETAILS_BY_TYPE:V4 0269 own flow', 'DEF:dbo.SP_APP_MSME_INSERT_PRODUCT_INFO:V4 0269 own flow', 'DEF:dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT:V4 0269 own flow', 'DEF:dbo.SP_ASSESSMENT_RA_UPDATE_SITE_EXTERIOR:V4 0269 own flow', 'DEF:dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT:V4 0269 own flow', 'DEF:dbo.SP_APP_CHECK_DATA_SYNC_FINAL_SUBMIT:V4 0269 own flow') } }
    # 0270, 0271 (2026-12-23): App Forms sections on / off / added, fields of one milestone, savings in the case study.
    @{ File = '0270_app_form_sections.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.V4AppFormFields.Milestones', 'COL:dbo.V4AppFormFields.CaseStudy', 'COL:dbo.V4AppFormFields.CaseStudyBetter', 'COL:dbo.V4AppFormFields.CaseStudyFigure') }
    @{ File = '0271_app_form_milestones.sql'; Dbs = @($Cons); Markers = @('COL:dbo.V4AppFormValues.Milestone', 'DEF:dbo.FN_V4_PAID_APP_FORMS_AT:V4 0271', 'DEF:dbo.SP_V4_PAID_COPY:V4 0271') }
    # 0272 (2026-12-24, the user: "fix it"): the three Ministry reports whose procedures were missing.
    @{ File = '0272_ministry_reports.sql'; Dbs = @($Main); Markers = @('P:dbo.SP_DYNAMIC_REPORT_LIST_OF_CERTIFIED_UNITS_MINISTRY', 'P:dbo.SP_DYNAMIC_REPORT_LIST_OF_REGISTERED_UNITS_MINISTRY_UPTO_2025_26', 'P:dbo.SP_DYNAMIC_REPORT_LIST_OF_REGISTERED_UNITS_MINISTRY_FROM_2026_27') }
    # 0273 (2026-12-24, the user: "clear it"): the security scan's rows in Incentives and Categories; kept in *_Removed20261224.
    @{ File = '0273_remove_scanner_junk.sql'; Dbs = @($Main); Markers = @('U:dbo.Incentives_Removed20261224', 'U:dbo.Categories_Removed20261224') }
    # 0274 (2026-12-24): password reset links used in the same second deadlocked on V4PasswordResets (a scan by UserId).
    @{ File = '0274_password_reset_no_deadlock.sql'; Dbs = @($Main, $Cons, $Surv);
       DbMarkers = @{ $Main = @('DEF:dbo.SP_V4_STAFF_RESET_USE:V4 0274', 'DEF:dbo.SP_V4_MSME_RESET_USE:V4 0274')
                      $Cons = @('DEF:dbo.SP_V4_STAFF_RESET_USE:V4 0274')
                      $Surv = @('DEF:dbo.SP_V4_STAFF_RESET_USE:V4 0274') } }
    # 0280 (2026-12-24, full application run): an index on Id for the case tables, so a save waits for no other case's save (deadlocks).
    @{ File = '0280_case_tables_id_index.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('I:dbo.MsmeCertifications.IX_MsmeCertifications_Id', 'I:dbo.MsmeSections.IX_MsmeSections_Id', 'I:dbo.MsmeRequirements.IX_MsmeRequirements_Id', 'I:dbo.MsmeOptions.IX_MsmeOptions_Id', 'I:dbo.MsmeEvidences.IX_MsmeEvidences_Id', 'I:dbo.MsmeProducts.IX_MsmeProducts_Id') }
    # 0281 (2026-12-24, full application run): a surveillance round with a No could not be submitted (requirement remarks the page has no box for).
    @{ File = '0281_surveillance_submit_remarks.sql'; Dbs = @($Surv); Markers = @('DEF:dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT:V4 0281') }
    # 0282/0283 (2026-12-24, the user): a state's subsidy per state and level is an Admin setting, worked out from the Admin's own fee.
    @{ File = '0282_state_subsidies_handholding.sql'; Dbs = @($Cons); Markers = @('COL:dbo.StateAssessmentFee.StateSubsidyOn', 'DEF:dbo.V4_STATE_FEE_ROWS:V4 0282', 'FN:dbo.FN_V4_STATE_SUBSIDY_RULE', 'DEF:dbo.SP_MSME_ZERO_PAYMENT_DETAILS:V4 0282') }
    @{ File = '0283_state_subsidies.sql'; Dbs = @($Main); Markers = @('COL:dbo.StateAssessmentFee.StateSubsidyOn', 'DEF:dbo.V4_STATE_FEE_ROWS:V4 0283', 'FN:dbo.FN_V4_STATE_SUBSIDY_RULE', 'DEF:dbo.V4_FEE_ROWS:V4 0283', 'DEF:dbo.SP_MSME_GET_PAYMENT_DETAILS:V4 0283', 'DEF:dbo.SP_CONSULTANCY_MSME_PAYMENT_GATEWAY_DETAILS:V4 0283') }
    # 0284 (2026-12-24, Consultancy Master Admin audit): a completed milestone stays completed on the dashboard once the next one is paid.
    @{ File = '0284_consultancy_dashboard_completed_milestones.sql'; Dbs = @($Cons); Markers = @('DEF:dbo.SP_V4_DASHBOARD_ANALYTICS:V4 0284') }
    # 0285 (2026-12-24, assessment agency audit): a case allotted to another agency no longer keeps the earlier assessor's refusal.
    @{ File = '0285_reallotted_case_without_old_refusal.sql'; Dbs = @($Main, $Surv); Markers = @('DEF:dbo.SP_ASSESSMENT_ALLOT_TO_AGENCY:V4 0285') }
    # 0286 (2026-12-25, the user): a state's share is a percent of the full fee, on top of the central subsidy (0282/0283 took it of the rest).
    @{ File = '0286_state_share_of_full_fee.sql'; Dbs = @($Cons, $Main); Markers = @('DEF:dbo.V4_STATE_FEE_ROWS:V4 0286') }
    # 0287 (2026-12-25, assessor audit): an NC keeps to its level's products; a declined case leaves the assessor's dashboard; a photo sent again is not doubled.
    @{ File = '0287_assessor_audit.sql'; Dbs = @($Main, $Surv);
       DbMarkers = @{ $Main = @('DEF:dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT:V4 0287', 'DEF:dbo.SP_V4_DASHBOARD_ANALYTICS:V4 0287', 'DEF:dbo.SP_APP_SA_SAVE_PHOTOS:V4 0287')
                      $Surv = @('DEF:dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT:V4 0287', 'DEF:dbo.SP_V4_DASHBOARD_ANALYTICS:V4 0287') } }
    # 0288 (2026-12-25, the user: each login's dashboard shows its own figures): co-assessors' cases; an agency scope on Surveillance.
    @{ File = '0288_dashboard_per_role.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('DEF:dbo.SP_V4_DASHBOARD_ANALYTICS:V4 0288') }
    # 0289 (2026-12-26, consultant audit): basic information texts of 500; a punch sent again once; the meeting's own participants; a co-consultant's completed list.
    @{ File = '0289_consultant_audit.sql'; Dbs = @($Cons); Markers = @('DEF:dbo.SP_APP_SA_CONSULTANCY_INSERT_BASIC_INFO:V4 0289', 'DEF:dbo.SP_APP_SA_INSERT_DAILY_ATTENDANCE:V4 0289',
       'DEF:dbo.SP_SA_APP_INSERT_OPEN_MEETING:V4 0289', 'DEF:dbo.SP_MONITORING_GET_LIST:V4 0289') }
    # 0290 (2026-12-29, the user): the co-assessor's own final submit and editing window on the web.
    @{ File = '0290_co_assessor_web.sql'; Dbs = @($Main, $Surv); Markers = @('COL:dbo.MsmeCertifications.CoSubmittedRound', 'COL:dbo.MsmeCertifications.CoSubmittedBy',
       'COL:dbo.MsmeCertifications.CoSubmittedOn', 'COL:dbo.MsmeCertifications.CoSubmittedRemarks', 'COL:dbo.MsmeCertifications.CoEditLeaseUserId',
       'COL:dbo.MsmeCertifications.CoEditLeaseToken', 'COL:dbo.MsmeCertifications.CoEditLeaseUntil') }
    # 0292 (2026-12-29, the user): the Master Admin resets a site / remote assessment, on Surveillance too; the agency plans it again.
    @{ File = '0292_reset_site_assessment.sql'; Dbs = @($Main, $Surv); Markers = @('COL:dbo.MsmeCertifications.SaResetCount',
       'DEF:dbo.SP_MONITORING_SEND_BACK_TO_AGENCY_FOR_REALLOCATION:V4 0292') }
    # 0293 (2026-12-29, the user): the benefits come back with a renewed or new certificate, also one certified at the desktop.
    @{ File = '0293_benefits_with_new_certificate.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_V4_UPGRADE_LOWER_LEVELS:V4 0293', 'EP:dbo.MsmeBasicInformation:V4_0293_BenefitsWithNewCertificate') }
    # 0294 (2026-12-29, the user's rule 5): the recommended Technology Upgradation pays the Admin's share and maximum, kept on the application (0291-0293: other work).
    @{ File = '0294_technology_upgradation_admin_share.sql'; Dbs = @($Cons, $Main);
       DbMarkers = @{ $Cons = @('COL:dbo.FinancialAssistance.SharePercent', 'COL:dbo.FinancialAssistance.MaxAmount', 'DEF:dbo.SP_FINANCIAL_ASSISTANCE_UPDATE_TECHNOLOGY_DATA:V4 0294',
                                'DEF:dbo.SP_FINANCIAL_ASSISTANCE_FINAL_AUBMIT:V4 0294', 'DEF:dbo.SP_FINANCIAL_ASSISTANCE_GET_DETAILS:V4 0294')
                      $Main = @('DEF:dbo.SP_APP_MSME_INSERT_TECHNOLOGY_UPGRADATION:V4 0294') } }
    # 0295 (2026-12-29, the user): the invoice and receipt of every payment go to the finance system, also the second one of a level.
    @{ File = '0295_invoice_each_payment.sql'; Dbs = $Zed; Markers = @('DEF:dbo.SP_API_FINANCE_GET_INVOICE_DETAILS:V4 0295', 'DEF:dbo.SP_API_FINANCE_GET_RECEIPT_DETAILS:V4 0295') }
    # 0296 (2026-12-29, the user's rule 19): Financial Assistance dates from the unit's registration in ZED: the day they were checked from on the claim, the disclaimer's sentence.
    @{ File = '0296_benefit_dates_from_registration.sql'; Dbs = @($Main); Markers = @('COL:dbo.FinancialAssistance.DatesCheckedFrom') }
    # 0297 (2026-12-29, the user's rule 18): surveillance NCs get the Admin's days in full; withdrawal after the last day, then re-certification, every level (0296: other work).
    @{ File = '0297_surveillance_admin_days.sql'; Dbs = @($Main, $Surv);
       DbMarkers = @{ $Main = @('DEF:dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE:V4 0297')
                      $Surv = @('DEF:dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT:V4 0297', 'DEF:dbo.SP_MONITORING_REJECT_FINAL_SUBMIT:V4 0297') } }
    # 0298 (2026-12-29, the user's rule 21): one e-mail ID registers at most 3 units (was 5), counted by the unit's current e-mail.
    @{ File = '0298_three_registrations_per_email.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_MSME_VALIDATE_UDYAM_DETAILS:V4 0298', 'DEF:dbo.SP_API_MSME_INSERT_UDYAM_DETAILS:V4 0298') }
    # 0299 (2026-12-29, the user's rule 31): an upgraded certificate stays UPGRADED after its own last day, an expired one stays EXPIRED; every list says the same.
    @{ File = '0299_certificate_status_upgraded.sql'; Dbs = @($Main, $Surv);
       DbMarkers = @{ $Main = @('DEF:dbo.FN_V4_UPGRADED_TO:V4 0299', 'DEF:dbo.SP_JOB_TO_UPDATE_3YEARS_COMPLETED_TO_EXPIRED:V4 0299', 'DEF:dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE:V4 0299', 'DEF:dbo.SP_V4_UPGRADE_LOWER_LEVELS:V4 0299', 'DEF:dbo.SP_MONITORING_RA_FINAL_SUBMIT:V4 0299', 'DEF:dbo.SP_V4_RA_FINAL_SUBMIT:V4 0299', 'DEF:dbo.SP_V4_DA_FINAL_SUBMIT:V4 0299', 'DEF:dbo.SP_V4_PAID_APPLICATION:V4 0299', 'DEF:dbo.SP_MSME_GET_DETAILS:V4 0299', 'DEF:dbo.SP_DASHBOARD_REGISTERED_MSME:V4 0299', 'DEF:dbo.SP_MONITORING_GET_LIST_PAGINATION:V4 0299', 'DEF:dbo.SP_VERIFY_QR_CODE:V4 0299',
                                'EP:dbo.MsmeCertifications:V4_0299_UpgradedStatus')
                      $Surv = @('DEF:dbo.SP_MONITORING_REJECT_FINAL_SUBMIT:V4 0299') } }
    # 0300 (2026-12-29, the user's rule 32): ZED-X handholding is charged by its own fee only, never Silver's or Gold's.
    @{ File = '0300_zedx_handholding_own_fee.sql'; Dbs = @($Main, $Surv, $Cons);
       DbMarkers = @{ $Main = @('DEF:dbo.SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS:V4 0300')
                      $Surv = @('DEF:dbo.SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS:V4 0300')
                      $Cons = @('DEF:dbo.SP_API_MSME_CONSULTANCY_RAMP_REPORT:V4 0300') } }
    # 0302 (2026-12-29): a surveillance suspension the Admin switches on (Bronze) is for units that apply after it (0301: other work).
    @{ File = '0302_suspension_new_applications.sql'; Dbs = @($Main, $Surv);
       DbMarkers = @{ $Main = @('COL:dbo.SectionTypes.SurveillanceSuspendFrom', 'DEF:dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE:V4 0302')
                      $Surv = @('COL:dbo.SectionTypes.SurveillanceSuspendFrom') } }
    # 0303 (2026-12-29, the user's rule 36): customers, capacity and utilisation of each product, for applications paid from then on.
    @{ File = '0303_product_details.sql'; Dbs = @($Main, $Surv);
       DbMarkers = @{ $Main = @('COL:dbo.MsmeProducts.MonthlyUtilizationValue', 'COL:dbo.MsmeProducts.SaMonthlyUtilizationValue', 'COL:dbo.SaProducts.MonthlyUtilizationValue', 'DEF:dbo.SP_MONITORING_SEND_BACK_TO_AGENCY_FOR_REALLOCATION:V4 0303',
                                'DEF:dbo.SP_ASSESSMENT_RA_CONFIRM_FINAL_SUBMIT:V4 0303')
                      $Surv = @('COL:dbo.MsmeProducts.MonthlyUtilizationValue', 'COL:dbo.MsmeProducts.SaMonthlyUtilizationValue', 'COL:dbo.SaProducts.MonthlyUtilizationValue', 'DEF:dbo.SP_MONITORING_SEND_BACK_TO_AGENCY_FOR_REALLOCATION:V4 0303') } }
    # 0304 (2026-12-29, the user on rule 38): an NC may be answered until the end of its last date, for new applications.
    @{ File = '0304_nc_full_last_day.sql'; Dbs = @($Main, $Surv); Markers = @('FN:dbo.FN_V4_NC_CLOSES', 'DEF:dbo.SP_ASSESSMENT_DA_FINAL_SUBMIT:V4 0304', 'DEF:dbo.SP_ASSESSMENT_RA_FINAL_SUBMIT:V4 0304') }
    # 0305 (2026-12-29, the user on rule 31): lower certificates still active or suspended under a higher one are UPGRADED now, not at their last day.
    @{ File = '0305_upgraded_certificates_now.sql'; Dbs = @($Main); Markers = @('EP:dbo.MsmeCertifications:V4_0305_UpgradedNow') }
    # 0306 (2026-12-30, the user's rule 48): a second Final Submit of the same application, surveillance or NC reply changes nothing.
    @{ File = '0306_final_submit_once.sql'; Dbs = @($Main, $Surv); Markers = @('DEF:dbo.SP_APP_MSME_FINAL_SUBMIT:V4 0306') }
    # 0307 (2026-12-30, the user on rule 47): an application keeps the ESG checklist of its payment (after 0253, which writes SP_V4_PAID_COPY).
    @{ File = '0307_paid_esg_checklist.sql'; Dbs = @($Main, $Surv); Markers = @('COL:dbo.MsmeCertifications.PaidEsgChecklist', 'FN:dbo.FN_V4_PAID_ESG_CHECKLIST', 'DEF:dbo.SP_V4_PAID_COPY:V4 0307', 'EP:dbo.MsmeCertifications:V4_0307_PaidEsgChecklist') }
    # 0308 (2026-12-30, the user on rule 50): scheme claims sent from now on, a document is marked only once its assessor opened it (0306, 0307: other work).
    @{ File = '0308_scheme_document_rule.sql'; Dbs = @($Main); Markers = @('COL:dbo.FinancialAssistance.DocumentRule') }
    # 0309 (2026-12-30, the user on rule 47): the ESG Checklist report shows every question and answer (0308: other work).
    @{ File = '0309_esg_report_all_questions.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_DYNAMIC_REPORT_ESG_CHECK_LIST:V4 0309') }
    # 0310 (2026-12-30, the user): the least hours an onsite visit takes, per level (a shorter visit is marked).
    @{ File = '0310_least_site_hours.sql'; Dbs = @($Main, $Surv); Markers = @('COL:dbo.SectionTypes.LeastSiteHours', 'COL:dbo.SectionTypes.SurveillanceLeastSiteHours') }
    # 0312 (2026-12-30, the user on rules 51 and 52): "Validation required" documents checked at their source, for new applications.
    @{ File = '0312_document_source_rule.sql'; Dbs = @($Main, $Surv); Markers = @('EP:dbo.MsmeEvidences:V4_0312_SourceRule') }
    # 0313 (2026-12-30, the user on rule 55): a case the desktop assessor declined leaves their lists and dashboard cards.
    @{ File = '0313_declined_case_leaves_assessor.sql'; Dbs = @($Main); Markers = @('DEF:dbo.SP_MONITORING_GET_LIST_PAGINATION:V4 0313', 'DEF:dbo.SP_MONITORING_GET_LIST:V4 0313', 'DEF:dbo.SP_DASHBOARD_GET_DETAILS:V4 0313') }
    # 0315 (2026-12-30, the user on rule 59): a Yes at the final stage needs its evidence and a remark, for new applications.
    @{ File = '0315_yes_evidence_rule.sql'; Dbs = @($Main, $Surv, $Cons); Markers = @('EP:dbo.SaRequirementPhotos:V4_0315_YesRule') }
    # 0317 (2026-12-30, the user on rule 64): the onsite visit of an incentive scheme works like the site assessment (new applications).
    @{ File = '0317_technology_visit.sql'; Dbs = @($Main); Markers = @('COL:dbo.FinancialAssistance.VisitVersion', 'COL:dbo.FinancialAssistance.VisitChecklist') }
    # 0318 (2026-12-30, the user): the mark "Not confirmed as real" of an outside picture the apps let through after three tries.
    @{ File = '0318_exterior_not_confirmed.sql'; Dbs = @($Main, $Cons, $Surv);
       DbMarkers = @{ $Main = @('COL:dbo.SaPhotos.NotConfirmedReal', 'COL:dbo.FinancialAssistancePhotos.NotConfirmedReal')
                      $Cons = @('COL:dbo.SaPhotos.NotConfirmedReal'); $Surv = @('COL:dbo.SaPhotos.NotConfirmedReal') } }
    # 0319 (2027-01-02, the user on rule 77): the Admin sets the photos an evidence takes; room for the ids of up to 10.
    @{ File = '0319_evidence_photo_limits.sql'; Dbs = @($Main, $Surv); Markers = @('EP:dbo.MsmeEvidences:V4_0319_PhotoLimits') }
    @{ File = '0320_bronze_units_per_day.sql'; Dbs = @($Main); Markers = @('COL:dbo.SectionTypes.DesktopUnitsPerDay', 'DEF:dbo.SP_ASSESSMENT_ALLOT_LIST:V4 0320') }
    # 0321 (2027-01-02, the user on rule 90): which details of an assessor / consultant were fetched, not typed (locked while a check is on).
    @{ File = '0321_users_fetched_details.sql'; Dbs = @($Main, $Cons); Markers = @('COL:dbo.Users.FetchedDetails') }
    # 0325 (2027-01-02, the user on rule 110): a deactivated unit is kept whole and can be brought back (0323, 0324 unused).
    @{ File = '0325_bring_back_deactivated_unit.sql'; Dbs = @($Main, $Cons, $Surv); Markers = @('COL:dbo.MsmeDeletedRecords.FullRecord', 'COL:dbo.MsmeDeletedRecords.RevertedOn',
        'COL:dbo.MsmeCertificationsDeletedRecords.FullRecord', 'DEF:dbo.SP_MSME_DISABLE_PLANT:V4 0325', 'DEF:dbo.SP_MSME_REVERT_DISABLED_PLANT:V4 0325') }
    # 0326 (2027-01-02, the user on rules 103 / 110): an applicant is blocked (shifted, closed, complaint), its certificates and numbers stay.
    @{ File = '0326_block_unit.sql'; Dbs = @($Main); Markers = @('COL:dbo.Msme.BlockedOn', 'COL:dbo.Msme.ShiftedToZedId', 'COL:dbo.Msme.BlockLoginWasActive',
        'DEF:dbo.SP_V4_LEVEL_SURVEILLANCE_SCHEDULE:V4 0326', 'DEF:dbo.SP_JOB_TO_SEND_AUTO_MAIL_FOR_CERTIFICATE_RECERTIFICATION:V4 0326') }
    # 0322 (2027-01-02, rule 107): the public list of certified units, kept ready on dbo.Msme. A unit blocked as shifted (0326) is left out.
    @{ File = '0322_certified_list.sql'; Dbs = @($Main); Markers = @('COL:dbo.Msme.PublicName', 'P:dbo.SP_V4_CERTIFIED_LIST_REFRESH') }
)
$MailOutbox = @{ File = '0003_mail_outbox.sql'; Dbs = $Zed; Markers = @('U:dbo.V4MailOutbox', 'P:dbo.SP_V4_SEND_DBMAIL') }
$NeverApply = @{
    'msdb/01_report_profile_qci_mailbox' = 'needs the mailbox password: run it in SSMS (docs/JOBS.md "Mail")'
    'main/13_xp_cmdshell_report'         = 'is a report; to switch xp_cmdshell off set @DisableXpCmdShell = 1 and run it in SSMS'
}
$ModeLine = "DECLARE @Mode varchar(10) = 'PREVIEW';"
$PrintLine = 'DECLARE @PrintDefinitions bit = 0;'

# ---------------------------------------------------------------- sqlcmd
$sqlcmd = (Get-Command sqlcmd -ErrorAction SilentlyContinue)
if (-not $sqlcmd) { throw 'sqlcmd was not found. Install the SQL Server command line tools (sqlcmd).' }
$sqlcmd = $sqlcmd.Source
function Get-SqlArgs([string]$db, [bool]$wide) {
    # -y 0: long text (definitions) is not cut; it cannot be combined with -W, which the short queries use.
    $a = @('-S', $Server, '-d', (Phys $db), '-b', '-f', 'i:65001,o:65001')
    if ($wide) { $a += @('-y', '0') }
    if ($Credential) { $a += @('-U', $Credential.UserName) } else { $a += '-E' }
    if ($TrustServerCertificate) { $a += '-C' }
    return $a
}
function Invoke-Sqlcmd2([string]$db, [string[]]$extra, [string]$outFile) {
    $a = (Get-SqlArgs $db (-not ($extra -contains '-W'))) + $extra + @('-o', $outFile)
    if ($Credential) { $env:SQLCMDPASSWORD = $Credential.GetNetworkCredential().Password }
    try { & $sqlcmd @a | Out-Null; return $LASTEXITCODE }
    finally { if ($Credential) { Remove-Item Env:\SQLCMDPASSWORD -ErrorAction SilentlyContinue } }
}
function Get-Rows([string]$db, [string]$query) {
    $tmp = [System.IO.Path]::GetTempFileName()
    try {
        $code = Invoke-Sqlcmd2 $db @('-h', '-1', '-W', '-s', '|', '-Q', "SET NOCOUNT ON; $query") $tmp
        $lines = @(Get-Content -LiteralPath $tmp -Encoding UTF8 | Where-Object { $_ -ne '' })
        if ($code -ne 0) { throw ("Query on $db failed: " + ($lines -join ' ')) }
        return ,$lines
    } finally { Remove-Item -LiteralPath $tmp -ErrorAction SilentlyContinue }
}
function Write-Line([string]$text, [string]$color = 'Gray') { Write-Host $text -ForegroundColor $color; Add-Content -LiteralPath $script:Transcript -Value $text -Encoding UTF8 }

New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
$script:Transcript = Join-Path $LogDir 'summary.txt'
Set-Content -LiteralPath $script:Transcript -Value ("ZED database scripts, {0}, server {1}, {2}{3}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm'), $Server, $(if ($Apply) { 'APPLY' } else { 'DRY RUN' }), $(if ($DatabasePrefix) { ", database prefix $DatabasePrefix" } else { '' })) -Encoding UTF8
function Get-ScriptAsRun([string]$path, [string]$name) {
    # The script with its database names mapped to the prefixed set; without a prefix, the script itself.
    if (-not $DatabasePrefix) { return $path }
    $dir = Join-Path $LogDir 'scripts-as-run'; New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $out = Join-Path $dir $name
    [System.IO.File]::WriteAllText($out, (Convert-ZedDatabaseNames ([System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)) $DatabasePrefix), (New-Object System.Text.UTF8Encoding($true)))
    return $out
}
$results = New-Object System.Collections.Generic.List[object]
$failed = $false

# ---------------------------------------------------------------- -ApplyFixes validation
$fixFiles = @()
foreach ($folder in @('main', 'consultancy', 'surveillance', 'msdb')) {
    $p = Join-Path $dbDir "fixes\$folder"
    if (Test-Path $p) { $fixFiles += @(Get-ChildItem -LiteralPath $p -Filter '*.sql' | Sort-Object Name | ForEach-Object { [pscustomobject]@{ Name = "$folder/$($_.BaseName)"; Path = $_.FullName } }) }
}
$applySet = @{}
foreach ($raw in $ApplyFixes) {
    foreach ($item in ($raw -split ',')) {
        $n = $item.Trim().Replace('\', '/') -replace '\.sql$', '' -replace '^(database/)?fixes/', ''
        if (-not $n) { continue }
        if ($n -match '[\*\?\[\]]') { throw "-ApplyFixes: wildcards are not allowed ($item). Name each fix script." }
        if (-not ($fixFiles | Where-Object { $_.Name -eq $n })) { throw "-ApplyFixes: no fix script '$n' (names look like main/05_mail_passwords)." }
        if ($NeverApply.ContainsKey($n)) { throw "-ApplyFixes: $n $($NeverApply[$n])." }
        if ($n -eq 'main/02_sp_get_user_details_master_passwords' -and -not $AtCutover) {
            throw '-ApplyFixes: main/02_sp_get_user_details_master_passwords breaks the old Udyami Bharat hand-over. Run it only at the cut-over, after V4 serves /Msme/ZedDashboard (CUTOVER 2.1, 0:50), with -AtCutover.'
        }
        $applySet[$n] = $true
    }
}
if ($applySet.ContainsKey('consultancy/06a_update_column_value_fix') -and $applySet.ContainsKey('consultancy/06b_update_column_value_drop_ALTERNATIVE')) {
    throw '-ApplyFixes: consultancy/06a and 06b are alternatives (fix or drop SP_CONSULTANCY_UPDATE_COLUMN_VALUE). Choose one.'
}
if ($applySet.Count -gt 0 -and $SkipFixes) { throw '-ApplyFixes cannot be combined with -SkipFixes.' }

# ---------------------------------------------------------------- checks
Write-Line "Server checks ($Server)" 'Cyan'
$info = (Get-Rows 'master' "SELECT CAST(SERVERPROPERTY('ProductMajorVersion') AS varchar(10)) + '|' + CAST(SERVERPROPERTY('ProductVersion') AS varchar(30)) + '|' + CAST(SERVERPROPERTY('Edition') AS varchar(100)) + '|' + CAST(SERVERPROPERTY('EngineEdition') AS varchar(10))")[0].Split('|')
Write-Line ("  SQL Server {0} ({1}), {2}" -f $info[0], $info[1], $info[2])
if ($info[0] -ne '16') { Write-Line "  WARNING: not SQL Server 2022 (major version 16): the decided target is SQL Server 2022 Standard." 'Yellow' }
if ($info[2] -match 'Express') { Write-Line '  WARNING: Express edition: fine for development, not for production (ZEDCS_V2_LIVE is 76 GB; MIGRATION-PLAN "Database").' 'Yellow' }
elseif ($info[2] -notmatch 'Standard|Enterprise|Developer') { Write-Line "  WARNING: edition '$($info[2])': the decided target is SQL Server 2022 Standard." 'Yellow' }

$names = ($Zed + $Related + @('msdb') | ForEach-Object { "N'$(Phys $_)'" }) -join ','
$dbRows = @{}
foreach ($l in (Get-Rows 'master' "SELECT name COLLATE DATABASE_DEFAULT + N'|' + CAST(compatibility_level AS nvarchar(5)) + N'|' + ISNULL(collation_name COLLATE DATABASE_DEFAULT, N'') + N'|' + state_desc COLLATE DATABASE_DEFAULT + N'|' + CAST(is_auto_close_on AS nvarchar(1)) FROM sys.databases WHERE name IN ($names)")) {
    $c = $l.Split('|'); $dbRows[$c[0]] = $c
}
foreach ($db in ($Zed + $Related)) {
    if (-not $dbRows.ContainsKey((Phys $db))) {
        if ($Zed -contains $db) { Write-Line "  MISSING: $(Phys $db)" 'Red'; $failed = $true }
        else { Write-Line "  missing: $(Phys $db) (a related database used by three-part names; it must be on this instance in production: CUTOVER 1.1a)" 'Yellow' }
        continue
    }
    $c = $dbRows[(Phys $db)]
    # A closed database (AUTO_CLOSE) shows no collation in sys.databases: ask the database itself.
    if (-not $c[2]) { $c[2] = (Get-Rows $db "SELECT CONVERT(nvarchar(128), DATABASEPROPERTYEX(DB_NAME(), 'Collation'))")[0] }
    $note = @()
    if ($c[4] -eq '1') { $note += 'AUTO_CLOSE is on (turn it off on a production server: ALTER DATABASE ... SET AUTO_CLOSE OFF)' }
    if ($c[1] -ne '160') { $note += "compatibility level $($c[1]), expected 160" }
    if ($c[2] -ne 'SQL_Latin1_General_CP1_CI_AS') { $note += "collation $($c[2]), expected SQL_Latin1_General_CP1_CI_AS" }
    if ($c[3] -ne 'ONLINE') { $note += "state $($c[3])" }
    if ($note.Count) { Write-Line ("  {0,-30} {1}" -f (Phys $db), ($note -join '; ')) 'Yellow' } else { Write-Line ("  {0,-30} ok (160, {1})" -f (Phys $db), $c[2]) }
}
if ($failed) { Write-Line 'A ZED database is missing: nothing was run.' 'Red'; exit 1 }

# ---------------------------------------------------------------- migration status
# A migration's markers for one database: DbMarkers[$db] when the migration checks that database differently, else Markers.
function Get-Markers($migration, [string]$db) {
    if ($migration.ContainsKey('DbMarkers') -and $migration.DbMarkers.ContainsKey($db)) { return $migration.DbMarkers[$db] }
    return $migration.Markers
}
# The SQL test of one marker: 1 when the object is there, else 0.
function Get-MarkerTests([string[]]$markers) {
    foreach ($m in $markers) {
        $kind, $name = $m.Split(':', 2)
        if ($kind -eq 'I') { $parts = $name.Split('.'); "CASE WHEN EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'$($parts[2])' AND object_id = OBJECT_ID(N'$($parts[0]).$($parts[1])')) THEN 1 ELSE 0 END" }
        # COL:schema.table.column - a column added to an existing (legacy) table.
        elseif ($kind -eq 'COL') { $parts = $name.Split('.'); "CASE WHEN COL_LENGTH(N'$($parts[0]).$($parts[1])', N'$($parts[2])') IS NULL THEN 0 ELSE 1 END" }
        # MAX:schema.table.column - a column widened to (n)varchar(max).
        elseif ($kind -eq 'MAX') { $parts = $name.Split('.'); "CASE WHEN COL_LENGTH(N'$($parts[0]).$($parts[1])', N'$($parts[2])') = -1 THEN 1 ELSE 0 END" }
        # DEF:schema.object:text - an object whose definition contains the text (a migration that only changes a procedure).
        # EP:schema.table:name - an extended property a run-once migration leaves on a table.
        elseif ($kind -eq 'EP') { $parts = $name.Split(':', 2); "CASE WHEN EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 1 AND minor_id = 0 AND major_id = OBJECT_ID(N'$($parts[0])') AND name = N'$($parts[1].Replace("'", "''"))') THEN 1 ELSE 0 END" }
        elseif ($kind -eq 'DEF') { $parts = $name.Split(':', 2); "CASE WHEN OBJECT_DEFINITION(OBJECT_ID(N'$($parts[0])')) LIKE N'%$($parts[1].Replace("'", "''"))%' THEN 1 ELSE 0 END" }
        else { "CASE WHEN OBJECT_ID(N'$name', N'$kind') IS NULL THEN 0 ELSE 1 END" }
    }
}
function Format-MarkerState([int]$found, [int]$count) {
    if ($found -eq $count) { return 'applied' } elseif ($found -eq 0) { return 'not applied' } else { return "partial ($found of $count objects)" }
}
function Get-MarkerState([string]$db, [string[]]$markers) {
    $found = [int](Get-Rows $db ("SELECT " + (@(Get-MarkerTests $markers) -join ' + ')))[0]
    return (Format-MarkerState $found $markers.Count)
}
# A query too long for the command line (sqlcmd -Q), run from a file.
function Get-RowsFromFile([string]$db, [string]$query) {
    $sql = [System.IO.Path]::GetTempFileName(); $tmp = [System.IO.Path]::GetTempFileName()
    try {
        [System.IO.File]::WriteAllText($sql, "SET NOCOUNT ON;`r`n$query", (New-Object System.Text.UTF8Encoding($true)))
        $code = Invoke-Sqlcmd2 $db @('-h', '-1', '-W', '-s', '|', '-i', $sql) $tmp
        $lines = @(Get-Content -LiteralPath $tmp -Encoding UTF8 | Where-Object { $_ -ne '' })
        if ($code -ne 0) { throw ("Query on $db failed: " + ($lines -join ' ')) }
        return ,$lines
    } finally { Remove-Item -LiteralPath $sql, $tmp -ErrorAction SilentlyContinue }
}
# Every migration's marker state on one database in one query (2026-12-02: one sqlcmd per database instead of one per
# migration). $items: @{ Key; Markers }. Returns key -> state.
function Get-MarkerStates([string]$db, $items) {
    $result = @{}
    if (-not @($items).Count) { return $result }
    $selects = foreach ($i in $items) { "SELECT N'$($i.Key)|' + CAST((" + (@(Get-MarkerTests $i.Markers) -join ' + ') + ") AS nvarchar(10))" }
    foreach ($l in (Get-RowsFromFile $db ($selects -join "`r`nUNION ALL ") )) {
        $k, $v = $l.Split('|', 2)
        $item = $items | Where-Object { $_.Key -eq $k } | Select-Object -First 1
        if ($item) { $result[$k] = Format-MarkerState ([int]$v) @($item.Markers).Count }
    }
    foreach ($i in $items) { if (-not $result.ContainsKey($i.Key)) { throw "No marker state for $($i.Key) on $db." } }
    return $result
}

# ---------------------------------------------------------------- migration hashes (2026-12-02)
$HashPrefix = 'V4_MigrationSha256:'
# SHA-256 of a migration file with its BOM and line endings ignored (a checkout with CRLF and one with LF agree).
function Get-MigrationHash([string]$path) {
    $text = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8).Replace("`r`n", "`n")
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($text))) -replace '-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}
# file -> hash, as kept on the database (database-level extended properties V4_MigrationSha256:<file>).
function Get-StoredHashes([string]$db) {
    $result = @{}
    foreach ($l in (Get-Rows $db "SELECT SUBSTRING(name, $($HashPrefix.Length + 1), 128) + N'|' + CAST(value AS nvarchar(100)) FROM sys.extended_properties WHERE class = 0 AND name LIKE N'V4[_]MigrationSha256:%'")) {
        $k, $v = $l.Split('|', 2); $result[$k] = $v
    }
    return $result
}
function Get-HashSql([string]$file, [string]$hash) {
    $n = ($HashPrefix + $file).Replace("'", "''")
    if ($hash) { "IF EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 0 AND name = N'$n') EXEC sys.sp_updateextendedproperty @name = N'$n', @value = N'$hash'; ELSE EXEC sys.sp_addextendedproperty @name = N'$n', @value = N'$hash';" }
    else { "IF EXISTS (SELECT 1 FROM sys.extended_properties WHERE class = 0 AND name = N'$n') EXEC sys.sp_dropextendedproperty @name = N'$n';" }
}
function Invoke-HashSql([string]$db, [string[]]$statements) {
    if (-not $statements.Count) { return }
    $sql = [System.IO.Path]::GetTempFileName(); $tmp = [System.IO.Path]::GetTempFileName()
    try {
        [System.IO.File]::WriteAllText($sql, "SET NOCOUNT ON;`r`n" + ($statements -join "`r`n"), (New-Object System.Text.UTF8Encoding($true)))
        $code = Invoke-Sqlcmd2 $db @('-i', $sql) $tmp
        if ($code -ne 0) { throw ("Writing the migration hashes on $db failed: " + ((Get-Content -LiteralPath $tmp -Encoding UTF8) -join ' ')) }
    } finally { Remove-Item -LiteralPath $sql, $tmp -ErrorAction SilentlyContinue }
}
$plan = New-Object System.Collections.Generic.List[object]
$hashes = @{}
if (-not $SkipMigrations) {
    # Marker states and stored hashes: one query each per database.
    $states = @{}; $stored = @{}
    foreach ($db in $Zed) {
        $items = @(foreach ($m in $Migrations) { if ($m.Dbs -contains $db) { @{ Key = $m.File; Markers = @(Get-Markers $m $db) } } })
        if ($db -in $MailOutbox.Dbs) { $items += @{ Key = $MailOutbox.File; Markers = $MailOutbox.Markers } }
        $states[$db] = Get-MarkerStates $db $items
        $stored[$db] = Get-StoredHashes $db
    }
    $ranEarlier = @{}
    foreach ($m in $Migrations) {
        $path = Join-Path $dbDir "migrations\$($m.File)"
        if ($m.ContainsKey('Optional') -and -not $IncludeDistributedCache) {
            foreach ($db in $m.Dbs) { $plan.Add([pscustomobject]@{ Kind = 'migration'; Name = $m.File; Db = $db; Mode = 'skipped (needs -IncludeDistributedCache)'; State = $states[$db][$m.File]; Path = $null }) }
            continue
        }
        $hashes[$m.File] = Get-MigrationHash $path
        foreach ($db in $m.Dbs) {
            $state = $states[$db][$m.File]
            $old = $stored[$db][$m.File]
            $mode = if ($RunAll) { 'run (-RunAll)' }
                elseif (-not $stored[$db].Count) { 'run (no hashes kept yet)' }
                elseif (-not $old) { 'run (new)' }
                elseif ($old -ne $hashes[$m.File]) { 'run (file changed)' }
                elseif ($state -ne 'applied') { 'run (markers missing)' }
                elseif ($ranEarlier[$db]) { 'run (after an earlier one here)' }
                else { 'skipped (unchanged)' }
            if ($mode -like 'run*') { $ranEarlier[$db] = $true }
            $plan.Add([pscustomobject]@{ Kind = 'migration'; Name = $m.File; Db = $db; Mode = $mode; State = $state; Path = $(if ($mode -like 'run*') { $path } else { $null }) })
        }
    }
}
if (-not $SkipFixes) {
    foreach ($f in $fixFiles) {
        $text = [System.IO.File]::ReadAllText($f.Path)
        $db = if ($text -match '(?im)^\s*USE\s+\[([^\]]+)\]') { $Matches[1] } else { $Main }
        $mode = if ($applySet.ContainsKey($f.Name)) { 'PREVIEW, then APPLY' } elseif ($text.Contains($ModeLine)) { 'PREVIEW' } else { 'report' }
        $plan.Add([pscustomobject]@{ Kind = 'fix'; Name = $f.Name; Db = $db; Mode = $mode; State = ''; Path = $f.Path })
    }
}
if (-not $SkipMigrations) {
    foreach ($db in $MailOutbox.Dbs) {
        $mode = if ($IncludeMailOutbox) { 'run (with starting Zed.Jobs and switching the Agent jobs off)' } else { 'skipped (needs -IncludeMailOutbox)' }
        $plan.Add([pscustomobject]@{ Kind = 'migration'; Name = $MailOutbox.File; Db = $db; Mode = $mode; State = $states[$db][$MailOutbox.File]; Path = $(if ($IncludeMailOutbox) { Join-Path $dbDir "migrations\$($MailOutbox.File)" } else { $null }) })
    }
}

Write-Line '' ; Write-Line 'Plan' 'Cyan'
foreach ($p in $plan) { Write-Line ("  {0,-9} {1,-52} {2,-17} {3,-31} {4}" -f $p.Kind, $p.Name, (Phys $p.Db), $p.Mode, $p.State) }
$migrationSteps = @($plan | Where-Object { $_.Kind -eq 'migration' -and $_.Name -ne $MailOutbox.File -and $_.Mode -notlike '*IncludeDistributedCache*' })
if ($migrationSteps.Count) {
    $toRun = @($migrationSteps | Where-Object { $_.Mode -like 'run*' }).Count
    Write-Line ("  Migrations: {0} to run, {1} skipped (unchanged since they last succeeded here){2}" -f $toRun, ($migrationSteps.Count - $toRun), $(if ($RunAll) { ' (-RunAll)' } else { '' })) 'Cyan'
}
if ($IncludeMailOutbox) { Write-Line '  NOTE: 0003 changes every procedure that mails: from now on their mail waits in dbo.V4MailOutbox for Zed.Jobs. Start Zed.Jobs and switch the old Agent jobs off in the same step.' 'Yellow' }
if (-not $Apply) {
    Write-Line ''; Write-Line 'DRY RUN: nothing was executed. Add -Apply to run the plan.' 'Green'
    $plan | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $LogDir 'plan.json') -Encoding UTF8
    exit 0
}

# ---------------------------------------------------------------- run
function Save-Definition([string]$db, [string]$proc, [string]$file) {
    # -y 0 (no cut) cannot be combined with -h -1, so the column header is written and removed here.
    $code = Invoke-Sqlcmd2 $db @('-Q', "SET NOCOUNT ON; SELECT OBJECT_DEFINITION(OBJECT_ID(N'dbo.$proc')) AS [definition];") $file
    if ($code -ne 0 -or -not (Test-Path -LiteralPath $file)) { return $false }
    $lines = @(Get-Content -LiteralPath $file -Encoding UTF8)
    $start = 0
    for ($i = 0; $i -lt [Math]::Min($lines.Count, 3); $i++) { if ($lines[$i] -match '^-+\s*$') { $start = $i + 1; break } }
    $body = (($lines | Select-Object -Skip $start) -join "`r`n").TrimEnd()
    if (-not $body -or $body -eq 'NULL') { Remove-Item -LiteralPath $file; return $false }
    [System.IO.File]::WriteAllText($file, $body + "`r`n", (New-Object System.Text.UTF8Encoding($true)))
    return $true
}
function Split-NewDefinitions([string[]]$lines, [string]$folder) {
    # Scripts that make one pass per edit print a definition per pass: the last one written is the final definition.
    $seen = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase); $buf = $null
    foreach ($l in ($lines + '---------- end ----------')) {
        if ($l -match '^-{10} ') {
            if ($null -ne $buf -and $buf.Count) {
                $body = ($buf -join "`r`n")
                if ($body -match '(?i)CREATE\s+(?:OR\s+ALTER\s+)?PROC(?:EDURE)?\s+(?:\[?dbo\]?\.)?\[?([A-Za-z0-9_]+)') {
                    New-Item -ItemType Directory -Force -Path $folder | Out-Null
                    [System.IO.File]::WriteAllText((Join-Path $folder "$($Matches[1]).sql"), $body, (New-Object System.Text.UTF8Encoding($true)))
                    [void]$seen.Add($Matches[1])
                }
            }
            $buf = if ($l -match '(?i)new definition') { New-Object System.Collections.Generic.List[string] } else { $null }
            continue
        }
        if ($null -ne $buf) { $buf.Add($l) }
    }
    return $seen.Count
}

Write-Line ''; Write-Line 'Running' 'Cyan'
# The hashes of the migrations about to run are cleared first: a run that stops half way leaves them without a hash, so the
# next run runs them (and the ones after them) again. Each is written back when its migration succeeds.
foreach ($db in $Zed) {
    $clear = @($plan | Where-Object { $_.Kind -eq 'migration' -and $_.Db -eq $db -and $_.Mode -like 'run*' -and $hashes.ContainsKey($_.Name) } | ForEach-Object { Get-HashSql $_.Name $null })
    Invoke-HashSql $db $clear
}
$stopMigrations = $false
$skippedUnchanged = 0
foreach ($p in $plan) {
    if ($p.Kind -eq 'migration' -and $p.Mode -like 'skipped*') {
        if ($p.Mode -eq 'skipped (unchanged)') { $skippedUnchanged++ }
        $results.Add([pscustomobject]@{ Step = $p.Name; Db = $p.Db; Mode = 'skipped'; Status = $p.Mode; Seconds = 0; Log = $null }); continue
    }
    if ($p.Kind -eq 'migration' -and $stopMigrations) { $results.Add([pscustomobject]@{ Step = $p.Name; Db = $p.Db; Mode = 'run'; Status = 'not run (an earlier migration failed)'; Seconds = 0; Log = $null }); continue }
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    if ($p.Kind -eq 'migration') {
        $dir = Join-Path $LogDir 'migrations'; New-Item -ItemType Directory -Force -Path $dir | Out-Null
        $log = Join-Path $dir ("{0}.{1}.log" -f [System.IO.Path]::GetFileNameWithoutExtension($p.Name), $p.Db)
        $code = Invoke-Sqlcmd2 $p.Db @('-i', (Get-ScriptAsRun $p.Path ("{0}.{1}.sql" -f [System.IO.Path]::GetFileNameWithoutExtension($p.Name), $p.Db))) $log
        $after = Get-MarkerState $p.Db $(if ($p.Name -eq $MailOutbox.File) { $MailOutbox.Markers } else { (Get-Markers ($Migrations | Where-Object { $_.File -eq $p.Name } | Select-Object -First 1) $p.Db) })
        $status = if ($code -eq 0 -and $after -eq 'applied') { "ok (was: $($p.State))" } elseif ($code -eq 0) { "ran, but objects: $after" } else { "FAILED (exit $code)" }
        if ($code -ne 0 -or $after -ne 'applied') { $failed = $true; $stopMigrations = $true }
        elseif ($hashes.ContainsKey($p.Name)) { Invoke-HashSql $p.Db @(Get-HashSql $p.Name $hashes[$p.Name]) }
        $results.Add([pscustomobject]@{ Step = $p.Name; Db = $p.Db; Mode = 'run'; Status = $status; Seconds = [int]$watch.Elapsed.TotalSeconds; Log = $log })
        Write-Line ("  {0,-34} {1,-17} {2}" -f $p.Name, (Phys $p.Db), $status) $(if ($status -like 'ok*') { 'Gray' } else { 'Red' })
        continue
    }

    # fix: PREVIEW (with full definitions where the script offers them), save live and new definitions, then APPLY if listed
    $dir = Join-Path $LogDir ("fixes\" + $p.Name.Replace('/', '_'))
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $text = Convert-ZedDatabaseNames ([System.IO.File]::ReadAllText($p.Path, [System.Text.Encoding]::UTF8)) $DatabasePrefix
    $preview = $text
    if ($preview.Contains($PrintLine)) { $preview = $preview.Replace($PrintLine, 'DECLARE @PrintDefinitions bit = 1;') }
    $previewFile = Join-Path $dir 'preview-script.sql'
    [System.IO.File]::WriteAllText($previewFile, $preview, (New-Object System.Text.UTF8Encoding($true)))
    $previewLog = Join-Path $dir 'preview.log'
    $code = Invoke-Sqlcmd2 $p.Db @('-i', $previewFile) $previewLog
    Remove-Item -LiteralPath $previewFile -ErrorAction SilentlyContinue
    $out = @(Get-Content -LiteralPath $previewLog -Encoding UTF8)
    $procs = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($l in $out) {
        if ($l -match '^(?:\[?[A-Za-z0-9_]+\]?\.)?(?:\[?dbo\]?\.)\[?([A-Za-z0-9_]+)\]?\s*:') { [void]$procs.Add($Matches[1]) }
        elseif ($l -match '(?i)^\s*CREATE\s+OR\s+ALTER\s+PROC(?:EDURE)?\s+\[?dbo\]?\.\[?([A-Za-z0-9_]+)') { [void]$procs.Add($Matches[1]) }
        elseif ($l -match '(?i)\bdbo\.([A-Za-z0-9_]+) would be (dropped|altered)') { [void]$procs.Add($Matches[1]) }
    }
    # Scripts that print no procedure name (consultancy/06a carries its new definition in the script itself): take
    # the names from the script's own CREATE OR ALTER statements (temporary #procedures excluded).
    if ($procs.Count -eq 0) {
        foreach ($m in [regex]::Matches($text, '(?im)^\s*CREATE\s+OR\s+ALTER\s+PROC(?:EDURE)?\s+(?:\[?dbo\]?\.)\[?([A-Za-z0-9_]+)')) { [void]$procs.Add($m.Groups[1].Value) }
    }
    $saved = 0
    foreach ($proc in $procs) {
        New-Item -ItemType Directory -Force -Path (Join-Path $dir 'live') | Out-Null
        if (Save-Definition $p.Db $proc (Join-Path $dir "live\$proc.sql")) { $saved++ }
    }
    $newDefs = Split-NewDefinitions $out (Join-Path $dir 'new')
    $joined = $out -join "`n"
    if ($code -ne 0 -and $joined -match 'does not exist on this instance') { $pstatus = 'not applicable here' }
    elseif ($code -ne 0) { $pstatus = "FAILED (exit $code)"; $failed = $true }
    elseif ($joined -match '(?i)nothing to change') { $pstatus = 'nothing to change' }
    elseif ($p.Mode -eq 'report') { $pstatus = 'report written' }
    else { $pstatus = 'previewed' }
    $detail = "$($procs.Count) procedure(s), live saved: $saved, new definitions: $newDefs"
    $results.Add([pscustomobject]@{ Step = $p.Name; Db = $p.Db; Mode = 'PREVIEW'; Status = "$pstatus; $detail"; Seconds = [int]$watch.Elapsed.TotalSeconds; Log = $previewLog })
    Write-Line ("  {0,-52} {1,-17} PREVIEW  {2}; {3}" -f $p.Name, (Phys $p.Db), $pstatus, $detail) $(if ($pstatus -like 'FAILED*') { 'Red' } else { 'Gray' })

    if ($p.Mode -eq 'PREVIEW, then APPLY') {
        if ($pstatus -like 'FAILED*') {
            $results.Add([pscustomobject]@{ Step = $p.Name; Db = $p.Db; Mode = 'APPLY'; Status = 'not run (preview failed)'; Seconds = 0; Log = $null })
            Write-Line ("  {0,-52} {1,-17} APPLY    not run (preview failed)" -f $p.Name, $p.Db) 'Red'
            continue
        }
        if (-not $text.Contains($ModeLine)) { throw "$($p.Name): no '$ModeLine' line; refusing to change its mode." }
        $watch.Restart()
        $applyFile = Join-Path $dir 'apply-script.sql'
        [System.IO.File]::WriteAllText($applyFile, $text.Replace($ModeLine, "DECLARE @Mode varchar(10) = 'APPLY';"), (New-Object System.Text.UTF8Encoding($true)))
        $applyLog = Join-Path $dir 'apply.log'
        $code = Invoke-Sqlcmd2 $p.Db @('-i', $applyFile) $applyLog
        Remove-Item -LiteralPath $applyFile -ErrorAction SilentlyContinue
        $astatus = if ($code -eq 0) { 'applied (undo: the live\*.sql saved before)' } else { "FAILED (exit $code; all or nothing: nothing changed)" }
        if ($code -ne 0) { $failed = $true }
        $results.Add([pscustomobject]@{ Step = $p.Name; Db = $p.Db; Mode = 'APPLY'; Status = $astatus; Seconds = [int]$watch.Elapsed.TotalSeconds; Log = $applyLog })
        Write-Line ("  {0,-52} {1,-17} APPLY    {2}" -f $p.Name, (Phys $p.Db), $astatus) $(if ($code -eq 0) { 'Green' } else { 'Red' })
    }
}

$results | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $LogDir 'summary.json') -Encoding UTF8
if ($skippedUnchanged) { Write-Line ("  {0} migration step(s) skipped: unchanged since they last succeeded on that database (-RunAll runs them)." -f $skippedUnchanged) }
Write-Line ''
Write-Line ("Done: {0} step(s), {1}. Logs: {2}" -f $results.Count, $(if ($failed) { 'with FAILURES' } else { 'no failures' }), $LogDir) $(if ($failed) { 'Red' } else { 'Green' })
Write-Line 'Review: for each fix, compare fixes\<name>\live\<proc>.sql (the definition now, and the undo) with new\<proc>.sql where the script printed one, else with the pattern list in the script itself.'
if ($failed) { exit 1 } else { exit 0 }
