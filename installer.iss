; מתקין טמפו. מתקין ל-Program Files (תיקייה שרק מנהל יכול לשנות), וזה מה שמאפשר להפעיל ניקוי בהדלקה בהרשאות גבוהות.
; בנייה: dotnet publish -c Release -r win-x64 --self-contained -o publish ואז ISCC /DAppVersion=1.0.1 installer.iss
#ifndef AppVersion
  #define AppVersion "1.0.1"
#endif

#ifndef PublishDir
  #define PublishDir "publish"
#endif

[Setup]
AppId={{B7C3E0B4-5A3D-4F59-9D4E-2C1E7A6F0A11}}
AppName=טמפו
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=talmidhon
AppPublisherURL=https://github.com/talmidhon
UninstallDisplayName=טמפו
UninstallDisplayIcon={app}\Tempo.exe
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DefaultDirName={autopf}\Tempo
; לא מאפשרים לבחור תיקייה אחרת: מחוץ ל-Program Files ההפעלה בהדלקה כמנהל לא נוצרת
DisableDirPage=yes
Compression=lzma2
SolidCompression=yes
OutputDir=Output
OutputBaseFilename=Tempo_Setup
PrivilegesRequired=admin
SetupIconFile=Assets\app.ico

[Languages]
Name: "hebrew"; MessagesFile: "compiler:Languages\Hebrew.isl"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs; Excludes: "*.pdb"

[Icons]
; קיצור הדרך מפעיל משימה מוגבהת שנוצרה בהתקנה, כך שהתוכנה נפתחת כמנהל בלי חלון אישור בכל פעם
Name: "{autoprograms}\טמפו"; Filename: "{sys}\schtasks.exe"; Parameters: "/Run /TN TempoApp"; IconFilename: "{app}\Tempo.exe"; Flags: runminimized

[Run]
Filename: "{sys}\schtasks.exe"; Parameters: "/Run /TN TempoApp"; Description: "הפעל את טמפו"; Flags: nowait postinstall skipifsilent runhidden

; עדכון מתוך התוכנה: ההתקנה שקטה, והתוכנה נפתחת מחדש בסופה
Filename: "{sys}\schtasks.exe"; Parameters: "/Run /TN TempoApp"; Flags: nowait runhidden; Check: Relaunch

[UninstallRun]
Filename: "taskkill.exe"; Parameters: "/F /IM Tempo.exe"; Flags: runhidden
Filename: "schtasks.exe"; Parameters: "/Delete /TN ""Tempo"" /F"; Flags: runhidden
Filename: "schtasks.exe"; Parameters: "/Delete /TN ""TempoApp"" /F"; Flags: runhidden

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\Tempo"
Type: filesandordirs; Name: "{commonappdata}\Tempo"

[Code]
function Relaunch: Boolean;
begin
  Result := ExpandConstant('{param:relaunch|0}') = '1';
end;

{ משימה בלי טריגר, בהרשאות גבוהות, שרק קיצור הדרך מפעיל. היא מצביעה לקובץ ב-Program Files, שרק מנהל יכול לשנות }
procedure CurStepChanged(CurStep: TSetupStep);
var
  Xml, XmlFile: String;
  ResultCode: Integer;
begin
  if CurStep <> ssPostInstall then Exit;
  Xml :=
    '<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">' +
    '<Principals><Principal id="A"><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>' +
    '<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>' +
    '<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>' +
    '<ExecutionTimeLimit>PT0S</ExecutionTimeLimit><AllowStartOnDemand>true</AllowStartOnDemand></Settings>' +
    '<Actions Context="A"><Exec><Command>' + ExpandConstant('{app}\Tempo.exe') + '</Command></Exec></Actions></Task>';
  XmlFile := ExpandConstant('{tmp}\tempo-app-task.xml');
  SaveStringToFile(XmlFile, Xml, False);
  Exec(ExpandConstant('{sys}\schtasks.exe'), '/Create /TN TempoApp /XML "' + XmlFile + '" /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;
