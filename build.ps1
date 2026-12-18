[CmdletBinding()]
param([ValidateRange(1,16)][int]$Jobs=4,[switch]$NativeOnly)
$ErrorActionPreference='Stop'
function Invoke-Checked([string]$program, [string[]]$options) {
    & $program @options
    if ($LASTEXITCODE) { throw "$program failed ($LASTEXITCODE)" }
}
$root=$PSScriptRoot
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs=& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install Visual Studio with C++ x64 and CMake.' }
$env:Path="$(Split-Path $vswhere);$env:Path"
Import-Module "$vs\Common7\Tools\Microsoft.VisualStudio.DevShell.dll"
Enter-VsDevShell -VsInstallPath $vs -DevCmdArguments '-arch=amd64 -host_arch=amd64 -vcvars_ver=14.50' -SkipAutomaticLocation
$build="$root\obj\native"
$archive="$root\tools\go1.25.3.windows-amd64.zip"
if ((Get-FileHash $archive).Hash -ne 'BC249A599C6FE9D0D4093C363856F6C6320DBBE05E5D5D8818B711FB4A14FC23') { throw 'Unexpected Go archive' }
$go="$build\go\bin\go.exe"
if (!(Test-Path $go)) {
    New-Item -ItemType Directory -Force $build | Out-Null
    Push-Location $build
    try { Invoke-Checked cmake @('-E','tar','xf',$archive) } finally { Pop-Location }
}
$env:GOROOT="$build\go"
$env:GOTOOLCHAIN='local'
$env:GOMAXPROCS="$Jobs"
Invoke-Checked cmake @('-S',"$root\native",'-B',$build,'-G','Ninja','-DCMAKE_BUILD_TYPE=Release',"-DGO_EXECUTABLE:FILEPATH=$go","-DCMAKE_INSTALL_PREFIX:PATH=$build/install")
Invoke-Checked cmake @('--build',$build,'--parallel',"$Jobs",'--target','OrionBackend','OrionEngineWK')
if ($NativeOnly) { return }
Invoke-Checked dotnet @('build',"$root\OrionCE.csproj",'-c','Release','-p:Platform=x64','-p:NativeBuilt=true','--nologo')
