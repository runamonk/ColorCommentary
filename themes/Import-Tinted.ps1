# Adds palettes from tinted-theming/schemes (MIT) to palettes.json, or refreshes ones already there.
# Give the upstream file's name, optionally with the name to show:
#   .\Import-Tinted.ps1 nord "gruvbox-dark-medium=Gruvbox Dark"
param([Parameter(Mandatory, ValueFromRemainingArguments)][string[]]$Slugs)

$ErrorActionPreference = 'Stop'
$file = Join-Path $PSScriptRoot 'palettes.json'
$palettes = [System.Collections.Generic.List[object]]::new()
if (Test-Path $file) { (Get-Content $file -Raw | ConvertFrom-Json).palettes | ForEach-Object { $palettes.Add($_) } }

foreach ($arg in $Slugs) {
    $slug, $name = $arg -split '=', 2
    $yaml = (Invoke-WebRequest "https://raw.githubusercontent.com/tinted-theming/schemes/spec-0.11/base16/$slug.yaml").Content
    $field = { param($key) if ($yaml -match "(?m)^\s*${key}:\s*`"?([^`"\r\n]*)`"?") { $Matches[1].Trim() } }
    $colors = [ordered]@{}
    foreach ($i in 0..15) {
        $key = 'base{0:X2}' -f $i
        $value = & $field $key
        if ($value -notmatch '^#?[0-9A-Fa-f]{6}$') { throw "$slug has no usable $key." }
        $colors[$key] = '#' + $value.TrimStart('#').ToUpperInvariant()
    }
    if (-not $name) { $name = & $field 'name' }
    $palette = [ordered]@{ name = $name; author = (& $field 'author'); variant = (& $field 'variant'); colors = $colors }
    $old = $palettes | Where-Object { $_.name -eq $name }
    if ($old) { [void]$palettes.Remove($old) }
    $palettes.Add([pscustomobject]$palette)
    Write-Host "$name ($slug)"
}

$sorted = @($palettes | Sort-Object { $_.name })
$json = [ordered]@{ palettes = $sorted } | ConvertTo-Json -Depth 5
[System.IO.File]::WriteAllText($file, ($json -replace "`r`n", "`n") + "`n")
