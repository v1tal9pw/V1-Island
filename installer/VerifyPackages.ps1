param([ValidateSet('x64','x86','arm64')][string[]] $Targets = @('x64','x86','arm64'))
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
Add-Type -AssemblyName System.IO.Compression.FileSystem
$installer = New-Object -ComObject WindowsInstaller.Installer
$machines = @{x64=0x8664; x86=0x14c; arm64=0xaa64}
$templates = @{x64='x64'; x86='Intel'; arm64='Arm64'}
foreach($arch in $Targets){
    $folder = if ($arch -eq 'x64') {'portable'} else {"portable-$arch"}
    $exe = (Resolve-Path "artifacts/$folder/V1Island.exe").Path
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($exe))
    try {
        $reader.BaseStream.Position=60
        $reader.BaseStream.Position=$reader.ReadInt32()+4
        if($reader.ReadUInt16() -ne $machines[$arch]){throw "Incorrect PE $arch"}
    } finally { $reader.Dispose() }
    $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path "artifacts/V1Island-portable-win-$arch.zip").Path)
    try {
        if(($zip.Entries.FullName | Sort-Object) -join ',' -ne 'portable.flag,THIRD-PARTY-NOTICES.txt,V1Island.exe'){throw 'ZIP entries'}
        $stream = $zip.GetEntry('V1Island.exe').Open()
        try {
            if((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash $exe).Hash){throw 'ZIP mismatch'}
        } finally { $stream.Dispose() }
    } finally { $zip.Dispose() }
    $db = $installer.OpenDatabase((Resolve-Path "artifacts/V1Island-Setup-win-$arch.msi").Path,0)
    $view = $db.OpenView('SELECT File, FileSize FROM File')
    $view.Execute()
    $files = @{}
    while ($row = $view.Fetch()) { $files[$row.StringData(1)] = $row.IntegerData(2) }
    if ($files.Count -ne 2 -or !$files.ThirdPartyNotices -or $files.AppExe -ne (Get-Item $exe).Length) {
        throw "Unexpected MSI payload for $arch"
    }
    $template=$db.SummaryInformation(0).Property(7)
    if($template.Split(';')[0] -ne $templates[$arch]){throw "Template $template"}
    $view = $db.OpenView("SELECT Source, Target, Type FROM CustomAction WHERE Action='LaunchIsland'")
    $view.Execute()
    $launch = $view.Fetch()
    if (!$launch -or $launch.StringData(1) -ne 'AppExe' -or $launch.StringData(2) -ne '--show' -or $launch.IntegerData(3) -ne 210) {
        throw 'Missing asynchronous application launch'
    }
    $view = $db.OpenView("SELECT Action, Condition, Sequence FROM InstallExecuteSequence WHERE Action='InstallFinalize' OR Action='LaunchIsland'")
    $view.Execute()
    $sequence = @{}
    while ($row = $view.Fetch()) {
        $sequence[$row.StringData(1)] = $row.IntegerData(3)
        if ($row.StringData(1) -eq 'LaunchIsland' -and $row.StringData(2) -ne 'NOT Installed AND NOT REMOVE AND UILevel >= 3') {
            throw 'Unexpected launch condition'
        }
    }
    if ($sequence.Count -ne 2 -or $sequence.LaunchIsland -le $sequence.InstallFinalize) { throw 'Incorrect launch sequence' }
    $view=$db.OpenView('SELECT * FROM LaunchCondition')
    $view.Execute()
    $condition = while($row=$view.Fetch()){ $row.StringData(1) }
    $condition = $condition -join " | "
    if($condition -notmatch 'WINDOWSBUILD >= 17763'){throw $condition}
    $view=$db.OpenView("SELECT Value FROM Property WHERE Property='ProductVersion'")
    $view.Execute()
    $version=$view.Fetch().StringData(1)
    # .NET appends the source commit as SemVer build metadata in a Git checkout.
    $productVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
    if ($version -ne $productVersion.Split('+')[0]) { throw "MSI $version, EXE $productVersion" }
    "$arch $template $version $condition OK"
}
