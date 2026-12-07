# [kurulum-arm64] Builds the named source files without optimisation in a CMake-made build.ninja: each build edge whose
# object is one of them gets /Od /Ob0 in place of /O1, /O2 and /Ob1, /Ob2 in its FLAGS. For a compiler that crashes on a file
# only when it optimises it (Visual Studio 2026's ARM64 compiler on one OCCT file).
#
#   ninja_no_opt.ps1 <build.ninja> <name;name>   (names: the sources' base names, with or without extension)
param([string]$Ninja, [string]$Names)
$names = $Names.Split(';') | Where-Object { $_ } | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) }
$lines = [IO.File]::ReadAllLines($Ninja)
$inEdge = $false
$changed = 0
for ($i = 0; $i -lt $lines.Length; $i++) {
    $l = $lines[$i]
    if ($l.StartsWith('build ')) {
        $obj = $l.Substring(6, $l.IndexOf(':') - 6)
        $base = ($obj -replace '^.*[\\/]', '') -replace '\.[A-Za-z]+\.obj$', ''   # plain text: a ninja path may hold '$', '|' or ':'
        $inEdge = $names -contains $base
        continue
    }
    if ($inEdge -and $l -match '^\s+FLAGS = ') {
        $lines[$i] = ($l -replace '/O[12]\b', '/Od') -replace '/Ob[12]\b', '/Ob0'
        $changed++
    }
    if ($l.Trim().Length -eq 0) { $inEdge = $false }
}
[IO.File]::WriteAllLines($Ninja, $lines)
"without optimisation: $changed object(s) ($Names)"
if ($changed -eq 0) { exit 1 }
