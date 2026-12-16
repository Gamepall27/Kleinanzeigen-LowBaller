; LowBaller Windows-Setup (Inno Setup 6.3 oder neuer)
;
; Vier Wege, gewählt auf der ersten Seite:
;   0  KI-Server für andere Geräte: LowBaller-Dienst (+ Qwen oder Anthropic), Freigabe per "tailscale serve"
;   1  Erweiterung mit lokaler KI: LowBaller-Dienst + Ollama + Qwen + Erweiterung
;   2  Erweiterung mit Anthropic-Key: LowBaller-Dienst + Erweiterung
;   3  Erweiterung mit anderem KI-Server: nur die Erweiterung
;
; Gebaut von .github/workflows/installer.yml. Lokal:
;   ISCC.exe /DAppVersion=0.2.0 /DPublishDir=..\backend\publish /DChromeDir=..\extension\dist-chrome /DEdgeDir=..\extension\dist-edge LowBaller.iss
;
; Update-Modus (/UPDATE=1, vom LowBaller-Dienst mit /VERYSILENT gestartet, siehe UpdateService): der beim ersten Setup
; gewählte Weg wird aus der Registry übernommen, Einstellungen, Keys, Modell und Tailscale-Freigabe bleiben, nur die
; Dateien werden ersetzt und der Dienst neu gestartet. Im stillen Modus darf kein Dialog warten (niemand sieht ihn).
;
; Geheimnisse (Anthropic-Key, eBay-Secret) gehen nie über die Kommandozeile: das Setup schreibt sie in eine Datei im
; Setup-Temp-Ordner, "LowBaller.Api.exe configure" liest, verschlüsselt (DPAPI) und löscht sie.

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\backend\publish"
#endif
#ifndef ChromeDir
  #define ChromeDir "..\extension\dist-chrome"
#endif
#ifndef EdgeDir
  #define EdgeDir "..\extension\dist-edge"
#endif
#define OllamaZipUrl "https://github.com/ollama/ollama/releases/latest/download/ollama-windows-amd64.zip"
#define DefaultModel "qwen3.5:4b"
#define ServiceName "LowBaller"
#define ApiPort "5080"

