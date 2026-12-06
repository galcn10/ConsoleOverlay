# Comprueba las traducciones de Console Overlay antes de empaquetar. Solo lee archivos; no cambia nada.
# Uso (desde la carpeta del proyecto):   powershell -ExecutionPolicy Bypass -File .\tools\check-translations.ps1
# Termina con código 1 si encuentra algún problema.

$root = Split-Path -Parent $PSScriptRoot
$errors = New-Object System.Collections.Generic.List[string]

function Unescape([string]$s) {
    return $s.Replace('\"', '"').Replace('\n', "`n").Replace('\\', '\')
}
function HasWord([string]$s) {
    return [regex]::IsMatch($s, '\p{L}{3,}')
}
function Holders([string]$s) {
    $m = [regex]::Matches($s, '\{(\d+)')
    return (($m | ForEach-Object { $_.Groups[1].Value } | Sort-Object) -join ',')
}

# 1) Claves de Lang.cs por idioma
$lang = Get-Content -Raw -Encoding UTF8 (Join-Path $root 'Lang.cs')
$builds = [regex]::Matches($lang, 'private static Dictionary<string, string> Build([A-Z]+)\(\)')
$entry = [regex]'d\["((?:[^"\\]|\\.)*)"\]\s*=\s*"((?:[^"\\]|\\.)*)";'
$langs = [ordered]@{}
for ($i = 0; $i -lt $builds.Count; $i++) {
    $start = $builds[$i].Index
    $end = if ($i + 1 -lt $builds.Count) { $builds[$i + 1].Index } else { $lang.Length }
    $block = $lang.Substring($start, $end - $start)
    # Diccionario que distingue mayúsculas (un @{} de PowerShell no lo hace).
    $d = New-Object 'System.Collections.Generic.Dictionary[string,string]'
    foreach ($m in $entry.Matches($block)) {
        $d[(Unescape $m.Groups[1].Value)] = (Unescape $m.Groups[2].Value)
    }
    $langs[$builds[$i].Groups[1].Value] = $d
}
$all = New-Object System.Collections.Generic.HashSet[string]
foreach ($d in $langs.Values) { foreach ($k in $d.Keys) { [void]$all.Add($k) } }
Write-Host ("Idiomas: {0}   Claves distintas: {1}" -f $langs.Count, $all.Count)

foreach ($code in $langs.Keys) {
    $d = $langs[$code]
    foreach ($k in $all) {
        if (-not $d.ContainsKey($k)) { $errors.Add("[$code] falta la clave: $k") }
    }
    foreach ($k in $d.Keys) {
        $v = $d[$k]
        if ([string]::IsNullOrWhiteSpace($v)) { $errors.Add("[$code] traducción vacía: $k") }
        elseif ((Holders $k) -ne (Holders $v)) { $errors.Add("[$code] marcadores {n} distintos en: $k") }
    }
}

# 2) Textos que el código y los XAML muestran: todos deben tener clave
$skip = @('Ctrl', 'Alt', 'Shift', 'Win')
$files = Get-ChildItem -Path $root -Filter *.cs | Where-Object { $_.Name -ne 'Lang.cs' }
foreach ($f in $files) {
    $src = Get-Content -Raw -Encoding UTF8 $f.FullName
    foreach ($m in [regex]::Matches($src, 'Loc\.T\(\s*"((?:[^"\\]|\\.)*)"')) {
        $k = Unescape $m.Groups[1].Value
        if ((HasWord $k) -and ($skip -notcontains $k) -and (-not $all.Contains($k))) {
            $errors.Add("[$($f.Name)] Loc.T sin clave en Lang.cs: $k")
        }
    }
    if ([regex]::IsMatch($src, 'Loc\.T\(\s*\$"')) {
        $errors.Add("[$($f.Name)] Loc.T con cadena interpolada (no se puede traducir): usa {0} y argumentos")
    }
}
foreach ($f in (Get-ChildItem -Path $root -Filter *.xaml)) {
    $src = Get-Content -Raw -Encoding UTF8 $f.FullName
    foreach ($m in [regex]::Matches($src, '\b(?:Text|Content|Header|ToolTip)="([^"{][^"]*)"')) {
        $k = $m.Groups[1].Value.Replace('&#10;', "`n").Replace('&quot;', '"').Replace('&lt;', '<').Replace('&gt;', '>').Replace('&amp;', '&')
        if ((HasWord $k) -and ($skip -notcontains $k) -and (-not $all.Contains($k))) {
            $errors.Add("[$($f.Name)] texto del XAML sin clave: $k")
        }
    }
}

if ($errors.Count -gt 0) {
    $errors | Select-Object -First 60 | ForEach-Object { Write-Host $_ -ForegroundColor Red }
    if ($errors.Count -gt 60) { Write-Host ("... y {0} más" -f ($errors.Count - 60)) -ForegroundColor Red }
    Write-Host ("`nTRADUCCIONES: {0} problema(s). Corrígelos antes de empaquetar." -f $errors.Count) -ForegroundColor Red
    exit 1
}
Write-Host 'TRADUCCIONES: correctas.' -ForegroundColor Green
exit 0
