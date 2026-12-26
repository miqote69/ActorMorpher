# Run from the repository root with PowerShell 7. Never print matched content.
param([Parameter(Mandatory)][string]$Zip, [Parameter(Mandatory)][string]$Notes,
      [Parameter(Mandatory)][string]$ExtractTo, [string]$Tag)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Read-ReleaseSymbols.ps1"

function Assert-PublicBytes([AllowEmptyCollection()][byte[]]$Data) {
    $text = [Text.Encoding]::Latin1.GetString($Data)
    if ($text.Contains([char]0)) { $text += "`n" + $text.Replace([string][char]0, '') }
    foreach ($token in @($env:COMPUTERNAME, $env:USERNAME)) {
        if ($token -and $text.Contains($token, [StringComparison]::OrdinalIgnoreCase)) { throw 'Local identifier' }
    }
    if ($text -match '(?i)(?:[a-z]:[\\/](?!/)[\w .-]{2,}[\\/]|/(?:home|Users|Volumes|mnt|tmp|private|var|opt)/|\\\\[\w.-]+\\[\w.-]+|file[:]/[/]/|Codex[S]cratch|One[D]rive|\\App[D]ata\\)' -or
        $text -match '(?i)[a-z0-9_.+-]+@[a-z0-9_.-]+\.[a-z]{2,}|-----BEGIN [\w ]*PRIVATE KEY|github_pat_[\w]{20,}|gh[pousr]_[\w]{24,}|AKIA[A-Z0-9]{16}|sk-[\w-]{24,}' -or
        $text -match '(?i)(?:authorization:\s*bearer\s+|https://[^\s/@]+:[^\s/@]+@|(?:password|api[_-]?key|access[_-]?token|client[_-]?secret)["'']?\s*[:=]\s*["'']?)[\w./+=-]{6,}') {
        throw 'Private data pattern'
    }
}

function Read-GitValue {
    $result = git @args 2>$null
    if ($LASTEXITCODE -ne 0 -or !$result) { throw 'Missing Git evidence' }
    $result
}
function Assert-Identity($identity) {
    if ($identity -cnotmatch '^miqote69 <(?:[0-9]+\+)?miqote69@users\.noreply\.github\.com>') { throw 'Git identity' }
}
function Assert-PublicMessage($lines) {
    $body = ($lines -join [Environment]::NewLine) -replace '(?i)(?<![\w.+-])(?:[0-9]+\+)?miqote69@users\.noreply\.github\.com\b',''
    Assert-PublicBytes ([Text.Encoding]::UTF8.GetBytes($body))
}

