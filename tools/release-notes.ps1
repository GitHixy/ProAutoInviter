<#
Prints the release notes for one version as Markdown, taken from the in-game changelog
(src/UI/Changelog.cs), so GitHub, the website and the plugin all say the same thing.

    powershell -File tools/release-notes.ps1 -Version 0.2.0

Exits with code 1 when the version isn't in the changelog.
#>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Path = "src/UI/Changelog.cs"
)

$source = Get-Content -Raw -Encoding UTF8 $Path

# One C# string literal, with its escapes.
$literal = '"((?:[^"\\]|\\.)*)"'

function Join-Literals([string]$text) {
    $parts = [regex]::Matches($text, $literal) | ForEach-Object {
        $_.Groups[1].Value -replace '\\"', '"' -replace '\\\\', '\'
    }
    return ($parts -join '')
}

# The release block runs from new("<version>", ... to the next release or the end of the list.
$start = $source.IndexOf("new(""$Version"",")
if ($start -lt 0) {
    Write-Error "Version $Version isn't in $Path"
    exit 1
}
$next = $source.IndexOf('new("', $start + 5)
while ($next -ge 0 -and $source.Substring($next, 20) -notmatch '^new\("\d+\.\d+\.\d+",') {
    $next = $source.IndexOf('new("', $next + 5)
}
$block = if ($next -ge 0) { $source.Substring($start, $next - $start) } else { $source.Substring($start) }

$headline = [regex]::Match($block, "^new\(""[^""]+"",\s*$literal").Groups[1].Value

$labels = @{ Added = 'New'; Changed = 'Changed'; Improved = 'Improved'; Fixed = 'Fixed'; Removed = 'Removed' }
$notes = [regex]::Matches($block, "new\(NoteKind\.(\w+),\s*((?:$literal\s*\+?\s*)+)\)")

$out = New-Object System.Collections.Generic.List[string]
$out.Add("## $headline")
$out.Add("")
foreach ($note in $notes) {
    $kind = $note.Groups[1].Value
    $label = if ($labels.ContainsKey($kind)) { $labels[$kind] } else { $kind }
    $out.Add("- **$label**: $(Join-Literals $note.Groups[2].Value)")
}

$out -join "`n"
