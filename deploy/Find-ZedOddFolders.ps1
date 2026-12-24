<#
.SYNOPSIS
  Lists the picture folders (and database IDs and picture paths) named with a superscript or other look-alike character. Only reads.
.DESCRIPTION
  2026-12-24: a phone keyboard could put a superscript digit in a ZED ID; the unit was found, but its pictures went to a second folder
  the web pages do not look in. Fixed for new pictures (PlainIds, MobileStorage); this shows what was made before. Each folder is
  listed with its correct name, whether the correct folder exists, the number of files and the last change. Nothing is moved, renamed
  or deleted. Run it on the server in PowerShell as administrator:
    .\deploy\Find-ZedOddFolders.ps1
#>
#Requires -Version 5.1
& {
  $ErrorActionPreference = 'Stop'
  $show = { param($t) -join ([string]$t).ToCharArray().ForEach({ if ([int]$_ -gt 126) { '<U+{0:X4}>' -f [int]$_ } else { [string]$_ } }) }
  Import-Module WebAdministration
  $f = "system.applicationHost/applicationPools/add[starts-with(@name,'ZedV4-')]/environmentVariables/add"
  $roots = @(Get-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $f | Where-Object { $_.name -like '*StorageRoot' -and [IO.Path]::IsPathRooted([string]$_.value) } | ForEach-Object { [string]$_.value })
  $f = "system.applicationHost/sites/site/application[starts-with(@applicationPool,'ZedV4-')]/virtualDirectory"
  $roots += @(Get-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $f | ForEach-Object { 'App_Data\storage', 'App_Data\mobile-storage' | ForEach-Object -Begin { $p = [Environment]::ExpandEnvironmentVariables([string]$_.physicalPath) } -Process { Join-Path $p $_ } })
  $roots = @($roots | ForEach-Object { $_.TrimEnd('\') } | Sort-Object -Unique | Where-Object { Test-Path -LiteralPath $_ })
  if ($roots.Count -eq 0) { Write-Warning 'No storage folder was found in the IIS settings, so NO picture folder was checked. Run this on the server, as administrator.' }
  "Storage folders checked: $($roots -join '; ')"
  $odd = @(foreach ($r in $roots) {
    Get-ChildItem -LiteralPath $r -Directory -Recurse -Depth 2 -ErrorAction SilentlyContinue | Where-Object { $_.Name -match '[^A-Za-z0-9_-]' } | ForEach-Object {
      $plain = $_.Name.Normalize('FormKD') -replace '[^ -~]', ''
      [pscustomobject]@{ Folder = & $show $_.FullName; PlainName = $plain; PlainFolderExists = Test-Path -LiteralPath (Join-Path $_.Parent.FullName $plain); Files = @(Get-ChildItem -LiteralPath $_.FullName -File -Recurse).Count; LastChange = $_.LastWriteTime }
    }
  })
  "Folders with other characters than letters, digits, _ and -: $($odd.Count)"
  $odd | Format-List | Out-String -Width 300
  $sql = @"
SET NOCOUNT ON; SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;
DECLARE @q nvarchar(max) = N'';
SELECT @q += N' UNION ALL SELECT ''' + t.name + N'.' + c.name + N''', CAST(' + QUOTENAME(c.name) + N' AS nvarchar(400)) FROM dbo.' + QUOTENAME(t.name) + N' WHERE ' + QUOTENAME(c.name)
  + CASE WHEN c.name IN ('ZedId', 'UserId') THEN N' LIKE ''%[^A-Za-z0-9[_]-]%''' ELSE N' LIKE ''%[^ ->@-~]%''' END + N' COLLATE Latin1_General_BIN2'
FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id
WHERE t.schema_id = 1 AND TYPE_NAME(c.user_type_id) IN ('varchar', 'nvarchar') AND (
  (c.name IN ('ZedId', 'UserId') AND t.name IN ('Users', 'Msme', 'MsmeCertifications', 'MsmeBasicInformation', 'SaPhotos', 'MsmePhotos', 'ZedDailyAttendance', 'ConsultantDailyAttendance'))
  OR ((c.name LIKE '%Path' OR c.name LIKE '%FileName') AND t.name NOT IN ('MobileDeviceEvents', 'V4MsmeEditHistory')));
SET @q = STUFF(@q, 1, 11, N'');
IF @q <> N'' EXEC sp_executesql @q;
"@
  $c = New-Object System.Data.SqlClient.SqlConnection 'Server=.\SQLEXPRESS;Database=master;Integrated Security=true;TrustServerCertificate=true;ApplicationIntent=ReadOnly'
  $c.Open()
  $read = { param($text) $k = $c.CreateCommand(); $k.CommandTimeout = 600; $k.CommandText = $text; $t = New-Object System.Data.DataTable; $t.Load($k.ExecuteReader()); , $t }
  try {
    foreach ($db in (& $read "SELECT name FROM sys.databases WHERE name LIKE 'ZEDV4%' AND state = 0 ORDER BY name").Rows.name) {
      $c.ChangeDatabase($db)
      $rows = (& $read $sql).Rows
      "$db - IDs and picture paths with other characters: $($rows.Count)"
      foreach ($row in $rows | Select-Object -First 200) { "   $($row[0]): $(& $show $row[1])" }
    }
  } finally { $c.Close() }
}