$stage = 'Git'
try {
    $feed = @(Get-Content repo.json -Raw | ConvertFrom-Json)[0]
    $base = "v$($feed.AssemblyVersion)"
    $version = ([xml](Get-Content ActorMorpher.csproj -Raw)).Project.PropertyGroup.Version
    if ([version]$version -le [version]$feed.AssemblyVersion) { throw 'Version' }
    if (!$env:GITHUB_ACTIONS) {
        Assert-Identity "$(Read-GitValue config --get user.name) <$(Read-GitValue config --get user.email)>"
        Assert-Identity (Read-GitValue var GIT_AUTHOR_IDENT)
        Assert-Identity (Read-GitValue var GIT_COMMITTER_IDENT)
    }
    if ($Tag) {
        if ($Tag -cne "v$version" -or (Read-GitValue rev-parse "refs/tags/$Tag^{commit}") -ne (Read-GitValue rev-parse HEAD)) { throw 'Tag' }
        if ((Read-GitValue cat-file -t "refs/tags/$Tag") -eq 'tag') {
            Assert-Identity (Read-GitValue for-each-ref '--format=%(taggername) %(taggeremail)' "refs/tags/$Tag")
            Assert-PublicMessage (Read-GitValue for-each-ref '--format=%(refname)%0a%(contents)' "refs/tags/$Tag")
        }
    } elseif ($env:GITHUB_ACTIONS) { throw 'Missing tag' }
    git merge-base --is-ancestor "refs/tags/$base" HEAD 2>$null
    if ($LASTEXITCODE) { throw 'Missing ancestor' }
    foreach ($id in (Read-GitValue log '--format=%an <%ae>%n%cn <%ce>' "refs/tags/$base..HEAD")) { Assert-Identity $id }
    Assert-PublicMessage (Read-GitValue log '--format=%H%n%B' "refs/tags/$base..HEAD")

    # These exact upstream binaries and image metadata were reviewed locally.
    $approved = @{
        'CSVFile.dll'='2298210D6CEB7E9899B0EBEC2F01A6AE4B0E3CB351C72EE10C126699A3B986DC'
        'CsvHelper.dll'='A21DFDE4CAB01CE76FF3B8209742F67295840D96461587B70955179F34A8F2B6'
        'LuminaSupplemental.Excel.dll'='1AB8399BC606FBA78884F76BE0957032D12EC3AC6152AC01FA6F23BCD19AEC8C'
        'Sylvan.Data.Csv.dll'='09694B1FA1CC99ACEE77F607AA83C97325DC5C12AB75C3E292B17E95B0597CCB'
        'images/icon-v17.png'='41793485391DD13A7AD4A53F4286C007E357E38A63618F716AFECBD3E685A6F5'
        'images/icon-v18.png'='789333EBA7215FD28EB18154F4EEDA85E277D96768A3DD296B2E072EB6CF4159'
        'images/icon.png'='EEFAA124E4CDBC9FDAEED712E6AC413EBE4B34FD1B1965114C50FCA88E4A5189'
    }
    $stage = 'Public files'
    $inputs = @(Read-GitValue ls-files) + @('.github/scripts/Test-Release.ps1','.github/scripts/Read-ReleaseSymbols.ps1')
    foreach ($name in ($inputs | Sort-Object -Unique)) {
        Assert-PublicBytes ([Text.Encoding]::UTF8.GetBytes($name))
        if ($name -like 'images/*') {
            if (!$approved.ContainsKey($name) -or (Get-FileHash -LiteralPath $name).Hash -ne $approved[$name]) { throw 'Review image metadata' }
        } elseif ($name -match '\.(log|pdb|zip|dll|env|pem|pfx|png|jpg)$') { throw 'Unexpected tracked file' }
        else { Assert-PublicBytes ([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $name).Path)) }
    }
    $noteBytes = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Notes).Path)
    Assert-PublicBytes $noteBytes
    if ((Get-FileHash -LiteralPath $Notes).Hash -ne (Get-FileHash "docs/RELEASE_NOTES_$version.md").Hash) { throw 'Release notes' }

    $stage = 'ZIP'
    $expected = @('ActorMorpher.dll','ActorMorpher.json','ActorMorpher.deps.json') + @($approved.Keys -like '*.dll')
    $archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Zip).Path)
    try {
        if ($archive.Comment -or ($archive.Entries | Where-Object Comment) -or
            (Compare-Object $expected $archive.Entries.FullName -CaseSensitive)) { throw 'Unexpected ZIP contents' }
    } finally { $archive.Dispose() }
    if (Test-Path -LiteralPath $ExtractTo) { throw 'Use an empty new destination' }
    [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $Zip).Path,$ExtractTo)
    foreach ($name in $expected) {
        $stage = $name
        $path = Join-Path $ExtractTo $name
        if ($approved.ContainsKey($name)) {
            if ((Get-FileHash -LiteralPath $path).Hash -ne $approved[$name]) { throw 'Review changed dependency' }
        } else { Assert-PublicBytes ([IO.File]::ReadAllBytes($path)) }
        if ($name -like '*.dll') { Read-ReleaseSymbols -Path $path }
    }
    $stage = 'Package metadata'
    $manifest = Get-Content "$ExtractTo/ActorMorpher.json" -Raw | ConvertFrom-Json
    if ($manifest.Author -cne 'miqote69' -or $manifest.InternalName -cne 'ActorMorpher' -or
        $manifest.IconUrl -cne $feed.IconUrl -or $manifest.AssemblyVersion -ne $version -or
        [Reflection.AssemblyName]::GetAssemblyName("$ExtractTo/ActorMorpher.dll").Version.ToString() -ne $version) { throw 'Manifest' }
    $binary = [Text.Encoding]::Latin1.GetString([IO.File]::ReadAllBytes("$ExtractTo/ActorMorpher.dll"))
    if (!$binary.Contains([Text.Encoding]::Latin1.GetString($noteBytes))) { throw 'Embedded notes' }
    Write-Output "Verified $version package and release notes. Tag checked = $([bool]$Tag)"
} catch {
    throw "Release verification failed at $stage (line $($_.InvocationInfo.ScriptLineNumber)). Values withheld."
}
