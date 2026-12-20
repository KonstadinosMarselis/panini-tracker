# Run from the repository root with a fresh output directory.
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$solution = 'PaniniTracker.Web/PaniniTracker.Web.sln'
$projects = 'PaniniTracker.Core', 'PaniniTracker.Web', 'PaniniTracker.Tests'
$locks = $projects | ForEach-Object { "$_/packages.lock.json" }

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed ($LASTEXITCODE)" }
}

function Assert-Locks {
    git diff --exit-code --quiet HEAD -- $locks
    if ($LASTEXITCODE -ne 0) { throw 'Lock files differ from HEAD' }
    foreach ($path in $locks) {
        if ((Get-FileHash $path).Hash -ne $initial[$path]) { throw "Changed $path" }
    }
}

$initial = @{}
foreach ($path in $locks) {
    git ls-files --error-unmatch -- $path | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Untracked lock file $path" }
    $initial[$path] = (Get-FileHash $path).Hash
}
Assert-Locks
$sdk = [version](Invoke-Dotnet --version)
$pin = [version](Get-Content global.json -Raw | ConvertFrom-Json).sdk.version
Write-Host "Selected SDK $sdk (global.json $pin, latestPatch)"
if ($sdk -lt $pin -or $sdk.ToString(2) -ne '10.0' -or
    [math]::Floor($sdk.Build / 100) -ne [math]::Floor($pin.Build / 100)) {
    throw 'Unexpected SDK or feature band'
}

if (Test-Path $OutputDirectory) { throw 'Choose a new release directory' }
$out = (New-Item -ItemType Directory -Path $OutputDirectory).FullName
# NU1900/5 indicate missing audit data, NU1903/4 are High/Critical.
# Keep NU1901/2 visible. Treat package signature validation warnings as errors.
Invoke-Dotnet restore $solution --locked-mode --configfile NuGet.config --no-http-cache `
    '-p:NuGetAudit=true' '-p:NuGetAuditMode=all' '-p:NuGetAuditLevel=low' `
    '-warnaserror:NU1900,NU1903,NU1904,NU1905,NU1403,NU3003,NU3005,NU3008,NU3018,NU3028'
Assert-Locks

$json = Invoke-Dotnet list $solution package --vulnerable --include-transitive --no-restore --format json
$report = $json | ConvertFrom-Json
if (!$report -or $report.version -ne 1 -or $report.problems -or
    $report.sources -notcontains 'https://api.nuget.org/v3/index.json') {
    throw 'Invalid or incomplete NuGet audit'
}
foreach ($project in $projects) {
    $entry = @($report.projects | Where-Object { (Split-Path $_.path -Leaf) -eq "$project.csproj" })
    if ($entry.Count -ne 1) { throw "Missing or ambiguous audit for $project" }
    foreach ($framework in $entry[0].frameworks) {
        foreach ($package in @($framework.topLevelPackages) + @($framework.transitivePackages)) {
            if (!$package) { continue }
            if (!$package.vulnerabilities) { throw 'Incomplete vulnerability record' }
            foreach ($issue in $package.vulnerabilities) {
                Write-Warning "$($package.id) $($package.resolvedVersion) $($issue.severity) $($issue.advisoryurl)"
                if ($issue.severity -notin 'Low','Moderate') { throw 'Blocking or unknown advisory severity' }
            }
        }
    }
}
Write-Host 'NuGet audit complete for all three projects'

Invoke-Dotnet build $solution -c Release --no-restore
Invoke-Dotnet test $solution -c Release --no-build --no-restore --results-directory "$out/tests" --logger trx
$passed = 0
foreach ($file in Get-ChildItem "$out/tests" -Filter *.trx) {
    $counts = ([xml](Get-Content $file.FullName -Raw)).TestRun.ResultSummary.Counters
    if (!$counts -or $counts.passed -ne $counts.total -or $counts.executed -ne $counts.total) {
        throw 'Failed, skipped or incomplete test run'
    }
    $passed += [int]$counts.passed
}
if ($passed -lt 388) { throw "Only $passed passing tests, expected at least 388" }
Write-Host "Verified $passed passing tests"

Invoke-Dotnet publish PaniniTracker.Web/PaniniTracker.Web.csproj -c Release --no-restore -o $out
Assert-Locks
$root = Join-Path $out 'wwwroot'
$notice = 'THIRD-PARTY-NOTICES.txt'
if ((Get-FileHash "$root/$notice").Hash -ne (Get-FileHash "PaniniTracker.Web/wwwroot/$notice").Hash -or
    !(Get-Item "$root/$notice").Length) { throw 'Missing or altered third-party notices' }
if ((Get-Content "$root/index.html" -Raw) -cnotmatch '<base href="/panini-tracker/"') {
    throw 'Unexpected Pages base path'
}
Copy-Item "$root/index.html" "$root/404.html"
New-Item -ItemType File -Path "$root/.nojekyll" | Out-Null

$raw = Get-Content "$root/service-worker-assets.js" -Raw
$manifest = ($raw -replace '^\s*self\.assetsManifest\s*=\s*','' -replace ';\s*$','') | ConvertFrom-Json
$seen = @{}
foreach ($asset in $manifest.assets) {
    $url = $asset.url
    if (!$url -or $url -match '(^/|\\|:|\.\.)' -or $seen.ContainsKey($url)) { throw "Invalid asset $url" }
    $hash = [Security.Cryptography.SHA256]::Create()
    try { $digest = $hash.ComputeHash([IO.File]::ReadAllBytes("$root/$url")) }
    finally { $hash.Dispose() }
    if ($asset.hash -cne "sha256-$([Convert]::ToBase64String($digest))") { throw "Bad hash for $url" }
    $seen[$url] = $true
}
foreach ($required in 'index.html','manifest.webmanifest','_framework/blazor.webassembly.js',$notice) {
    if (!$seen[$required]) { throw "Missing manifest entry $required" }
}
if (!(Test-Path "$root/service-worker.js" -PathType Leaf)) { throw 'Missing service worker' }

# Only public source assets, the generated Pages files and expected runtime types.
$public = git ls-files -- PaniniTracker.Web/wwwroot/
if ($LASTEXITCODE -ne 0) { throw 'Cannot list tracked public files' }
$files = Get-ChildItem $root -File -Force -Recurse
foreach ($file in $files) {
    $relative = $file.FullName.Substring($root.Length + 1).Replace('\','/')
    $name = $relative -replace '\.(br|gz)$',''
    if ($name -match '(^|/)(?:panini[_-].*backup|.*backup.*\.(?:txt|zip)|.*\.sqlite)|(^|/)(\.git|\.env|audit|security|screenshots|testresults|profiles?|backups?)(/|$)|xunit|testhost|\.tests\.|devserver|\.trx$|\.pdb$|\.log$|\.pem$|\.pfx$|\.key$|\.json$') {
        throw "Unexpected production file $relative"
    }
    if ($name -in '.nojekyll','404.html','service-worker-assets.js','service-worker.js') { continue }
    if ($name -match '^_framework/(?:[\w.-]+\.wasm|(?:dotnet|blazor)[\w.-]*\.js|icudt[\w.-]+\.dat)$') {
        if (!$seen[$name]) { throw "Unverified framework file $relative" }
        continue
    }
    if ($public -cnotcontains "PaniniTracker.Web/wwwroot/$name") { throw "Unknown public file $relative" }
}
Write-Host "Verified $($seen.Count) service worker hashes, notices and $($files.Count) production files"
