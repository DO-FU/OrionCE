; OrionCE (Orion Community Edition) - Windows x64 Installer Script (Inno Setup 7)
#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\obj\publish-x64"
#endif
#ifndef RepoRoot
  #define RepoRoot ".."
#endif

[Setup]
AppId={{8E9B3C4A-7F12-4B9E-A3D1-9C4F82A1E0CE}
AppName=OrionCE (Orion Community Edition)
AppVersion={#MyAppVersion}
AppVerName=OrionCE {#MyAppVersion} (Community Edition)
AppPublisher=OrionCE Community (DO-FU)
AppPublisherURL=https://github.com/DO-FU/OrionCE
AppSupportURL=https://github.com/DO-FU/OrionCE/issues
AppUpdatesURL=https://github.com/DO-FU/OrionCE/releases
DefaultDirName={autopf}\OrionCE
DefaultGroupName=OrionCE (Community Edition)
DisableProgramGroupPage=yes
DisableDirPage=no
AllowNoIcons=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile={#RepoRoot}\Resources\orion.ico
UninstallDisplayIcon={app}\OrionCE.exe
UninstallDisplayName=OrionCE (Orion Community Edition)
LicenseFile={#RepoRoot}\THIRD_PARTY_NOTICES.txt
OutputDir={#RepoRoot}\obj\release
OutputBaseFilename=OrionCE-{#MyAppVersion}-Setup-x64
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,createdump.exe"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RepoRoot}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\LICENSE-CC-BY-NC-SA-4.0.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\THIRD_PARTY_NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\OrionCE"; Filename: "{app}\OrionCE.exe"
Name: "{autodesktop}\OrionCE"; Filename: "{app}\OrionCE.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\OrionCE.exe"; Description: "{cm:LaunchProgram,OrionCE}"; Flags: nowait postinstall skipifsilent

[Code]
var
  DownloadPage: TDownloadWizardPage;
  NeedVcRedist: Boolean;

function IsVcRedistX64Installed: Boolean;
var
  Installed: Cardinal;
  Major: Cardinal;
  Minor: Cardinal;
begin
  Result := False;
  if RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Installed', Installed) then
  begin
    if Installed = 1 then
    begin
      if RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Major', Major) and
         RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Minor', Minor) then
      begin
        Result := (Major > 14) or ((Major = 14) and (Minor >= 50));
      end;
    end;
  end;
end;

function OnDownloadProgress(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  Result := True;
end;

procedure InitializeWizard;
begin
  NeedVcRedist := not IsVcRedistX64Installed;
  DownloadPage := CreateDownloadPage(
    'Dependencias de Windows',
    'Verificando e instalando Microsoft Visual C++ Redistributable (x64 >= 14.50)...',
    @OnDownloadProgress);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  ResultCode: Integer;
  VcExe: String;
  Launched: Boolean;
begin
  Result := True;
  if (CurPageID = wpReady) and NeedVcRedist then
  begin
    DownloadPage.Clear;
    DownloadPage.Add('https://aka.ms/vs/17/release/vc_redist.x64.exe', 'vc_redist.x64.exe', '');
    DownloadPage.Show;
    try
      try
        DownloadPage.Download;
        VcExe := ExpandConstant('{tmp}\vc_redist.x64.exe');
        if FileExists(VcExe) then
        begin
          // USE SHELLEXEC WITH 'runas' SO UAC ELEVATION WORKS EVEN IN PER-USER INSTALL MODE
          Launched := ShellExec('runas', VcExe, '/install /quiet /norestart', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
          if Launched and ((ResultCode = 0) or (ResultCode = 3010) or (ResultCode = 1638) or IsVcRedistX64Installed) then
          begin
            NeedVcRedist := False;
          end
          else
          begin
            MsgBox(
              'No se pudo completar la instalación elevada de Microsoft Visual C++ Redistributable x64 (requiere permiso UAC). ' +
              'La instalación continuará, pero si OrionCE no inicia deberás instalar VC++ Redistributable x64 manualmente.',
              mbInformation, MB_OK);
          end;
        end;
      except
        if DownloadPage.AbortedByUser then
        begin
          Result := False;
        end
        else
        begin
          MsgBox(
            'No se pudo descargar Microsoft Visual C++ Redistributable x64 automáticamente. ' +
            'La instalación continuará, pero es posible que necesites instalarlo manualmente si OrionCE no arranca.',
            mbInformation, MB_OK);
        end;
      end;
    finally
      DownloadPage.Hide;
    end;
  end;
end;
