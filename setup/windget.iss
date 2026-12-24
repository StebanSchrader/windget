; Installateur de Windget. À compiler avec build.ps1.
; Donnés par build.ps1 : la version de Windget.csproj, et 11 ou 10 pour Windows. Les fichiers installés sont les mêmes.
#ifndef Target
  #define Target "11"
#endif

[Setup]
AppId={{52759E60-CF76-45C8-B002-16DFF1984B8F}
AppName=Windget
AppVersion={#Version}
AppPublisher=Steban Schrader
AppPublisherURL=https://github.com/StebanSchrader/windget
; Pour l'utilisateur seulement : pas besoin des droits d'administrateur, et l'app peut écrire à côté d'elle.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Windget
DisableProgramGroupPage=yes
DisableDirPage=yes
#if Target == "10"
MinVersion=10.0.19041
#else
MinVersion=10.0.22000
#endif
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
SetupIconFile=..\Windget\menu\windget.ico
UninstallDisplayIcon={app}\Windget.exe
UninstallDisplayName=Windget
OutputDir=..\dist
OutputBaseFilename=Windget-Setup-Windows-{#Target}
Compression=lzma2/max
SolidCompression=yes
; L'app se ferme elle-même, pour rendre les icônes à Windows.
CloseApplications=no

[Languages]
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"

[InstallDelete]
; Une nouvelle version peut avoir retiré un widget ou un fichier.
Type: filesandordirs; Name: "{app}\galerie"

[Files]
; L'entrée du menu moderne demande une signature : l'installateur utilise l'ancien, qui est aussi le seul de Windows 10.
Source: "..\dist\app\*"; DestDir: "{app}"; Excludes: "*.pdb,AppxManifest.xml,WindgetMenu.dll,\images"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{userprograms}\Windget"; Filename: "{app}\Windget.exe"; Parameters: "--gallery"

[Run]
Filename: "{app}\Windget.exe"; Description: "Lancer Windget"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Sans cela, une réinstallation ne se lancerait plus avec Windows.
Type: files; Name: "{app}\startup-chosen"

[Code]
function Ask(Argument: String): Boolean;
var
  Code: Integer;
  Exe: String;
begin
  Exe := ExpandConstant('{app}\Windget.exe');
  Result := not FileExists(Exe) or (Exec(Exe, Argument, '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if not Ask('--quit') then
    Result := 'Windget est encore ouvert. Ferme-le avec un clic droit sur un widget, « Quitter Windget », puis réessaie.';
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if (Step = usUninstall) and not Ask('--uninstall') then
  begin
    SuppressibleMsgBox('Windget est encore ouvert. Ferme-le avec un clic droit sur un widget, « Quitter Windget », puis réessaie.', mbError, MB_OK, IDOK);
    Abort;
  end;
  if (Step = usPostUninstall) and DirExists(ExpandConstant('{app}')) then
    if SuppressibleMsgBox('Supprimer aussi la place de tes widgets, leurs réglages et les widgets de la communauté ?' + #13#10#13#10 + 'Réponds Non si tu comptes réinstaller Windget. Tes propres widgets, dans Documents, ne sont pas touchés.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      DelTree(ExpandConstant('{app}'), True, True, True);
end;