[Setup]
AppId={{6B0F4C9E-6E0B-4B8E-9E55-1C0B7E2D4A11}
AppName=LowBaller
AppVersion={#AppVersion}
AppPublisher=LowBaller (Open Source)
AppPublisherURL=https://github.com/Gamepall27/Kleinanzeigen-LowBaller
DefaultDirName={autopf}\LowBaller
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputBaseFilename=LowBaller-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
LicenseFile=..\LICENSE
SetupLogging=yes
CloseApplications=no
UninstallDisplayName=LowBaller

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Files]
; Dienst (eigenständig, .NET muss nicht installiert sein); nicht bei Weg 3
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs; Check: NeedsService
Source: "pull-model.ps1"; DestDir: "{app}\setup"; Flags: ignoreversion
Source: "tailscale-serve.ps1"; DestDir: "{app}\setup"; Flags: ignoreversion
Source: "set-clipboard.ps1"; DestDir: "{app}\setup"; Flags: ignoreversion
; Erweiterung (entpackt, wird im Browser über "Entpackte Erweiterung laden" geladen); nicht bei Weg 0
Source: "{#ChromeDir}\*"; DestDir: "{app}\extension\chrome"; Flags: ignoreversion recursesubdirs; Check: NeedsExtension
Source: "{#EdgeDir}\*"; DestDir: "{app}\extension\edge"; Flags: ignoreversion recursesubdirs; Check: NeedsExtension
; Ollama, während der Installation geladen
Source: "{tmp}\ollama-windows-amd64.zip"; DestDir: "{app}\setup"; Flags: external deleteafterinstall skipifsourcedoesntexist; Check: NeedsOllama

[Dirs]
Name: "{commonappdata}\LowBaller"; Check: NeedsService

[UninstallRun]
Filename: "{sys}\sc.exe"; Parameters: "stop {#ServiceName}"; Flags: runhidden; RunOnceId: "StopService"
Filename: "{sys}\timeout.exe"; Parameters: "/t 3 /nobreak"; Flags: runhidden; RunOnceId: "WaitService"
Filename: "{sys}\sc.exe"; Parameters: "delete {#ServiceName}"; Flags: runhidden; RunOnceId: "DeleteService"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\ollama"
Type: filesandordirs; Name: "{app}\extension"
Type: filesandordirs; Name: "{app}\setup"

[Code]
const
  WaySERVER = 0;
  WayLOCAL = 1;
  WayANTHROPIC = 2;
  WayREMOTE = 3;

var
  UpdateMode: Boolean;
  UpgradePage: TInputOptionWizardPage;
  HasPreviousWay: Boolean;
  PreviousVersion: String;
  StoredEbayClientId: String;
  HasStoredEbaySecret: Boolean;
  HasStoredAnthropicKey: Boolean;
  ServiceStopped: Boolean;
  WayPage: TInputOptionWizardPage;
  ServerAiPage: TInputOptionWizardPage;
  KeyPage: TInputQueryWizardPage;
  EbayPage: TInputQueryWizardPage;
  RemotePage: TInputQueryWizardPage;
  DownloadPage: TDownloadWizardPage;
  ServerAddress: String;
  ResultNote: String;

function GetPhysicallyInstalledSystemMemory(var TotalMemoryInKilobytes: Int64): Integer;
  external 'GetPhysicallyInstalledSystemMemory@kernel32.dll stdcall';

// Update: still per /UPDATE=1 (Auto-Update) oder im Assistenten "Aktualisieren und alles behalten" gewählt.
function IsUpdate(): Boolean;
begin
  Result := UpdateMode or (HasPreviousWay and (UpgradePage <> nil) and (UpgradePage.SelectedValueIndex = 0));
end;

// Wert eines Felds aus settings.json ("Name": "Wert"); die Namen ClientId, ClientSecret und ApiKey kommen dort nur
// einmal vor. Das Setup läuft als Administrator und darf den Ordner lesen.
function JsonValue(const Json, Name: String): String;
var
  P: Integer;
  Rest: String;
begin
  Result := '';
  P := Pos('"' + Name + '"', Json);
  if P = 0 then Exit;
  Rest := Copy(Json, P + Length(Name) + 2, Length(Json));
  P := Pos(':', Rest);
  if P = 0 then Exit;
  Rest := Trim(Copy(Rest, P + 1, Length(Rest)));
  if (Length(Rest) = 0) or (Rest[1] <> '"') then Exit;
  Rest := Copy(Rest, 2, Length(Rest));
  P := Pos('"', Rest);
  if P > 0 then Result := Copy(Rest, 1, P - 1);
end;

// Was eine frühere Installation schon hinterlegt hat: eBay-Zugang und Anthropic-Key werden wiederverwendet.
procedure ReadStoredSettings();
var
  Content: AnsiString;
  Json: String;
begin
  if not LoadStringFromFile(ExpandConstant('{commonappdata}\LowBaller\settings.json'), Content) then Exit;
  Json := String(Content);
  StoredEbayClientId := JsonValue(Json, 'ClientId');
  HasStoredEbaySecret := JsonValue(Json, 'ClientSecret') <> '';
  HasStoredAnthropicKey := JsonValue(Json, 'ApiKey') <> '';
end;

function InitializeSetup(): Boolean;
begin
  UpdateMode := ExpandConstant('{param:UPDATE|0}') = '1';
  Result := True;
end;

function Way(): Integer;
begin
  Result := WayPage.SelectedValueIndex;
end;

function ServerUsesAnthropic(): Boolean;
begin
  Result := (Way() = WaySERVER) and (ServerAiPage.SelectedValueIndex = 1);
end;

function UsesAnthropic(): Boolean;
begin
  Result := (Way() = WayANTHROPIC) or ServerUsesAnthropic();
end;

function NeedsService(): Boolean;
begin
  Result := Way() <> WayREMOTE;
end;

function NeedsExtension(): Boolean;
begin
  Result := Way() <> WaySERVER;
end;

function NeedsOllama(): Boolean;
begin
  Result := (Way() = WayLOCAL) or ((Way() = WaySERVER) and not ServerUsesAnthropic());
end;

function DataDir(): String;
begin
  Result := ExpandConstant('{commonappdata}\LowBaller');
end;

function PowerShell(): String;
begin
  Result := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
end;

function RunHidden(const FileName, Params: String): Integer;
var
  Code: Integer;
begin
  if not Exec(FileName, Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  Result := Code;
end;

function OnDownloadProgress(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  Result := True;
end;

procedure InitializeWizard();
begin
  HasPreviousWay := GetPreviousData('Way', '') <> '';
  if not RegQueryStringValue(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{6B0F4C9E-6E0B-4B8E-9E55-1C0B7E2D4A11}_is1', 'DisplayVersion', PreviousVersion) then
    PreviousVersion := '';
  ReadStoredSettings();

  // Neueres Setup über eine vorhandene Installation: Standard ist, alles zu behalten und nur die Dateien zu ersetzen.
  UpgradePage := CreateInputOptionPage(wpLicense,
    'LowBaller ist schon installiert', 'Installiert: Version ' + PreviousVersion + ', dieses Setup: Version {#AppVersion}',
    'Das Setup ersetzt die vorhandene Installation. Einstellungen, Keys und das KI-Modell bleiben erhalten.',
    True, False);
  UpgradePage.Add('Aktualisieren und alles so lassen, wie es eingerichtet ist (empfohlen)');
  UpgradePage.Add('Neu einrichten (anderen Weg wählen, gespeicherte Keys werden angeboten)');
  UpgradePage.SelectedValueIndex := 0;

  WayPage := CreateInputOptionPage(UpgradePage.ID,
    'Wie willst du LowBaller nutzen?', 'Du kannst das später ändern, indem du das Setup erneut ausführst.',
    'LowBaller besteht aus einer Browser-Erweiterung und einem Dienst, der Produkte erkennt (KI) und Marktpreise sucht.',
    True, False);
  WayPage.Add('Dieser PC wird KI-Server für meine anderen Geräte (nur der Dienst, erreichbar über Tailscale)');
  WayPage.Add('Erweiterung mit lokaler KI (Qwen läuft auf diesem PC, kostenlos, braucht etwa 8 GB RAM)');
  WayPage.Add('Erweiterung mit meinem Anthropic-API-Key (Claude, kostet pro Anfrage)');
  WayPage.Add('Erweiterung mit einem anderen LowBaller-KI-Server in meinem Netzwerk');
  // Erneutes Setup und Update: den zuletzt gewählten Weg vorschlagen bzw. übernehmen.
  WayPage.SelectedValueIndex := StrToIntDef(GetPreviousData('Way', IntToStr(WayLOCAL)), WayLOCAL);

  ServerAiPage := CreateInputOptionPage(WayPage.ID,
    'Welche KI soll der Server benutzen?', '',
    'Die anderen Geräte nutzen die KI dieses Servers.', True, False);
  ServerAiPage.Add('Lokale KI (Qwen auf diesem PC, kostenlos)');
  ServerAiPage.Add('Claude mit meinem Anthropic-API-Key');
  ServerAiPage.SelectedValueIndex := StrToIntDef(GetPreviousData('ServerAi', '0'), 0);

  KeyPage := CreateInputQueryPage(ServerAiPage.ID,
    'Anthropic-API-Key', 'Der Key wird verschlüsselt auf diesem PC gespeichert, nur der LowBaller-Dienst kann ihn lesen.',
    'Den Key bekommst du unter console.anthropic.com. Er beginnt mit sk-ant-.');
  KeyPage.Add('API-Key:', True);
  if HasStoredAnthropicKey then
    KeyPage.SubCaptionLabel.Caption := 'Es ist bereits ein Key gespeichert. Feld leer lassen, um ihn zu behalten.';

  EbayPage := CreateInputQueryPage(KeyPage.ID,
    'eBay-Zugang (optional)', 'Für echte Vergleichspreise aus der eBay Browse API.',
    'Ohne eBay-Zugang findet LowBaller nur mit Anthropic (KI-Websuche) Vergleichspreise. Die Schlüssel gibt es kostenlos unter developer.ebay.com. Felder leer lassen, um das zu überspringen.');
  EbayPage.Add('Client-ID (App ID):', False);
  EbayPage.Add('Client-Secret (Cert ID):', True);
  if StoredEbayClientId <> '' then
    EbayPage.Values[0] := StoredEbayClientId;
  if HasStoredEbaySecret then
    EbayPage.SubCaptionLabel.Caption := 'Der eBay-Zugang ist bereits gespeichert. Secret leer lassen, um es zu behalten.';

  RemotePage := CreateInputQueryPage(EbayPage.ID,
    'Adresse des KI-Servers', 'Der LowBaller-Server, mit dem sich die Erweiterung verbinden soll.',
    'Das Setup auf dem Server hat dir die Adresse angezeigt, z. B. https://mein-pc.tailnet-name.ts.net');
  RemotePage.Add('Adresse:', False);

  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing), 'Ollama (Laufzeit für die lokale KI) wird heruntergeladen …', @OnDownloadProgress);
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'Way', IntToStr(Way()));
  SetPreviousData(PreviousDataKey, 'ServerAi', IntToStr(ServerAiPage.SelectedValueIndex));
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  // Die Frage "aktualisieren oder neu einrichten" nur, wenn eine Installation mit gespeichertem Weg da ist.
  if PageID = UpgradePage.ID then
  begin
    Result := UpdateMode or not HasPreviousWay;
    Exit;
  end;
  // Update: keine Fragen, alles bleibt wie eingerichtet.
  if IsUpdate() and ((PageID = WayPage.ID) or (PageID = ServerAiPage.ID) or (PageID = KeyPage.ID) or
     (PageID = EbayPage.ID) or (PageID = RemotePage.ID) or ((PageID = wpLicense) and UpdateMode)) then
  begin
    Result := True;
    Exit;
  end;
  if PageID = ServerAiPage.ID then Result := Way() <> WaySERVER
  else if PageID = KeyPage.ID then Result := not UsesAnthropic()
  else if PageID = EbayPage.ID then Result := not NeedsService()
  else if PageID = RemotePage.ID then Result := Way() <> WayREMOTE;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Memory: Int64;
  Address: String;
begin
  Result := True;
  // "Aktualisieren" gewählt (evtl. nach einem Abstecher zu "Neu einrichten"): immer der gespeicherte Weg, nicht das,
  // was zwischendurch auf den Seiten ausgewählt war.
  if (CurPageID = UpgradePage.ID) and IsUpdate() then
  begin
    WayPage.SelectedValueIndex := StrToIntDef(GetPreviousData('Way', IntToStr(WayLOCAL)), WayLOCAL);
    ServerAiPage.SelectedValueIndex := StrToIntDef(GetPreviousData('ServerAi', '0'), 0);
  end;
  if IsUpdate() then
  begin
    if CurPageID <> wpReady then Exit;
    // Ohne gespeicherten Weg (Installation von vor dem Auto-Update) weiß das Update nicht, was zu tun ist.
    // Im stillen Modus beendet sich das Setup dann, ohne etwas zu ändern.
    if GetPreviousData('Way', '') = '' then
    begin
      Log('Update-Modus, aber keine Installation mit gespeichertem Weg gefunden. Abbruch.');
      Result := False;
      Exit;
    end;
  end;

  if (CurPageID = WayPage.ID) and (Way() = WayLOCAL) then
  begin
    Memory := 0;
    if GetPhysicallyInstalledSystemMemory(Memory) <> 0 then
    begin
      if Memory < 8 * 1024 * 1024 then
        Result := MsgBox('Dieser PC hat weniger als 8 GB Arbeitsspeicher. Die lokale KI wird dann sehr langsam oder läuft gar nicht.' + #13#10#13#10 +
          'Trotzdem fortfahren?', mbConfirmation, MB_YESNO) = IDYES;
    end;
  end;

  if (CurPageID = KeyPage.ID) and UsesAnthropic() and not (HasStoredAnthropicKey and (Trim(KeyPage.Values[0]) = '')) then
  begin
    if (Pos('sk-ant-', Trim(KeyPage.Values[0])) <> 1) or (Length(Trim(KeyPage.Values[0])) < 20) then
    begin
      MsgBox('Das sieht nicht wie ein Anthropic-API-Key aus (er beginnt mit sk-ant-).', mbError, MB_OK);
      Result := False;
    end;
  end;

  if (CurPageID = EbayPage.ID) and ((Trim(EbayPage.Values[0]) = '') <> (Trim(EbayPage.Values[1]) = '')) and
     not (HasStoredEbaySecret and (Trim(EbayPage.Values[1]) = '')) then
  begin
    MsgBox('Bitte beide eBay-Felder ausfüllen oder beide leer lassen.', mbError, MB_OK);
    Result := False;
  end;

  if CurPageID = RemotePage.ID then
  begin
    Address := Trim(RemotePage.Values[0]);
    if Pos('https://', Lowercase(Address)) <> 1 then
    begin
      MsgBox('Die Adresse muss mit https:// beginnen (Tailscale stellt HTTPS bereit).', mbError, MB_OK);
      Result := False;
    end;
  end;

  if (CurPageID = wpReady) and NeedsOllama() and not FileExists(ExpandConstant('{app}\ollama\ollama.exe')) then
  begin
    DownloadPage.Clear;
    DownloadPage.Add('{#OllamaZipUrl}', 'ollama-windows-amd64.zip', '');
    DownloadPage.Show;
    try
      try
        DownloadPage.Download;
      except
        if DownloadPage.AbortedByUser then
          Log('Ollama-Download abgebrochen.')
        else
          SuppressibleMsgBox(AddPeriod(GetExceptionMessage), mbCriticalError, MB_OK, IDOK);
        Result := False;
      end;
    finally
      DownloadPage.Hide;
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  // Ein laufender Dienst (Update) hält die exe und Ollama fest; beim Stoppen beendet er auch sein Ollama.
  // "net stop" wartet, bis der Dienst wirklich beendet ist (sc stop kehrt sofort zurück).
  ServiceStopped := RunHidden(ExpandConstant('{sys}\net.exe'), 'stop {#ServiceName}') = 0;
  Sleep(2000);
  Result := '';
end;

function WriteSecret(const Name, Value: String): String;
begin
  Result := ExpandConstant('{tmp}\') + Name;
  SaveStringToFile(Result, Value, False);
end;

procedure Configure();
var
  Params, Mode: String;
  Code: Integer;
begin
  if UsesAnthropic() then Mode := 'anthropic' else Mode := 'local';
  Params := 'configure --data-dir "' + DataDir() + '" --mode ' + Mode;
  // Leere Felder ändern nichts: gespeicherte Keys bleiben (configure ändert nur, was übergeben wird).
  if UsesAnthropic() and (Trim(KeyPage.Values[0]) <> '') then
    Params := Params + ' --anthropic-key-file "' + WriteSecret('a.txt', Trim(KeyPage.Values[0])) + '"';
  if Trim(EbayPage.Values[0]) <> '' then
    Params := Params + ' --ebay-client-id "' + Trim(EbayPage.Values[0]) + '"';
  if Trim(EbayPage.Values[1]) <> '' then
    Params := Params + ' --ebay-secret-file "' + WriteSecret('e.txt', Trim(EbayPage.Values[1])) + '"';
  if NeedsOllama() then
    Params := Params + ' --ollama-exe "' + ExpandConstant('{app}\ollama\ollama.exe') + '" --ollama-models "' + DataDir() + '\models" --ollama-model {#DefaultModel}';

  Code := RunHidden(ExpandConstant('{app}\LowBaller.Api.exe'), Params);
  if Code <> 0 then
    SuppressibleMsgBox('Die Einstellungen konnten nicht gespeichert werden (Code ' + IntToStr(Code) + ').', mbError, MB_OK, IDOK);

  // Einstellungen und verschlüsselte Keys: nur Administratoren und der Dienst (SYSTEM).
  RunHidden(ExpandConstant('{sys}\icacls.exe'), '"' + DataDir() + '" /inheritance:r /grant:r *S-1-5-32-544:(OI)(CI)F *S-1-5-18:(OI)(CI)F');
end;

procedure InstallOllama();
var
  Code: Integer;
begin
  if not FileExists(ExpandConstant('{app}\setup\ollama-windows-amd64.zip')) then Exit;
  WizardForm.StatusLabel.Caption := 'Ollama wird entpackt …';
  DelTree(ExpandConstant('{app}\ollama'), True, True, True);
  Code := RunHidden(PowerShell(), '-NoProfile -ExecutionPolicy Bypass -Command "Expand-Archive -LiteralPath ''' +
    ExpandConstant('{app}\setup\ollama-windows-amd64.zip') + ''' -DestinationPath ''' + ExpandConstant('{app}\ollama') + ''' -Force"');
  if Code <> 0 then
    SuppressibleMsgBox('Ollama konnte nicht entpackt werden (Code ' + IntToStr(Code) + ').', mbError, MB_OK, IDOK);
end;

procedure PullModel();
var
  Code: Integer;
begin
  WizardForm.StatusLabel.Caption := 'Das KI-Modell wird heruntergeladen (einmalig, mehrere GB) …';
  Exec(PowerShell(), '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\setup\pull-model.ps1') + '" -Ollama "' +
    ExpandConstant('{app}\ollama\ollama.exe') + '" -Models "' + DataDir() + '\models" -Model {#DefaultModel}', '', SW_SHOW, ewWaitUntilTerminated, Code);
end;

procedure InstallService();
var
  Sc: String;
begin
  WizardForm.StatusLabel.Caption := 'Der LowBaller-Dienst wird eingerichtet …';
  Sc := ExpandConstant('{sys}\sc.exe');
  RunHidden(Sc, 'delete {#ServiceName}');
  Sleep(1000);
  RunHidden(Sc, 'create {#ServiceName} binPath= "\"' + ExpandConstant('{app}\LowBaller.Api.exe') + '\" --urls http://127.0.0.1:{#ApiPort}" start= delayed-auto DisplayName= "LowBaller"');
  RunHidden(Sc, 'description {#ServiceName} "Erkennt Produkte und schätzt Marktwerte für die LowBaller-Erweiterung."');
  RunHidden(Sc, 'failure {#ServiceName} reset= 86400 actions= restart/5000/restart/30000/restart/60000');
  if RunHidden(Sc, 'start {#ServiceName}') <> 0 then
    SuppressibleMsgBox('Der LowBaller-Dienst konnte nicht gestartet werden. Details stehen in der Ereignisanzeige (Anwendung).', mbError, MB_OK, IDOK);
end;

procedure ShareInTailnet();
var
  OutFile: String;
  Content: AnsiString;
begin
  WizardForm.StatusLabel.Caption := 'Freigabe im Tailnet wird eingerichtet …';
  OutFile := ExpandConstant('{tmp}\tailscale.txt');
  RunHidden(PowerShell(), '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\setup\tailscale-serve.ps1') + '" -Out "' + OutFile + '"');
  if LoadStringFromFile(OutFile, Content) then
    ServerAddress := Trim(String(Content));

  if Pos('https://', ServerAddress) = 1 then
  begin
    RunHidden(PowerShell(), '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\setup\set-clipboard.ps1') + '" -Text "' + ServerAddress + '"');
    ResultNote := 'Adresse für deine anderen Geräte (in die Zwischenablage kopiert):' + #13#10 + ServerAddress + #13#10#13#10 +
      'Dort LowBaller mit "Erweiterung mit einem anderen LowBaller-KI-Server" installieren und diese Adresse eintragen.';
  end
  else if ServerAddress = 'NOTAILSCALE' then
    ResultNote := 'Tailscale ist nicht installiert. Installiere es von tailscale.com, melde dich an und führe dann als Administrator aus:' + #13#10 +
      '  tailscale serve --bg {#ApiPort}' + #13#10 + 'Die Adresse für deine anderen Geräte ist dann https://<pc-name>.<tailnet>.ts.net'
  else
    ResultNote := 'Die Freigabe per Tailscale hat nicht geklappt (' + ServerAddress + '). Prüfe, ob HTTPS-Zertifikate im Tailnet aktiviert sind, und führe als Administrator aus:' + #13#10 +
      '  tailscale serve --bg {#ApiPort}';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Address: String;
begin
  if CurStep <> ssPostInstall then Exit;

  if IsUpdate() then
  begin
    // Einstellungen, Keys, Modell und Tailscale-Freigabe bleiben; nur Ollama nachholen, falls es fehlt.
    if NeedsOllama() then InstallOllama();
    if NeedsService() then InstallService();
    ResultNote := 'LowBaller wurde auf Version {#AppVersion} aktualisiert. Einstellungen und Keys sind geblieben.' + #13#10#13#10 +
      'Die Erweiterung lädt sich von selbst neu (spätestens nach 10 Minuten oder sobald du das LowBaller-Popup öffnest).';
    Exit;
  end;

  if NeedsOllama() then
  begin
    InstallOllama();
  end;

  if NeedsService() then
  begin
    Configure();
    if NeedsOllama() then PullModel();
    InstallService();
  end;

  if Way() = WaySERVER then
    ShareInTailnet()
  else if Way() = WayREMOTE then
  begin
    // Vorher als Dienst installiert? Der wird hier nicht mehr gebraucht.
    RunHidden(ExpandConstant('{sys}\sc.exe'), 'delete {#ServiceName}');
    Address := Trim(RemotePage.Values[0]);
    RunHidden(PowerShell(), '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\setup\set-clipboard.ps1') + '" -Text "' + Address + '"');
    ResultNote := 'Die Server-Adresse ist in der Zwischenablage. Beim ersten Start fragt die Erweiterung danach: einfach einfügen.';
  end
  else if Way() = WayLOCAL then
    ResultNote := 'Die lokale KI startet beim ersten Marktwert-Check. Die Erweiterung zeigt solange "KI fährt hoch".'
  else
    ResultNote := 'Die Erweiterung verbindet sich beim ersten Marktwert-Check mit Anthropic.';

  if NeedsExtension() then
    ResultNote := ResultNote + #13#10#13#10 +
      'Erweiterung laden (einmalig, Chrome lässt das nur von Hand zu):' + #13#10 +
      '1. In Chrome chrome://extensions öffnen (Edge: edge://extensions)' + #13#10 +
      '2. Entwicklermodus einschalten' + #13#10 +
      '3. "Entpackte Erweiterung laden" und diesen Ordner wählen:' + #13#10 +
      '   ' + ExpandConstant('{app}\extension\chrome') + '  (Edge: ...\extension\edge)';
end;

procedure DeinitializeSetup();
begin
  // Abgebrochen oder fehlgeschlagen, nachdem der Dienst gestoppt wurde: den alten Dienst wieder starten, damit
  // LowBaller weiterläuft (und der Updater es später erneut versuchen kann). Läuft er schon, tut das nichts.
  if ServiceStopped then
    RunHidden(ExpandConstant('{sys}\sc.exe'), 'start {#ServiceName}');
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID = wpFinished) and (ResultNote <> '') then
    WizardForm.FinishedLabel.Caption := 'LowBaller ist eingerichtet.' + #13#10#13#10 + ResultNote;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  if DirExists(ExpandConstant('{commonappdata}\LowBaller')) and
     (MsgBox('Auch die Einstellungen (inkl. gespeicherter Keys) und die heruntergeladenen KI-Modelle (mehrere GB) löschen?',
       mbConfirmation, MB_YESNO) = IDYES) then
    DelTree(ExpandConstant('{commonappdata}\LowBaller'), True, True, True);
end;

[Run]
Filename: "{app}\extension"; Description: "Ordner mit der Erweiterung öffnen"; Flags: postinstall shellexec skipifsilent nowait; Check: NeedsExtension
