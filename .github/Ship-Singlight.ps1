# The default stages and tests a build. Only -Publish requests a public release.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$AppFolder,
    [string]$Notes,
    [switch]$Publish,
    [switch]$PrepareOnly
)
$ErrorActionPreference="Stop"
function Invoke-ReleaseGit {
    & git @args
    if ($LASTEXITCODE -ne 0) {throw "Git failed during $($args[0]). No further release actions will run."}
}
$source=(Resolve-Path -LiteralPath $AppFolder).Path
$assembly=[Reflection.AssemblyName]::GetAssemblyName("$source\SinglightStudio.exe")
$version=$assembly.Version.ToString(3)
if ($Publish -and ([string]::IsNullOrWhiteSpace($Notes) -or $Notes.Length -gt 1200)) {throw "Supply 1-1200 characters of release notes with -Publish."}
$code=[IO.File]::ReadAllText("$source\Source\App.cs")
$guide=[IO.File]::ReadAllText("$source\START-HERE.txt")
if (!$code.Contains('AssemblyVersion("'+$version+'.0")') -or !$guide.StartsWith("Singlight Studio $version for Windows x64")) {throw "The app, source and guide versions must match."}
$repo="https://github.com/antonbwxp-blip/Singlight"
$branch="testing/studio-2.20"
$destination=Join-Path ([IO.Path]::GetTempPath()) ("Singlight-build-"+[guid]::NewGuid().ToString("N"))
Invoke-ReleaseGit clone --quiet --depth 1 --branch $branch "$repo.git" $destination
Push-Location $destination
try {
    $utf8=New-Object System.Text.UTF8Encoding($false)
    # Keep the upload limited to published source files and new compiler inputs.
    $files=@(Invoke-ReleaseGit ls-files TestBuild/Source | ForEach-Object {$_.Substring(10)})
    foreach($line in Get-Content -LiteralPath "$source\Source\Studio.rsp"){
        if($line -match '^([A-Za-z0-9_./\\-]+\.cs)$' -or $line -match '^/resource:([A-Za-z0-9_./\\-]+),'){
            $relative="Source/"+$Matches[1].Replace('\','/')
            if($relative.Contains('..')){throw "Invalid source path"}
            if(!(Test-Path -LiteralPath "TestBuild/$relative") -and $relative -match '\.(cs|xaml|js|json)$'){$files+=$relative}
        }
    }
    foreach($name in $files+@('licenses/Apache-2.0.txt','licenses/Credits.txt')){
        $file=Get-Item -LiteralPath "$source\$name"
        if($file.Length -gt 2MB -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Review source file $name"}
        Copy-Item -LiteralPath $file.FullName -Destination "TestBuild/$name" -Force
    }
    [IO.File]::WriteAllText("$destination\TestBuild\START-HERE.txt",$guide.Replace("$version for Windows x64","$version TEST"),$utf8)
    $pin=[IO.File]::ReadAllText("$destination\.github\prepare-timing.ps1")
    foreach($file in 'words.onnx','words-he.onnx'){
        if(!$pin.Contains((Get-FileHash -LiteralPath "$source\engine\$file").Hash)){throw "Review the pinned model for $file."}
    }
    Invoke-ReleaseGit -c core.safecrlf=false add -- TestBuild
    Invoke-ReleaseGit diff --cached --stat
    $message="Test Singlight $version"
    if($Publish){$message="Ship Singlight $version"}
    if($PrepareOnly){
        Write-Output "Prepared $destination"
        Write-Output "Commit subject: $message"
        return
    }
    $options=@('commit','-m',$message)
    if($Notes){$options+=@('-m',$Notes)}
    Invoke-ReleaseGit @options
    Invoke-ReleaseGit push origin "HEAD:refs/heads/$branch"
    Write-Output "$repo/actions/workflows/studio-test.yml"
    if($Publish){Write-Output "After Windows tests pass, follow publication at $repo/actions/workflows/publish.yml"}
} finally {Pop-Location}
